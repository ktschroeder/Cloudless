using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class GalleryWindowSelectionUiTests
{
    [Fact]
    public void GalleryScrollViewerScrollsVerticallyAcrossItsContent()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? gallery = null;
            try
            {
                gallery = new GalleryWindow(Array.Empty<string>())
                {
                    SizeToContent = SizeToContent.Manual,
                    Width = 420,
                    Height = 300
                };
                var scrollViewer = GetField<ScrollViewer>(gallery, "GalleryScrollViewer");
                scrollViewer.Content = new Border { Height = 1200 };
                gallery.Show();
                gallery.UpdateLayout();

                Assert.True(scrollViewer.ScrollableHeight > 100);

                scrollViewer.ScrollToVerticalOffset(100);
                gallery.UpdateLayout();
                Assert.Equal(100, scrollViewer.VerticalOffset, 1);

                scrollViewer.ScrollToVerticalOffset(double.MaxValue);
                gallery.UpdateLayout();
                Assert.Equal(scrollViewer.ScrollableHeight, scrollViewer.VerticalOffset, 1);

                scrollViewer.ScrollToVerticalOffset(double.MinValue);
                gallery.UpdateLayout();
                Assert.Equal(0, scrollViewer.VerticalOffset, 1);
            }
            finally
            {
                gallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void ClickSelectionSupportsShiftRangesAndControlToggles()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? gallery = null;
            try
            {
                gallery = new GalleryWindow(Enumerable.Range(0, 5).Select(index => $"image-{index}.jpg"));
                var items = gallery.GalleryImages.ToArray();
                InvokeSelectGalleryItem(gallery, items[1], ModifierKeys.None);
                InvokeSelectGalleryItem(gallery, items[3], ModifierKeys.Shift);

                AssertSelectedIndices(items, 1, 2, 3);

                InvokeSelectGalleryItem(gallery, items[2], ModifierKeys.Control);

                AssertSelectedIndices(items, 1, 3);
                Assert.Equal("2 selected", GetField<TextBlock>(gallery, "SelectionCountText").Text);
            }
            finally
            {
                gallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SortOrderDropdownContainsEverySortOrder()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? gallery = null;
            try
            {
                gallery = new GalleryWindow(new[] { "image.jpg" });
                var sortOrderComboBox = GetField<ComboBox>(gallery, "SortOrderComboBox");
                string[] sortOrders = sortOrderComboBox.Items
                    .OfType<ComboBoxItem>()
                    .Select(item => Assert.IsType<string>(item.Tag))
                    .ToArray();

                Assert.Equal(Enum.GetNames<MediaSortOrder>(), sortOrders);
            }
            finally
            {
                gallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SortOrderSelectionIsRestoredAcrossGalleryWindows()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? firstGallery = null;
            GalleryWindow? secondGallery = null;
            try
            {
                firstGallery = new GalleryWindow(new[] { "c.jpg", "a.jpg", "b.jpg" });
                var sortOrderComboBox = GetField<ComboBox>(firstGallery, "SortOrderComboBox");
                sortOrderComboBox.SelectedItem = sortOrderComboBox.Items
                    .OfType<ComboBoxItem>()
                    .Single(item => Equals(item.Tag, MediaSortOrder.Filename.ToString()));

                secondGallery = new GalleryWindow(new[] { "z.jpg", "a.jpg" });
                Assert.Equal(new[] { "a.jpg", "z.jpg" }, secondGallery.GalleryImages.Select(item => item.FilePath));
            }
            finally
            {
                if (firstGallery != null)
                {
                    var sortOrderComboBox = GetField<ComboBox>(firstGallery, "SortOrderComboBox");
                    sortOrderComboBox.SelectedItem = sortOrderComboBox.Items
                        .OfType<ComboBoxItem>()
                        .Single(item => Equals(item.Tag, MediaSortOrder.Default.ToString()));
                }
                secondGallery?.Close();
                firstGallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SortingChangesGalleryOrderWithoutLosingSelectedItems()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? gallery = null;
            try
            {
                gallery = new GalleryWindow(new[] { "c.jpg", "a.jpg", "b.jpg" });
                gallery.GalleryImages[0].IsSelected = true;
                var sortMethod = typeof(GalleryWindow).GetMethod("SortGalleryAsync", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(sortMethod);
                ((Task)sortMethod!.Invoke(gallery, new object[] { MediaSortOrder.Filename })!).GetAwaiter().GetResult();

                Assert.Equal(new[] { "a.jpg", "b.jpg", "c.jpg" }, gallery.GalleryImages.Select(item => item.FilePath));
                Assert.True(Assert.Single(gallery.GalleryImages, item => item.FilePath == "c.jpg").IsSelected);
                Assert.Equal("1 selected", GetField<TextBlock>(gallery, "SelectionCountText").Text);
            }
            finally
            {
                gallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void KeyboardNavigationStartsAtAnEdgeAndShiftExtendsTheFocusedRange()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GalleryWindow? gallery = null;
            try
            {
                gallery = new GalleryWindow(Enumerable.Range(0, 4).Select(index => $"image-{index}.jpg"));
                InvokeMoveGallerySelection(gallery, Key.Left, extendSelection: false);
                AssertSelectedIndices(gallery.GalleryImages.ToArray(), 3);

                InvokeMoveGallerySelection(gallery, Key.Left, extendSelection: true);

                AssertSelectedIndices(gallery.GalleryImages.ToArray(), 2, 3);
                Assert.Equal("2 selected", GetField<TextBlock>(gallery, "SelectionCountText").Text);
            }
            finally
            {
                gallery?.Close();
                ShutdownApplication(app);
            }
        });
    }

    private static void InvokeSelectGalleryItem(GalleryWindow gallery, GalleryItem item, ModifierKeys modifiers)
    {
        var method = typeof(GalleryWindow).GetMethod("SelectGalleryItem", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(gallery, new object[] { item, modifiers });
    }

    private static void InvokeMoveGallerySelection(GalleryWindow gallery, Key key, bool extendSelection)
    {
        var method = typeof(GalleryWindow).GetMethod("MoveGallerySelection", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(gallery, new object[] { key, extendSelection });
    }

    private static void AssertSelectedIndices(GalleryItem[] items, params int[] expectedIndices)
    {
        Assert.Equal(expectedIndices, items
            .Select((item, index) => (item, index))
            .Where(pair => pair.item.IsSelected)
            .Select(pair => pair.index));
    }

    private static T GetField<T>(object instance, string name)
    {
        FieldInfo field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        return (T)field.GetValue(instance)!;
    }

    private static App CreateApplication()
    {
        ResetWpfApplicationSingletonForTestIsolation();
        App.SuppressStartupForUiTests = true;
        var app = new App();
        app.InitializeComponent();
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        ThemeManager.ApplyThemeGlobalResources("Dark");
        return app;
    }

    private static void ShutdownApplication(App app)
    {
        app.Shutdown();
        App.SuppressStartupForUiTests = false;
        ResetWpfApplicationSingletonForTestIsolation();
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure != null)
            throw new Xunit.Sdk.XunitException($"Gallery selection UI test failed: {failure}");
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
    }
}
