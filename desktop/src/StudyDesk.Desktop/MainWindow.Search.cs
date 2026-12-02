using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Core.Search;
using StudyDesk.Desktop.Localization;

namespace StudyDesk.Desktop;

/// <summary>Filters an authorized local page cache without saving, closing or replacing the open document.</summary>
public partial class MainWindow
{
    private const int LibrarySearchLimit = 100;
    private PageDto[] libraryPages = [];
    private CancellationTokenSource? librarySearch;
    private long librarySearchRequest;

    /// <summary>Debounces user typing before scanning note bodies and source fields off the UI thread.</summary>
    private async void LibrarySearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized || disposed || busy || navigating || closePending)
        {
            return;
        }

        if (workspaceScreen == WorkspaceScreen.Personal && personalView is not null)
        {
            personalView.SetQuery(LibrarySearchBox.Text);
            LibrarySearchStatus.Visibility = Visibility.Collapsed;
        }
        if (initialized && workspaceScreen == WorkspaceScreen.Home)
        {
            await RunExclusiveAsync(async () =>
            {
                await SaveCurrentAsync(true);
                libraryScope = LibraryScope.All;
                loading = true;
                try { ShowTrash.IsChecked = false; }
                finally { loading = false; }
                libraryPages = workspacePages.Where(page => !page.IsTrashed).OrderBy(page => page.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
                ShowWorkspaceScreen(WorkspaceScreen.Library);
            });
        }
        await RefreshLibrarySearchAsync(debounce: true);
    }

    /// <summary>Clears only the filter when Escape is pressed in the search field.</summary>
    private void LibrarySearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            LibrarySearchBox.Clear();
            e.Handled = true;
        }
    }

    /// <summary>Restores every cached page for an empty query; nonempty searches are bounded and visibly labeled.</summary>
    private async Task RefreshLibrarySearchAsync(bool debounce)
    {
        librarySearch?.Cancel();
        librarySearch?.Dispose();
        CancellationTokenSource request = new();
        librarySearch = request;
        CancellationToken cancellationToken = request.Token;
        long requestId = ++librarySearchRequest;
        string query = LibrarySearchBox.Text;
        PageDto[] pages = libraryPages;
        bool searching = !string.IsNullOrWhiteSpace(query);
        Guid? navigationSelection = navigating ? (PageList.SelectedItem as PageDto)?.Id : null;
        bool invalidationLoading = loading;
        loading = true;
        try
        {
            PageList.SelectedItem = null;
            LibraryPageList.SelectedItem = null;
            PageList.ItemsSource = Array.Empty<PageDto>();
            LibraryPageList.ItemsSource = Array.Empty<Study.DashboardPageRow>();
        }
        finally { loading = invalidationLoading; }
        LibrarySearchStatus.Visibility = Visibility.Collapsed;
        UpdateLibraryTreeVisibility(searching);
        try
        {
            if (debounce && searching)
            {
                await Task.Delay(200, cancellationToken);
            }

            PageDto[] results = searching
                ? await Task.Run(() => PageSearch.Search(pages, query, LibrarySearchLimit, cancellationToken).Select(hit => hit.Page).ToArray(), cancellationToken)
                : pages;
            if (cancellationToken.IsCancellationRequested || disposed || requestId != librarySearchRequest)
            {
                return;
            }

            Guid? requestedSelection = navigating ? navigationSelection : workspaceScreen == WorkspaceScreen.Document ? current?.Id : null;
            bool wasLoading = loading;
            loading = true;
            try
            {
                PageList.ItemsSource = results;
                UpdateLibraryOverview(results, searching);
                PageList.SelectedItem = results.FirstOrDefault(page => page.Id == requestedSelection);
            }
            finally
            {
                loading = wasLoading;
            }
            LibrarySearchStatus.Visibility = workspaceScreen == WorkspaceScreen.Personal ? Visibility.Collapsed : searching ? Visibility.Visible : Visibility.Collapsed;
            LibrarySearchStatus.Text = LocalizationService.Instance.FormatCount(results.Length >= LibrarySearchLimit ? "search.limited" : "search.count", results.Length);
            UpdateEmptyState();
            UpdateLibraryTreeVisibility(searching);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Superseded results never change selection, document state or the metadata base.
        }
        catch (ArgumentException)
        {
            if (!disposed && requestId == librarySearchRequest)
            {
                LibrarySearchStatus.Visibility = workspaceScreen == WorkspaceScreen.Personal ? Visibility.Collapsed : Visibility.Visible;
                LibrarySearchStatus.Text = LocalizationService.Instance["search.invalid"];
            }
        }
    }

    /// <summary>Aligns selection after an open or failed navigation without firing another save/load action.</summary>
    private void AlignLibrarySelection()
    {
        bool wasLoading = loading;
        loading = true;
        try
        {
            PageList.SelectedItem = workspaceScreen == WorkspaceScreen.Document ? PageList.Items.OfType<PageDto>().FirstOrDefault(page => page.Id == current?.Id) : null;
            LibraryPageList.SelectedItem = workspaceScreen == WorkspaceScreen.Document ? LibraryPageList.Items.OfType<Study.DashboardPageRow>().FirstOrDefault(row => row.Page.Id == current?.Id) : null;
        }
        finally
        {
            loading = wasLoading;
        }
        AlignTreeSelection();
    }

    /// <summary>Refreshes cached search text only after an actual local save has succeeded.</summary>
    private void UpdateLibraryPageCache(PageDto page)
    {
        UpdateWorkspacePageCache(page);
        if (!libraryPages.Any(existing => existing.Id == page.Id))
        {
            return;
        }

        libraryPages = libraryPages.Select(existing => existing.Id == page.Id ? page : existing)
            .OrderBy(existing => existing.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        _ = RefreshLibrarySearchAsync(debounce: true);
    }
}
