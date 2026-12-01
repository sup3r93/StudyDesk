using System.Windows;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop;

/// <summary>Provides real offline Home statistics and explicit navigation without replacing unsaved document state.</summary>
public partial class MainWindow
{
    private enum WorkspaceScreen { Home, Library, Document, Folder, Graph, Personal }
    private enum LibraryScope { Space, All, Trash }
    private WorkspaceScreen workspaceScreen = WorkspaceScreen.Home;
    private LibraryScope libraryScope = LibraryScope.Space;
    private SpaceDto[] workspaceSpaces = [];
    private PageDto[] workspacePages = [];
    private CancellationTokenSource? dashboardLoad;

    /// <summary>Loads authorized local spaces/pages and computes study statistics away from the UI thread.</summary>
    private async Task RefreshDashboardAsync()
    {
        dashboardLoad?.Cancel();
        dashboardLoad?.Dispose();
        CancellationTokenSource request = new();
        dashboardLoad = request;
        CancellationToken cancellationToken = request.Token;
        DashboardStatus.Text = LocalizationService.Instance["home.loading"];
        SpaceDto[] spaces = (await store.GetSpacesAsync(cancellationToken)).Where(space => !space.IsTrashed).ToArray();
        IReadOnlyList<PageDto>[] groups = await Task.WhenAll(spaces.Select(async space => await store.GetPagesAsync(space.Id, cancellationToken)));
        PageDto[] pages = groups.SelectMany(group => group).ToArray();
        DashboardSummary summary = await Task.Run(() => DashboardSummary.Create(spaces, pages, DateOnly.FromDateTime(DateTime.Today), cancellationToken), cancellationToken);
        if (disposed || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        workspaceSpaces = spaces;
        workspacePages = pages;
        ApplyDashboardSummary(summary);
        RebuildLibraryTree();
    }

    /// <summary>Projects only verified local counts into readable dashboard cards.</summary>
    private void ApplyDashboardSummary(DashboardSummary summary)
    {
        var language = LocalizationService.Instance;
        DashboardNotesCount.Text = summary.NoteCount.ToString(language.Culture);
        DashboardSpacesCount.Text = summary.SpaceCount.ToString(language.Culture);
        DashboardReviewsCount.Text = summary.ReviewCount.ToString(language.Culture);
        DashboardCompletedCount.Text = summary.CompletedCount.ToString(language.Culture);
        RecentPagesList.ItemsSource = summary.RecentPages.Select(CreateDashboardPageRow).ToArray();
        DashboardSpacesList.ItemsSource = summary.Spaces.Select(space => new DashboardSpaceRow(space.Space, space.Space.Title, language.FormatCount("home.spaceNotes", space.NoteCount))).ToArray();
        RecentNotesEmpty.Visibility = summary.RecentPages.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        DashboardSpacesEmpty.Visibility = summary.SpaceCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentEmptyAction.Content = language[summary.SpaceCount == 0 ? "toolbar.newSpace" : "toolbar.newNoteWithIcon"];
        DashboardStatus.Text = summary.UnsupportedStudyCount == 0 ? language["home.localData"] : language.Format("home.unknownStudy", summary.UnsupportedStudyCount);
    }

    /// <summary>Formats a real note row using the selected UI culture without translating user-authored titles.</summary>
    private DashboardPageRow CreateDashboardPageRow(PageDto page)
    {
        string space = workspaceSpaces.FirstOrDefault(value => value.Id == page.SpaceId)?.Title
            ?? LocalizationService.Instance["details.localSpace"];
        return new DashboardPageRow(page, page.Title, space, page.UpdatedAt.LocalDateTime.ToString("d", LocalizationService.Instance.Culture));
    }

    /// <summary>Retains fresh saved records for Home searches without introducing another document save.</summary>
    private void UpdateWorkspacePageCache(PageDto page)
    {
        PageDto? previous = workspacePages.FirstOrDefault(value => value.Id == page.Id);
        bool hierarchyChanged = previous is null || previous.Title != page.Title || previous.SpaceId != page.SpaceId
            || previous.ParentId != page.ParentId || previous.ItemKind != page.ItemKind || previous.IsTrashed != page.IsTrashed;
        workspacePages = workspacePages.Any(value => value.Id == page.Id)
            ? workspacePages.Select(value => value.Id == page.Id ? page : value).ToArray()
            : [.. workspacePages, page];
        if (hierarchyChanged)
        {
            RebuildLibraryTree();
        }
    }

    /// <summary>Shows Home only after the existing note has safely flushed its body and metadata.</summary>
    private async void HomeClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized || busy || navigating || closePending || disposed)
        {
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            await RefreshDashboardAsync();
            ShowWorkspaceScreen(WorkspaceScreen.Home);
        });
    }

    /// <summary>Opens the real all-notes collection.</summary>
    private async void AllNotesClicked(object sender, RoutedEventArgs e) => await NavigateLibraryAsync(LibraryScope.All);

    /// <summary>Opens trashed notes across existing local study spaces.</summary>
    private async void TrashNavigationClicked(object sender, RoutedEventArgs e) => await NavigateLibraryAsync(LibraryScope.Trash);

    /// <summary>Changes a collection only after a successful save; a failed read preserves the prior route.</summary>
    private async Task NavigateLibraryAsync(LibraryScope scope, Guid? spaceId = null)
    {
        if (!initialized || busy || navigating || closePending || disposed)
        {
            return;
        }

        LibraryScope previousScope = libraryScope;
        bool previousTrash = ShowTrash.IsChecked == true;
        Guid? previousSpace = selectedSpace?.Id;
        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            loading = true;
            try
            {
                libraryScope = scope;
                ShowTrash.IsChecked = scope == LibraryScope.Trash;
                if (spaceId.HasValue)
                {
                    selectedSpace = workspaceSpaces.FirstOrDefault(space => space.Id == spaceId);
                }
            }
            finally { loading = false; }
            try
            {
                await ReloadPagesAsync();
                ShowWorkspaceScreen(WorkspaceScreen.Library);
            }
            catch
            {
                libraryScope = previousScope;
                loading = true;
                ShowTrash.IsChecked = previousTrash;
                selectedSpace = workspaceSpaces.FirstOrDefault(space => space.Id == previousSpace);
                loading = false;
                throw;
            }
        });
    }

    /// <summary>Reads the current collection; filtering never decides whether the open note should be cleared.</summary>
    private async Task<PageDto[]> ReadLibraryPagesAsync()
    {
        if (libraryScope != LibraryScope.Space)
        {
            await RefreshDashboardAsync();
            return workspacePages.Where(page => page.IsTrashed == (libraryScope == LibraryScope.Trash))
                .OrderBy(page => page.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }
        if (selectedSpace is not SpaceDto space)
        {
            return [];
        }

        PageDto[] pages = (await store.GetPagesAsync(space.Id)).ToArray();
        workspacePages = [.. workspacePages.Where(page => page.SpaceId != space.Id), .. pages];
        RebuildLibraryTree();
        return pages.Where(page => page.IsTrashed == (ShowTrash.IsChecked == true))
            .OrderBy(page => page.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    /// <summary>Switches only visible surfaces and navigation cues, keeping the embedded document alive.</summary>
    private void ShowWorkspaceScreen(WorkspaceScreen screen)
    {
        workspaceScreen = screen;
        HomeWorkspace.Visibility = screen == WorkspaceScreen.Home ? Visibility.Visible : Visibility.Hidden;
        LibraryWorkspace.Visibility = screen == WorkspaceScreen.Library ? Visibility.Visible : Visibility.Hidden;
        DocumentWorkspace.Visibility = screen == WorkspaceScreen.Document ? Visibility.Visible : Visibility.Hidden;
        FolderWorkspace.Visibility = screen == WorkspaceScreen.Folder ? Visibility.Visible : Visibility.Hidden;
        GraphWorkspace.Visibility = screen == WorkspaceScreen.Graph ? Visibility.Visible : Visibility.Hidden;
        PersonalWorkspace.Visibility = screen == WorkspaceScreen.Personal ? Visibility.Visible : Visibility.Hidden;
        bool selecting = loading;
        loading = true;
        try
        {
            if (screen != WorkspaceScreen.Document)
            {
                PageList.SelectedItem = null;
                LibraryPageList.SelectedItem = null;
            }
        }
        finally { loading = selecting; }
        AlignTreeSelection();
        UpdateNavigationActions();
    }

    /// <summary>Keeps navigation destinations and entry commands honest during initialization and saves.</summary>
    private void UpdateNavigationActions()
    {
        bool enabled = initialized && !busy && !navigating && !closePending;
        UpdatePersonalNavigation(enabled);
        HomeNavigationButton.IsEnabled = enabled;
        GraphNavigationButton.IsEnabled = enabled;
        AllNotesNavigationButton.IsEnabled = enabled;
        TrashNavigationButton.IsEnabled = enabled;
        LibrarySearchBox.IsEnabled = enabled;
        RecentPagesList.IsEnabled = enabled;
        DashboardSpacesList.IsEnabled = enabled;
        LibraryPageList.IsEnabled = enabled;
        FolderChildrenList.IsEnabled = enabled;
        FolderCreateButton.IsEnabled = enabled && selectedFolder is { IsTrashed: false };
        FolderTrashButton.IsEnabled = enabled && selectedFolder is not null && (selectedFolder.IsTrashed
            || !workspacePages.Any(page => page.ParentId == selectedFolder.Id && !page.IsTrashed));
        GraphNavigationButton.SetResourceReference(StyleProperty, workspaceScreen == WorkspaceScreen.Graph ? "NavigationSelectedButton" : "NavigationButton");
        HomeNavigationButton.SetResourceReference(StyleProperty, workspaceScreen == WorkspaceScreen.Home ? "NavigationSelectedButton" : "NavigationButton");
        AllNotesNavigationButton.SetResourceReference(StyleProperty, workspaceScreen == WorkspaceScreen.Library && libraryScope == LibraryScope.All ? "NavigationSelectedButton" : "NavigationButton");
        TrashNavigationButton.SetResourceReference(StyleProperty, WorkspaceContextPresentation.IsTrashNavigationSelected(libraryScope == LibraryScope.Trash, workspaceScreen is WorkspaceScreen.Library or WorkspaceScreen.Document or WorkspaceScreen.Folder) ? "NavigationSelectedButton" : "NavigationButton");
        EditorBrowser.IsTabStop = current is not null && workspaceScreen == WorkspaceScreen.Document;
    }

    /// <summary>Uses the same filtered records for the sidebar and the main collection view.</summary>
    private void UpdateLibraryOverview(PageDto[] pages, bool searching)
    {
        LibraryPageList.ItemsSource = pages.Select(CreateDashboardPageRow).ToArray();
        LibraryHeading.Text = libraryScope == LibraryScope.Trash ? LocalizationService.Instance["sidebar.trash"]
            : libraryScope == LibraryScope.All ? LocalizationService.Instance["nav.allNotes"]
            : selectedSpace?.Title ?? LocalizationService.Instance["nav.spaces"];
        LibrarySummary.Text = LocalizationService.Instance.FormatCount(searching && pages.Length >= LibrarySearchLimit ? "search.limited" : "library.itemCount", pages.Length);
        LibraryEmptyState.Visibility = pages.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        LibraryEmptyHeading.Text = LocalizationService.Instance[searching ? "search.emptyHeading" : libraryScope == LibraryScope.Trash ? "empty.trashHeading" : "sidebar.emptyNotesHeading"];
        LibraryEmptyBody.Text = LocalizationService.Instance[searching ? "search.emptyBody" : libraryScope == LibraryScope.Trash ? "empty.trashBody" : "home.noRecent"];
        LibraryEmptyAction.Content = LocalizationService.Instance[searching ? "search.clear" : libraryScope == LibraryScope.Trash ? "empty.backToNotes" : "toolbar.newNote"];
    }

    /// <summary>Opens a recent note through the normal capture/save/load pipeline.</summary>
    private async void DashboardPageClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DashboardPageRow row })
        {
            await NavigateToPageAsync(row.Page);
        }
    }

    /// <summary>Offers space creation for a new workspace and note creation once a space exists.</summary>
    private void HomeEmptyCreateClicked(object sender, RoutedEventArgs e)
    {
        if (selectedSpace is SpaceDto)
        {
            NewNoteClicked(sender, e);
        }
        else
        {
            NewSpaceClicked(sender, e);
        }
    }

    /// <summary>Opens a real study space from its Home card.</summary>
    private async void DashboardSpaceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DashboardSpaceRow row })
        {
            await NavigateLibraryAsync(LibraryScope.Space, row.Space.Id);
        }
    }

    /// <summary>Opens the selected note from the main collection rather than exposing a DTO name.</summary>
    private async void LibraryPageSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && !busy && !navigating && LibraryPageList.SelectedItem is DashboardPageRow row)
        {
            await NavigateToPageAsync(row.Page);
        }
    }

    /// <summary>Safely resumes the current note or saves it before opening another selected record.</summary>
    private async Task NavigateToPageAsync(PageDto page)
    {
        if (!initialized || loading || navigating || busy || closePending || disposed)
        {
            return;
        }

        SpaceDto? previousSpace = selectedSpace;
        PageDto? previousFolder = selectedFolder;
        LibraryScope previousScope = libraryScope;
        bool previousTrash = ShowTrash.IsChecked == true;
        bool opened = false;
        navigating = true;
        try
        {
            await RunExclusiveAsync(async () =>
            {
                await SaveCurrentAsync(true);
                PageDto latest = await store.GetPageAsync(page.Id) ?? throw new InvalidOperationException("The selected note is no longer available.");
                loading = true;
                try
                {
                    selectedSpace = workspaceSpaces.FirstOrDefault(space => space.Id == latest.SpaceId);
                    if (latest.IsTrashed)
                    {
                        libraryScope = LibraryScope.Trash;
                    }
                    else if (libraryScope == LibraryScope.Trash)
                    {
                        libraryScope = LibraryScope.Space;
                    }

                    ShowTrash.IsChecked = latest.IsTrashed;
                }
                finally { loading = false; }
                await ReloadPagesAsync();
                if (latest.ItemKind == PageItemKinds.Folder)
                {
                    await ShowFolderCoreAsync(latest);
                }
                else
                {
                    await OpenPageAsync(latest, false);
                }
                opened = true;
            });
            if (!opened)
            {
                selectedSpace = previousSpace;
                selectedFolder = previousFolder;
                libraryScope = previousScope;
                loading = true;
                try { ShowTrash.IsChecked = previousTrash; }
                finally { loading = false; }
                await RunSafelyAsync(ReloadPagesAsync);
            }
            AlignLibrarySelection();
        }
        finally
        {
            navigating = false;
            UpdateActions();
        }
    }

    /// <summary>Runs the actual empty-collection action rather than displaying an unavailable destination.</summary>
    private async void LibraryEmptyActionClicked(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(LibrarySearchBox.Text))
        {
            LibrarySearchBox.Clear();
        }
        else if (libraryScope == LibraryScope.Trash)
        {
            await NavigateLibraryAsync(LibraryScope.All);
        }
        else
        {
            NewNoteClicked(sender, e);
        }
    }

    /// <summary>Collapses navigation without changing scope, document or persistence state.</summary>
    private void ToggleSidebarClicked(object sender, RoutedEventArgs e)
    {
        bool visible = SidebarRegion.Visibility == Visibility.Visible;
        SidebarRegion.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        SidebarColumn.Width = visible ? new GridLength(0) : new GridLength(PreferredSidebarWidth());
    }

    /// <summary>Adapts navigation density to desktop widths without changing operating-system scaling.</summary>
    private double PreferredSidebarWidth() => ActualWidth >= 2600 ? 272 : ActualWidth >= 1700 ? 252 : 232;

    /// <summary>Stacks Home sections on smaller windows and keeps wide-screen reading widths bounded.</summary>
    private void DashboardSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool stack = DashboardBody.ActualWidth < 1000;
        Grid.SetColumnSpan(RecentNotesPanel, stack ? 2 : 1);
        Grid.SetColumn(DashboardSpacesPanel, stack ? 0 : 1);
        Grid.SetRow(DashboardSpacesPanel, stack ? 1 : 0);
        Grid.SetColumnSpan(DashboardSpacesPanel, stack ? 2 : 1);
        DashboardSpacesPanel.Margin = stack ? new Thickness(0, 24, 0, 0) : new Thickness(24, 0, 0, 0);
        if (SidebarRegion.Visibility == Visibility.Visible)
        {
            SidebarColumn.Width = new GridLength(PreferredSidebarWidth());
        }
    }

    /// <summary>Opens the full native type/destination/template form from the top-bar primary command.</summary>
    private async void NewElementClicked(object sender, RoutedEventArgs e) => await CreateFromTopBarAsync();
}
