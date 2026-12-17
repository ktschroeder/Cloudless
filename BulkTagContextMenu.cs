using System.Windows;
using System.Windows.Controls;

namespace Cloudless;

internal static class BulkTagContextMenu
{
    public static ContextMenu Create(
        Action selectAll,
        Action clearSelection,
        Func<Task> openInNewWindows,
        Func<string, Task> openOnPage,
        Func<bool> canViewImageDetails,
        Action viewImageDetails,
        Func<Task> sendSelectionToFilmstrip,
        Func<MediaSortOrder, Task> sortItems,
        Func<MediaSortOrder> getCurrentSortOrder,
        Action editTags,
        Action addBookmarks,
        Action removeBookmarks)
    {
        var menu = new ContextMenu();

        var selectAllItem = new MenuItem { Header = "Select all" };
        selectAllItem.Click += (_, _) => selectAll();
        menu.Items.Add(selectAllItem);

        var clearSelectionItem = new MenuItem { Header = "Clear selection" };
        clearSelectionItem.Click += (_, _) => clearSelection();
        menu.Items.Add(clearSelectionItem);

        var separator = new MenuItem
        {
            IsEnabled = false,
            Padding = new Thickness(0),
            Tag = "FULL_WIDTH_SEPARATOR",
            Style = (Style)Application.Current.FindResource("ContextMenuFullWidthSeparator")
        };
        menu.Items.Add(separator);

        var openInNewWindowsItem = new MenuItem { Header = "Open selected in new windows" };
        openInNewWindowsItem.Click += async (_, _) => await openInNewWindows();
        menu.Items.Add(openInNewWindowsItem);

        var openOnPageItem = new MenuItem { Header = "Open selected on page" };
        openOnPageItem.Items.Add(CreatePageTargetItem("Previous inactive", "pi", openOnPage));
        openOnPageItem.Items.Add(CreatePageTargetItem("Previous active", "pa", openOnPage));
        openOnPageItem.Items.Add(CreatePageTargetItem("Next active", "na", openOnPage));
        openOnPageItem.Items.Add(CreatePageTargetItem("Next inactive", "ni", openOnPage));

        var pageIndexItem = new MenuItem { Header = "Page index" };
        for (int pageIndex = 1; pageIndex <= 20; pageIndex++)
            pageIndexItem.Items.Add(CreatePageTargetItem(pageIndex.ToString(), pageIndex.ToString(), openOnPage));
        openOnPageItem.Items.Add(pageIndexItem);
        menu.Items.Add(openOnPageItem);

        var imageDetailsItem = new MenuItem { Header = "View image details", IsEnabled = canViewImageDetails() };
        imageDetailsItem.Click += (_, _) =>
        {
            if (canViewImageDetails())
                viewImageDetails();
        };
        menu.Items.Add(imageDetailsItem);
        menu.Opened += (_, _) => imageDetailsItem.IsEnabled = canViewImageDetails();

        var sendToFilmstripItem = new MenuItem { Header = "Send selection to filmstrip" };
        sendToFilmstripItem.Click += async (_, _) => await sendSelectionToFilmstrip();
        menu.Items.Add(sendToFilmstripItem);

        var sortItem = new MenuItem { Header = "Sort" };
        var sortOptions = new[]
        {
            CreateSortItem("Default", MediaSortOrder.Default, sortItems),
            CreateSortItem("Default (desc)", MediaSortOrder.DefaultDescending, sortItems),
            CreateSortItem("Filename", MediaSortOrder.Filename, sortItems),
            CreateSortItem("Filename (desc)", MediaSortOrder.FilenameDescending, sortItems),
            CreateSortItem("Filetype", MediaSortOrder.Filetype, sortItems),
            CreateSortItem("Filetype (desc)", MediaSortOrder.FiletypeDescending, sortItems),
            CreateSortItem("CreatedOn", MediaSortOrder.CreatedOn, sortItems),
            CreateSortItem("CreatedOn (desc)", MediaSortOrder.CreatedOnDescending, sortItems),
            CreateSortItem("ModifiedOn", MediaSortOrder.ModifiedOn, sortItems),
            CreateSortItem("ModifiedOn (desc)", MediaSortOrder.ModifiedOnDescending, sortItems),
            CreateSortItem("Size", MediaSortOrder.Size, sortItems),
            CreateSortItem("Size (desc)", MediaSortOrder.SizeDescending, sortItems)
        };
        foreach (MenuItem sortOption in sortOptions)
            sortItem.Items.Add(sortOption);
        sortItem.SubmenuOpened += (_, _) =>
        {
            MediaSortOrder currentSortOrder = getCurrentSortOrder();
            foreach (MenuItem sortOption in sortOptions)
                sortOption.IsChecked = Equals(sortOption.Tag, currentSortOrder);
        };
        menu.Items.Add(sortItem);

        var openActionsSeparator = new MenuItem
        {
            IsEnabled = false,
            Padding = new Thickness(0),
            Tag = "FULL_WIDTH_SEPARATOR",
            Style = (Style)Application.Current.FindResource("ContextMenuFullWidthSeparator")
        };
        menu.Items.Add(openActionsSeparator);

        var editTagsItem = new MenuItem { Header = "Edit tags for selected" };
        editTagsItem.Click += (_, _) => editTags();
        menu.Items.Add(editTagsItem);

        var bookmarkSeparator = new MenuItem
        {
            IsEnabled = false,
            Padding = new Thickness(0),
            Tag = "FULL_WIDTH_SEPARATOR",
            Style = (Style)Application.Current.FindResource("ContextMenuFullWidthSeparator")
        };
        menu.Items.Add(bookmarkSeparator);

        var addBookmarksItem = new MenuItem { Header = "Bookmark selected" };
        addBookmarksItem.Click += (_, _) => addBookmarks();
        menu.Items.Add(addBookmarksItem);

        var removeBookmarksItem = new MenuItem { Header = "Remove bookmarks from selected" };
        removeBookmarksItem.Click += (_, _) => removeBookmarks();
        menu.Items.Add(removeBookmarksItem);

        menu.ItemsPanel = (ItemsPanelTemplate)Application.Current.FindResource("FullWidthItemsPanelTemplate");
        menu.SetResourceReference(Control.BackgroundProperty, "SecondaryBackground");
        menu.SetResourceReference(Control.BorderBrushProperty, "PrimaryButtonBorderBrush");
        return menu;
    }

    private static MenuItem CreatePageTargetItem(string header, string target, Func<string, Task> openOnPage)
    {
        var item = new MenuItem { Header = header };
        item.Click += async (_, _) => await openOnPage(target);
        return item;
    }

    private static MenuItem CreateSortItem(string header, MediaSortOrder sortOrder, Func<MediaSortOrder, Task> sortItems)
    {
        var item = new MenuItem { Header = header, IsCheckable = true, Tag = sortOrder };
        item.Click += async (_, _) => await sortItems(sortOrder);
        return item;
    }
}
