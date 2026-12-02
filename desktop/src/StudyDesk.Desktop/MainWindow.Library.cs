using System.Windows;
using System.Windows.Controls;
using StudyDesk.Contracts;
using StudyDesk.Desktop.Dialogs;
using StudyDesk.Desktop.Localization;
using StudyDesk.Desktop.Study;

namespace StudyDesk.Desktop;

/// <summary>Owns native hierarchy navigation and container-only folder views without replacing the retained note draft.</summary>
public partial class MainWindow
{
    private SpaceDto? selectedSpace;
    private PageDto? selectedFolder;
    private IReadOnlyList<LibraryTreeNode> libraryRoots = [];

    /// <summary>Reprojects the current cache while retaining expansion, selection and the persisted legacy parent relationships.</summary>
    private void RebuildLibraryTree()
    {
        HashSet<Guid>? expanded = libraryRoots.Count == 0 ? null : LibraryHierarchy.Flatten(libraryRoots)
            .Where(node => node.IsExpanded).Select(node => node.Item?.Id ?? node.Space.Id).ToHashSet();
        Guid? selectedItem = workspaceScreen == WorkspaceScreen.Document ? current?.Id : workspaceScreen == WorkspaceScreen.Folder ? selectedFolder?.Id : null;
        Guid? space = workspaceScreen == WorkspaceScreen.Library && libraryScope == LibraryScope.Space ? selectedSpace?.Id : null;
        libraryRoots = LibraryHierarchy.Build(workspaceSpaces, workspacePages, expanded, selectedItem, space);
        bool previous = loading;
        loading = true;
        try { LibraryTree.ItemsSource = libraryRoots; }
        finally { loading = previous; }
        LibraryHierarchyStatus.Visibility = LibraryHierarchy.Flatten(libraryRoots).Any(node => node.HasHierarchyWarning) ? Visibility.Visible : Visibility.Collapsed;
        UpdateLibraryTreeVisibility(!string.IsNullOrWhiteSpace(LibrarySearchBox.Text));
    }

    /// <summary>Shows search hits separately; a search never destroys the hierarchy or its expansion state.</summary>
    private void UpdateLibraryTreeVisibility(bool searching)
    {
        LibraryTree.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        PageList.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        SidebarEmptyOverlay.Visibility = (searching ? PageList.Items.Count == 0 : workspaceSpaces.Length == 0) ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Aligns only visual selection; it never saves, clears or navigates the current document.</summary>
    private void AlignTreeSelection()
    {
        bool previous = loading;
        loading = true;
        try
        {
            foreach (LibraryTreeNode node in LibraryHierarchy.Flatten(libraryRoots))
            {
                node.IsSelected = workspaceScreen == WorkspaceScreen.Document ? node.Item?.Id == current?.Id && node.Item is not null
                    : workspaceScreen == WorkspaceScreen.Folder ? node.Item?.Id == selectedFolder?.Id && node.Item is not null
                    : workspaceScreen == WorkspaceScreen.Library && libraryScope == LibraryScope.Space && node.IsSpace && node.Space.Id == selectedSpace?.Id;
            }
        }
        finally { loading = previous; }
    }

    /// <summary>Routes a selected real node through the existing save gate; expansion alone has no navigation side effect.</summary>
    private async void LibraryTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (!initialized || loading || busy || navigating || closePending || disposed || e.NewValue is not LibraryTreeNode node)
        {
            return;
        }

        if ((workspaceScreen == WorkspaceScreen.Document && node.Item?.Id == current?.Id && node.Item is not null)
            || (workspaceScreen == WorkspaceScreen.Folder && node.Item?.Id == selectedFolder?.Id && node.Item is not null)
            || (workspaceScreen == WorkspaceScreen.Library && libraryScope == LibraryScope.Space && node.IsSpace && node.Space.Id == selectedSpace?.Id))
        {
            return;
        }

        if (node.IsSpace)
        {
            await NavigateLibraryAsync(LibraryScope.Space, node.Space.Id);
        }
        else if (node.Item is PageDto page)
        {
            await NavigateToPageAsync(page);
        }

        AlignTreeSelection();
    }

