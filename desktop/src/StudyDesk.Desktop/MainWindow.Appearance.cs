using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CefSharp;
using StudyDesk.Desktop.Appearance;

namespace StudyDesk.Desktop;

/// <summary>Connects local theme preferences to native dynamic resources and the already trusted editor bridge.</summary>
public partial class MainWindow
{
    private bool selectingAppearance;

    /// <summary>Selects the stored appearance without writing during initialization.</summary>
    private void InitializeAppearanceSelection()
    {
        selectingAppearance = true;
        ThemePicker.SelectedItem = ThemePicker.Items.OfType<ComboBoxItem>().First(item => Equals(item.Tag, settings.Theme));
        selectingAppearance = false;
        AppearanceService.Instance.PropertyChanged += AppearanceChanged;
    }

    /// <summary>Persists only a deliberate theme choice; document contents and save revisions stay untouched.</summary>
    private async void ThemeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (selectingAppearance || ThemePicker.SelectedItem is not ComboBoxItem { Tag: string preference })
        {
            return;
        }

        await RunSafelyAsync(() =>
        {
            settings.SaveThemePreference(preference);
            AppearanceService.Instance.Apply(preference);
            return Task.CompletedTask;
        });
    }

    /// <summary>Updates renderer chrome only when an effective appearance changes.</summary>
    private async void AppearanceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppearanceService.EffectiveTheme) || disposed || !rendererApiReady)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            await Dispatcher.InvokeAsync(() => AppearanceChanged(sender, e));
            return;
        }
        await RunSafelyAsync(ApplyEditorAppearanceAsync);
    }

    /// <summary>Sends only the validated dark/light value to the local editor; paper and note data are not rewritten.</summary>
    private async Task ApplyEditorAppearanceAsync()
    {
        string theme = JsonSerializer.Serialize(AppearanceService.Instance.EffectiveTheme);
        JavascriptResponse response = await EditorBrowser.EvaluateScriptAsync("window.studyDesk.setTheme(" + theme + ")").WaitAsync(TimeSpan.FromSeconds(5));
        if (!response.Success)
        {
            throw new InvalidOperationException("The packaged editor could not apply its appearance.");
        }
    }

    /// <summary>Releases the application-lifetime subscription when this workspace closes.</summary>
    private void StopAppearanceUpdates() => AppearanceService.Instance.PropertyChanged -= AppearanceChanged;
}