    /// <summary>Creates directly inside the clicked space/folder, independently of the retained editor note.</summary>
    private async void TreeCreateClicked(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: LibraryTreeNode node } && node.CanCreateChildren)
        {
            await ShowCreateItemAsync(PageItemKinds.Note, node.Space.Id, node.Item?.Id, inferParent: false);
        }
    }

    /// <summary>Flushes existing work and writes only an explicitly approved type, model and destination.</summary>
    private async Task ShowCreateItemAsync(string initialKind, Guid? spaceId = null, Guid? parentId = null, bool inferParent = true)
    {
        if (!initialized || busy || navigating || closePending)
        {
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            await RefreshDashboardAsync();
            if (workspaceSpaces.Length == 0)
            {
                MessageBox.Show(this, LocalizationService.Instance["error.createSpaceFirst"], LocalizationService.Instance["app.title"], MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            Guid? destination = spaceId ?? selectedSpace?.Id;
            Guid? folder = !inferParent ? parentId : parentId ?? (workspaceScreen == WorkspaceScreen.Folder ? selectedFolder?.Id
                : workspaceScreen == WorkspaceScreen.Document ? current?.ParentId : null);
            CreateItemDialog dialog = new(this, workspaceSpaces, workspacePages, destination, folder, initialKind);
            if (dialog.ShowDialog() != true || dialog.Value is not ItemCreationRequest request)
            {
                return;
            }

            Guid id = Guid.NewGuid();
            await store.CreateItemAsync(id, request.SpaceId, request.ParentId, request.Title, request.ItemKind, request.ContentJson);
            libraryScope = LibraryScope.Space;
            loading = true;
            ShowTrash.IsChecked = false;
            loading = false;
            await ReloadSpacesAsync(request.SpaceId);
            PageDto created = await store.GetPageAsync(id) ?? throw new InvalidOperationException("The new item could not be reloaded.");
            if (created.ItemKind == PageItemKinds.Folder)
            {
                await ShowFolderCoreAsync(created);
            }
            else
            {
                await OpenPageAsync(created, true);
            }

            RebuildLibraryTree();
        });
    }

    /// <summary>Displays the folder's children without loading any folder content into the text editor.</summary>
    private async Task ShowFolderCoreAsync(PageDto folder)
    {
        if (folder.ItemKind != PageItemKinds.Folder)
        {
            throw new InvalidOperationException("The selected item is not a folder.");
        }

        await RefreshFolderAsync(folder);
        ShowWorkspaceScreen(WorkspaceScreen.Folder);
        AlignLibrarySelection();
    }

    /// <summary>Reads real immediate children; active children prevent ambiguous single-folder trash operations.</summary>
    private async Task RefreshFolderAsync(PageDto? requestedFolder = null)
    {
        if ((requestedFolder ?? selectedFolder) is not PageDto retained)
        {
            return;
        }

        PageDto folder = await store.GetPageAsync(retained.Id) ?? throw new InvalidOperationException("The folder is no longer available.");
        if (folder.ItemKind != PageItemKinds.Folder)
        {
            throw new InvalidOperationException("The folder type changed outside the current view.");
        }

        PageDto[] pages = (await store.GetPagesAsync(folder.SpaceId)).ToArray();
        PageDto[] children = pages.Where(page => page.ParentId == folder.Id && !page.IsTrashed)
            .OrderBy(page => page.ItemKind == PageItemKinds.Folder ? 0 : 1).ThenBy(page => page.Title, StringComparer.CurrentCultureIgnoreCase).ToArray();
        selectedFolder = folder;
        selectedSpace = workspaceSpaces.FirstOrDefault(space => space.Id == folder.SpaceId);
        workspacePages = [.. workspacePages.Where(page => page.SpaceId != folder.SpaceId), .. pages];
        FolderTitle.Text = folder.Title;
        FolderLocation.Text = selectedSpace?.Title ?? LocalizationService.Instance["details.localSpace"];
        FolderChildrenList.ItemsSource = children.Select(CreateDashboardPageRow).ToArray();
        FolderCount.Text = LocalizationService.Instance.FormatCount("folder.childCount", children.Length);
        FolderEmptyState.Visibility = children.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        FolderCreateButton.IsEnabled = !folder.IsTrashed;
        FolderTrashButton.IsEnabled = folder.IsTrashed || children.Length == 0;
        FolderTrashButton.Content = LocalizationService.Instance[folder.IsTrashed ? "actions.restore" : "actions.trash"];
        FolderTrashHint.Text = LocalizationService.Instance[children.Length == 0 ? "folder.trashEmpty" : "folder.trashBlocked"];
        RebuildLibraryTree();
    }

    /// <summary>Opens a selected child through the same saved navigation path as the tree.</summary>
    private async void FolderChildSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!loading && FolderChildrenList.SelectedItem is DashboardPageRow row)
        {
            await NavigateToPageAsync(row.Page);
        }
    }
    /// <summary>Creates in the currently displayed container instead of editing the folder itself.</summary>
    private async void FolderCreateClicked(object sender, RoutedEventArgs e)
    {
        if (selectedFolder is PageDto folder)
        {
            await ShowCreateItemAsync(PageItemKinds.Note, folder.SpaceId, folder.Id, inferParent: false);
        }
    }
    /// <summary>Trashes or restores only a permissible folder, with the durable store enforcing the child invariant.</summary>
    private async void FolderTrashClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized || busy || navigating || closePending || disposed || selectedFolder is not PageDto folder)
        {
            return;
        }

        if (!folder.IsTrashed && MessageBox.Show(this, LocalizationService.Instance["folder.trashConfirm"], LocalizationService.Instance["app.title"], MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            await store.SetPageTrashAsync(folder.Id, !folder.IsTrashed);
            selectedFolder = await store.GetPageAsync(folder.Id) ?? throw new InvalidOperationException("The folder could not be reloaded.");
            await RefreshFolderAsync();
            await ReloadPagesAsync();
        });
    }

    /// <summary>Opens the actual local graph after preserving pending note and study drafts.</summary>
    private async void GraphClicked(object sender, RoutedEventArgs e)
    {
        if (!initialized || busy || navigating || closePending || disposed)
        {
            return;
        }

        await RunExclusiveAsync(async () =>
        {
            await SaveCurrentAsync(true);
            await RefreshDashboardAsync();
            WorkspaceGraph.SetPages(workspaceSpaces, workspacePages);
            ShowWorkspaceScreen(WorkspaceScreen.Graph);
        });
    }
    /// <summary>Follows a graph node using a fresh authorized local lookup and the normal draft-safe navigation gate.</summary>
    private async void GraphPageRequested(object? sender, Guid pageId)
    {
        if (!initialized || busy || navigating || closePending || disposed)
        {
            return;
        }

        await RunSafelyAsync(async () =>
        {
            PageDto? page = await store.GetPageAsync(pageId);
            if (page is not null && !page.IsTrashed && page.ItemKind != PageItemKinds.Folder)
            {
                await NavigateToPageAsync(page);
            }
        });
    }
}
