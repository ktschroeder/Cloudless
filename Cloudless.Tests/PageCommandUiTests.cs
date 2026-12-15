using System.Reflection;
using System.Windows;
using System.Windows.Input;
using Xunit;

namespace Cloudless.Tests;

[Collection("WPF command palette")]
[Trait("Category", "InteractiveUI")]
public sealed class PageCommandUiTests
{
    [Fact]
    public void BringPageCommandMovesCurrentWindowAndSwitchesView()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var movedWindow = CreateMediaWindow(1, "moved.jpg");
                var remainingWindow = CreateMediaWindow(1, "remaining.jpg");
                var targetWindow = CreateMediaWindow(2, "target.jpg");

                movedWindow.ExecuteCommand("p 2 bring").GetAwaiter().GetResult();

                Assert.Equal(2, GetPageIndex(movedWindow));
                Assert.Equal(2, settings.CurrentPage);
                Assert.True(movedWindow.IsVisible);
                Assert.True(targetWindow.IsVisible);
                Assert.False(remainingWindow.IsVisible);
                Assert.Equal(1, GetPageIndex(remainingWindow));
                Assert.Equal("2", PageIndexToastOverlay.GlobalPageIndexText);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void ReverseDirectionMarqueeSelectsVisibleWindowsIntersectingItsRectangle()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            GlobalMouseModeManager.ClearSelection();
            MainWindow? first = null;
            MainWindow? second = null;
            MainWindow? outside = null;
            MainWindow? minimized = null;
            try
            {
                first = CreateMarqueeWindow(100, 100);
                second = CreateMarqueeWindow(400, 100);
                outside = CreateMarqueeWindow(100, 300);
                minimized = CreateMarqueeWindow(400, 300);
                minimized.WindowState = WindowState.Minimized;

                Point dragStart = second.PointToScreen(new Point(second.ActualWidth, second.ActualHeight));
                Point dragEnd = first.PointToScreen(new Point(0, 0));
                var createRectangle = typeof(MainWindow).GetMethod("CreateScreenRectangle", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(createRectangle);
                var selectionRectangle = Assert.IsType<Rect>(createRectangle!.Invoke(null, new object[] { dragStart, dragEnd }));

                var selectIntersecting = typeof(MainWindow).GetMethod("SelectWindowsIntersecting", BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(selectIntersecting);
                selectIntersecting!.Invoke(null, new object[] { selectionRectangle });

                Assert.True(GlobalMouseModeManager.IsSelected(first));
                Assert.True(GlobalMouseModeManager.IsSelected(second));
                Assert.False(GlobalMouseModeManager.IsSelected(outside));
                Assert.False(GlobalMouseModeManager.IsSelected(minimized));
                Assert.Equal(2, GlobalMouseModeManager.SelectedWindowCount);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.ClearSelection();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void PageTransitionPreservesZOrderOfAlwaysOnBottomWindows()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var pageOneWindow = CreateMediaWindow(1, "page-one.jpg");
                var firstBottommostWindow = CreateMediaWindow(2, "first-bottommost.jpg");
                var secondBottommostWindow = CreateMediaWindow(2, "second-bottommost.jpg");
                firstBottommostWindow.Bottommost = true;
                secondBottommostWindow.Bottommost = true;

                pageOneWindow.SwapViewToPage(2, fromSlideshow: true);
                firstBottommostWindow.SendWindowToBack();
                secondBottommostWindow.SendWindowToBack();
                Assert.Same(firstBottommostWindow, GetTopmostWindow(firstBottommostWindow, secondBottommostWindow));

                firstBottommostWindow.SwapViewToPage(1, fromSlideshow: true);
                pageOneWindow.SwapViewToPage(2, fromSlideshow: true);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    new Action(() => { }),
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle);

                Assert.Same(firstBottommostWindow, GetTopmostWindow(firstBottommostWindow, secondBottommostWindow));
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void StandaloneMinimizeCommandsOnlyAffectTheCurrentWindow()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var current = CreateMediaWindow(1, "current.jpg");
                var other = CreateMediaWindow(1, "other.jpg");

                current.ExecuteCommand("m").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Minimized, current.WindowState);
                Assert.Equal(WindowState.Normal, other.WindowState);

                current.ExecuteCommand("um").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Normal, current.WindowState);
                Assert.Equal(WindowState.Normal, other.WindowState);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void CloseUiHonorsWrapperScopeAndPreservesMainWindowsAndMedia()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var current = CreateMediaWindow(1, "current.jpg");
                var other = CreateMediaWindow(2, "other.jpg");
                bool currentChildClosed = false;
                bool otherChildClosed = false;
                var currentChild = new Window { Owner = current };
                var otherChild = new Window { Owner = other };
                currentChild.Closed += (_, _) => currentChildClosed = true;
                otherChild.Closed += (_, _) => otherChildClosed = true;
                currentChild.Show();
                otherChild.Show();

                current.ExecuteCommand("other closeui").GetAwaiter().GetResult();

                Assert.False(currentChildClosed);
                Assert.True(otherChildClosed);
                Assert.True(current.IsLoaded);
                Assert.True(other.IsLoaded);
                Assert.Equal("current.jpg", GetImagePath(current));
                Assert.Equal("other.jpg", GetImagePath(other));

                bool secondOtherChildClosed = false;
                var secondOtherChild = new Window { Owner = other };
                secondOtherChild.Closed += (_, _) => secondOtherChildClosed = true;
                secondOtherChild.Show();

                current.ExecuteCommand("all closeui").GetAwaiter().GetResult();

                Assert.True(currentChildClosed);
                Assert.True(secondOtherChildClosed);
                Assert.True(current.IsLoaded);
                Assert.True(other.IsLoaded);
                Assert.Equal("current.jpg", GetImagePath(current));
                Assert.Equal("other.jpg", GetImagePath(other));
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void UnminimizeAllPreventsHiddenWindowsFromBeingReminimizedOnPageReveal()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var firstPageWindow = CreateMediaWindow(1, "first-page.jpg");
                var secondPageWindow = CreateMediaWindow(2, "second-page.jpg");
                var thirdPageWindow = CreateMediaWindow(3, "third-page.jpg");

                firstPageWindow.SwapViewToPage(2);
                Assert.Equal(WindowState.Minimized, firstPageWindow.WindowState);

                secondPageWindow.ExecuteCommand("m all").GetAwaiter().GetResult();
                Assert.Equal(WindowState.Minimized, firstPageWindow.WindowState);

                secondPageWindow.ExecuteCommand("um all").GetAwaiter().GetResult();
                Assert.Equal(WindowState.Minimized, firstPageWindow.WindowState);
                Assert.False(firstPageWindow.ShowInTaskbar);

                secondPageWindow.SwapViewToPage(3);
                thirdPageWindow.SwapViewToPage(1);

                Assert.Equal(WindowState.Normal, firstPageWindow.WindowState);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SelectedScopeMinimizesAndUnminimizesOnlySelectedWindows()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var selectedWindow = CreateMediaWindow(1, "selected.jpg");
                var otherWindow = CreateMediaWindow(1, "other.jpg");
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SelectWindow(selectedWindow);

                otherWindow.ExecuteCommand("m sel").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Minimized, selectedWindow.WindowState);
                Assert.Equal(WindowState.Normal, otherWindow.WindowState);

                otherWindow.ExecuteCommand("um sel").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Normal, selectedWindow.WindowState);
                Assert.Equal(WindowState.Normal, otherWindow.WindowState);

                selectedWindow.WindowState = WindowState.Minimized;
                otherWindow.WindowState = WindowState.Minimized;
                selectedWindow.ExecuteCommand("um others").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Minimized, selectedWindow.WindowState);
                Assert.Equal(WindowState.Normal, otherWindow.WindowState);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.ClearSelection();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void OriginWrapperExecutesCommandsOnlyForWindowsWithTheSameOrigin()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var first = CreateMediaWindow(1, "origin-first.jpg");
                var second = CreateMediaWindow(1, "origin-second.jpg");
                var unrelated = CreateMediaWindow(1, "origin-unrelated.jpg");
                SetField(first, "imageOriginalWorkspaceName", "shared-origin");
                SetField(second, "imageOriginalWorkspaceName", "shared-origin");
                SetField(unrelated, "imageOriginalWorkspaceName", "different-origin");
                string? unrelatedInitialMessage = unrelated.LastMessage;

                first.ExecuteCommand("origin echo origin-wrapper-test").GetAwaiter().GetResult();

                Assert.Equal("echo: origin-wrapper-test", first.LastMessage);
                Assert.Equal("echo: origin-wrapper-test", second.LastMessage);
                Assert.Equal(unrelatedInitialMessage, unrelated.LastMessage);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void ThisPageWrapperUsesTheCurrentlyShownPageRatherThanTheInvokerWindowPage()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 2;
                var invoker = CreateMediaWindow(1, "thispage-invoker.jpg");
                var firstOnShownPage = CreateMediaWindow(2, "thispage-first.jpg");
                var secondOnShownPage = CreateMediaWindow(2, "thispage-second.jpg");
                string? invokerInitialMessage = invoker.LastMessage;

                invoker.ExecuteCommand("thispage echo thispage-wrapper-test").GetAwaiter().GetResult();

                Assert.Equal(invokerInitialMessage, invoker.LastMessage);
                Assert.Equal("echo: thispage-wrapper-test", firstOnShownPage.LastMessage);
                Assert.Equal("echo: thispage-wrapper-test", secondOnShownPage.LastMessage);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void ThisPageTargetMinimizesAndUnminimizesOnlyWindowsOnTheCurrentlyShownPage()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 2;
                var invoker = CreateMediaWindow(1, "thispage-target-invoker.jpg");
                var onShownPage = CreateMediaWindow(2, "thispage-target-current.jpg");
                var alsoOnShownPage = CreateMediaWindow(2, "thispage-target-also.jpg");

                invoker.ExecuteCommand("m thispage").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Normal, invoker.WindowState);
                Assert.Equal(WindowState.Minimized, onShownPage.WindowState);
                Assert.Equal(WindowState.Minimized, alsoOnShownPage.WindowState);

                invoker.ExecuteCommand("um thispage").GetAwaiter().GetResult();

                Assert.Equal(WindowState.Normal, invoker.WindowState);
                Assert.Equal(WindowState.Normal, onShownPage.WindowState);
                Assert.Equal(WindowState.Normal, alsoOnShownPage.WindowState);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SelectionModeWheelCyclesOverlappingWindowsAndCtrlWheelChangesPages()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            var originalMouseMode = GlobalMouseModeManager.CurrentMode;
            try
            {
                settings.CurrentPage = 1;
                var first = new MainWindow(string.Empty, 800, 600, workspaceLoad: true)
                {
                    Left = 120,
                    Top = 120
                };
                var second = new MainWindow(string.Empty, 800, 600, workspaceLoad: true)
                {
                    Left = 120,
                    Top = 120
                };
                first.Show();
                second.Show();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Selection);
                first.SetWindowCropMode(true);
                first.SetWindowCropMode(false);
                var previousOverlay = GetField<MultifunctionalOverlayWindow>(first, "_multifunctionalOverlayWindow");
                GlobalMouseModeManager.SelectWindow(first);
                var selectedOverlay = GetField<MultifunctionalOverlayWindow>(first, "_multifunctionalOverlayWindow");
                Assert.NotSame(previousOverlay, selectedOverlay);
                Assert.Equal(Visibility.Collapsed, GetField<System.Windows.Shapes.Rectangle>(selectedOverlay, "_cropBorderVisual").Visibility);

                first.SetWindowCropMode(true);
                var cropOverlay = GetField<MultifunctionalOverlayWindow>(first, "_multifunctionalOverlayWindow");
                Assert.NotSame(selectedOverlay, cropOverlay);
                Assert.Equal(Visibility.Visible, GetField<System.Windows.Shapes.Rectangle>(cropOverlay, "_cropBorderVisual").Visibility);

                MainWindow topmost = GetTopmostWindow(first, second);
                Point cursorPosition = topmost.PointToScreen(new Point(100, 100));
                Assert.True(first.HandleSelectionModeMouseWheel(-120, ModifierKeys.None, cursorPosition).GetAwaiter().GetResult());
                Assert.Same(first, Assert.Single(GlobalMouseModeManager.GetSelectedWindows()));
                Assert.NotSame(topmost, GetTopmostWindow(first, second));
                Assert.True(first.HandleSelectionModeMouseWheel(-120, ModifierKeys.None, cursorPosition).GetAwaiter().GetResult());
                Assert.Same(first, Assert.Single(GlobalMouseModeManager.GetSelectedWindows()));
                Assert.Same(topmost, GetTopmostWindow(first, second));

                second.Hide();
                GlobalMouseModeManager.ResetOverlapWindowCycle();
                Assert.True(first.HandleSelectionModeMouseWheel(-120, ModifierKeys.None, cursorPosition).GetAwaiter().GetResult());
                Assert.Same(first, Assert.Single(GlobalMouseModeManager.GetSelectedWindows()));

                Assert.True(first.HandleSelectionModeMouseWheel(-120, ModifierKeys.Control, cursorPosition).GetAwaiter().GetResult());
                Assert.Equal(2, settings.CurrentPage);
                Assert.True(first.HandleSelectionModeMouseWheel(120, ModifierKeys.Control, cursorPosition).GetAwaiter().GetResult());
                Assert.Equal(1, settings.CurrentPage);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.SetMode(originalMouseMode);
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void MousePagingModeWheelCyclesPagesAndWrapsAtTheEnds()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            var originalMouseMode = GlobalMouseModeManager.CurrentMode;
            try
            {
                settings.CurrentPage = 20;
                var pageTwentyWindow = CreateMediaWindow(20, "page-twenty.jpg");
                var pageOneWindow = CreateMediaWindow(1, "page-one.jpg");
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Paging);

                pageTwentyWindow.HandleMousePagingWheel(-120);

                Assert.Equal(1, settings.CurrentPage);
                Assert.False(pageTwentyWindow.IsVisible);
                Assert.True(pageOneWindow.IsVisible);

                pageOneWindow.HandleMousePagingWheel(120);

                Assert.Equal(20, settings.CurrentPage);
                Assert.True(pageTwentyWindow.IsVisible);
                Assert.False(pageOneWindow.IsVisible);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.SetMode(originalMouseMode);
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void MousePagingModeCarriesSelectionByTheSamePageDelta()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            var originalMouseMode = GlobalMouseModeManager.CurrentMode;
            try
            {
                settings.CurrentPage = 2;
                var selectedWindowOnPageOne = CreateMediaWindow(1, "selected-page-one.jpg");
                var draggedWindowOnPageTwo = CreateMediaWindow(2, "dragged-page-two.jpg");
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SelectWindow(selectedWindowOnPageOne);
                GlobalMouseModeManager.SelectWindow(draggedWindowOnPageTwo);
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Paging);
                SetField(draggedWindowOnPageTwo, "isMousePagingDragPending", true);
                SetField(draggedWindowOnPageTwo, "mousePagingDragWindows", new[]
                {
                    selectedWindowOnPageOne,
                    draggedWindowOnPageTwo
                });

                draggedWindowOnPageTwo.HandleMousePagingWheel(-120);

                Assert.Equal(3, settings.CurrentPage);
                Assert.Equal(2, GetPageIndex(selectedWindowOnPageOne));
                Assert.Equal(3, GetPageIndex(draggedWindowOnPageTwo));
                Assert.Equal(1, GetPageIndex(draggedWindowOnPageTwo) - GetPageIndex(selectedWindowOnPageOne));

                draggedWindowOnPageTwo.HandleMousePagingWheel(-120);

                Assert.Equal(4, settings.CurrentPage);
                Assert.Equal(3, GetPageIndex(selectedWindowOnPageOne));
                Assert.Equal(4, GetPageIndex(draggedWindowOnPageTwo));
                Assert.Equal(1, GetPageIndex(draggedWindowOnPageTwo) - GetPageIndex(selectedWindowOnPageOne));
                Assert.Equal(2, GlobalMouseModeManager.SelectedWindowCount);
                Assert.True(draggedWindowOnPageTwo.IsVisible);
                Assert.False(selectedWindowOnPageOne.IsVisible);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SetMode(originalMouseMode);
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void RadialModeIconsLoadForWindowsAndCustomCursors()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            try
            {
                foreach (CloudlessMouseMode mode in Enum.GetValues<CloudlessMouseMode>())
                {
                    bool hasCursorImage = MouseModeRadialWindow.CreateCursorImage(mode) != null;
                    Assert.Equal(mode != CloudlessMouseMode.Spotlight && mode != CloudlessMouseMode.Magnifier, hasCursorImage);
                }
            }
            finally
            {
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void GlobalMouseModeSwitchesExistingAndNewWindowsAndResetClearsSelectionHistory()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            MainWindow? first = null;
            MainWindow? late = null;
            try
            {
                GlobalMouseModeManager.Reset();
                first = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                first.Show();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Exploration);

                Assert.True(first.MouseExplorationMode);
                Assert.False(first.MouseCommandMode);

                late = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                late.Show();
                Assert.True(late.MouseExplorationMode);

                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Selection);

                Assert.True(first.MouseCommandMode);
                Assert.True(late.MouseCommandMode);
                Assert.True(GlobalMouseModeManager.SwapToPreviousMode());
                Assert.Equal(CloudlessMouseMode.Exploration, GlobalMouseModeManager.CurrentMode);
                Assert.True(first.MouseExplorationMode);
                Assert.True(late.MouseExplorationMode);
                Assert.True(GlobalMouseModeManager.SwapToPreviousMode());
                Assert.Equal(CloudlessMouseMode.Selection, GlobalMouseModeManager.CurrentMode);

                GlobalMouseModeManager.SelectWindow(first);
                GlobalMouseModeManager.InvertSelection();
                Assert.False(GlobalMouseModeManager.IsSelected(first));
                Assert.True(GlobalMouseModeManager.IsSelected(late));
                GlobalMouseModeManager.InvertSelection();
                Assert.True(GlobalMouseModeManager.IsSelected(first));
                Assert.False(GlobalMouseModeManager.IsSelected(late));
                GlobalMouseModeManager.DeselectWindow(first);
                GlobalMouseModeManager.ToggleSelection(late);
                Assert.Equal(1, GlobalMouseModeManager.SelectedWindowCount);

                GlobalMouseModeManager.Reset();

                Assert.Equal(CloudlessMouseMode.Normal, GlobalMouseModeManager.CurrentMode);
                Assert.Equal(0, GlobalMouseModeManager.SelectedWindowCount);
                Assert.False(GlobalMouseModeManager.IsSelected(late));
                Assert.False(GlobalMouseModeManager.SwapToPreviousMode());
                Assert.False(first.MouseCommandMode);
                Assert.False(late.MouseCommandMode);
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.Reset();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void RadialModeSelectorTracksItsOwnerAndOnlyTheActiveOwnerCanCloseIt()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            MainWindow? first = null;
            MainWindow? second = null;
            try
            {
                first = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                second = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                first.Show();
                second.Show();
                Point firstAnchor = first.PointToScreen(new Point(300, 300));
                Point secondAnchor = second.PointToScreen(new Point(300, 300));

                MouseModeRadialManager.Show(first, firstAnchor, firstAnchor, CloudlessMouseMode.Normal);

                Assert.True(MouseModeRadialManager.IsActiveFor(first));
                Assert.False(MouseModeRadialManager.IsActiveFor(second));
                Assert.Equal(
                    CloudlessMouseMode.Spotlight,
                    MouseModeRadialManager.GetModeAtScreenPosition(first, new Point(firstAnchor.X + 80, firstAnchor.Y)));
                Assert.Null(MouseModeRadialManager.GetModeAtScreenPosition(second, new Point(firstAnchor.X + 80, firstAnchor.Y)));
                Assert.False(MouseModeRadialManager.Close(second));

                MouseModeRadialManager.Show(second, secondAnchor, secondAnchor, CloudlessMouseMode.Selection);

                Assert.False(MouseModeRadialManager.IsActiveFor(first));
                Assert.True(MouseModeRadialManager.IsActiveFor(second));
                Assert.False(MouseModeRadialManager.Close(first));
                Assert.True(MouseModeRadialManager.Close(second));
                Assert.False(MouseModeRadialManager.IsActiveFor(second));
            }
            finally
            {
                if (first != null)
                    MouseModeRadialManager.Close(first);
                if (second != null)
                    MouseModeRadialManager.Close(second);
                CloseTestWindows();
                ShutdownApplication(app);
            }
        });
    }

    [Theory]
    [InlineData(ModifierKeys.None, true)]
    [InlineData(ModifierKeys.Control, false)]
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, false)]
    [InlineData(ModifierKeys.Shift, true)]
    public void ExplorationControlModeUsesCtrlDragForWindowMovement(ModifierKeys modifiers, bool shouldPan)
    {
        Assert.Equal(
            shouldPan,
            MainWindow.ShouldPanImageOnLeftMouseDown(CloudlessMouseMode.Exploration, modifiers));
    }

    [Fact]
    public void DraggingAnUnselectedWindowInSelectionModeMovesItWithoutSelectingIt()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var originalMouseMode = GlobalMouseModeManager.CurrentMode;
            MainWindow? window = null;
            try
            {
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true)
                {
                    Left = 120,
                    Top = 120
                };
                window.Show();
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SetMode(CloudlessMouseMode.Selection);
                SetField(window, "selectionDragInitialWindowPosition", new Point(window.Left, window.Top));

                var moveMethod = typeof(MainWindow).GetMethod("MoveUnselectedWindow", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(moveMethod);
                moveMethod!.Invoke(window, new object[] { new Vector(80, 60) });

                Assert.Equal(200, window.Left);
                Assert.Equal(180, window.Top);
                Assert.False(GlobalMouseModeManager.IsSelected(window));

                SetField(window, "isSelectionDragPending", true);
                SetField(window, "selectionDragThresholdCrossed", true);
                var mouseUp = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.MouseUpEvent
                };
                var mouseUpMethod = typeof(MainWindow).GetMethod("Window_MouseUp", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(mouseUpMethod);
                mouseUpMethod!.Invoke(window, new object[] { window, mouseUp });
                Assert.False(GlobalMouseModeManager.IsSelected(window));
            }
            finally
            {
                CloseTestWindows();
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SetMode(originalMouseMode);
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void DraggingASelectedWindowMovesTheEntireSelectionWithoutChangingRelativePositions()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var originalMouseMode = GlobalMouseModeManager.CurrentMode;
            MainWindow? first = null;
            MainWindow? second = null;
            try
            {
                GlobalMouseModeManager.ClearSelection();
                first = CreateMarqueeWindow(100, 100);
                second = CreateMarqueeWindow(400, 150);
                GlobalMouseModeManager.SelectWindow(first);
                GlobalMouseModeManager.SelectWindow(second);
                var originalOffset = new Vector(second.Left - first.Left, second.Top - first.Top);

                var beginGroupDrag = typeof(MainWindow).GetMethod("BeginSelectionGroupDrag", BindingFlags.Instance | BindingFlags.NonPublic);
                var moveGroup = typeof(MainWindow).GetMethod("MoveSelectionGroup", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(beginGroupDrag);
                Assert.NotNull(moveGroup);
                beginGroupDrag!.Invoke(first, null);
                moveGroup!.Invoke(first, new object[] { new Vector(50, 40) });

                Assert.Equal(150, first.Left);
                Assert.Equal(140, first.Top);
                Assert.Equal(450, second.Left);
                Assert.Equal(190, second.Top);
                Assert.Equal(originalOffset, new Vector(second.Left - first.Left, second.Top - first.Top));
                Assert.True(GlobalMouseModeManager.IsSelected(first));
                Assert.True(GlobalMouseModeManager.IsSelected(second));
            }
            finally
            {
                WindowCollisionManager.EndGroupMove();
                CloseTestWindows();
                GlobalMouseModeManager.ClearSelection();
                GlobalMouseModeManager.SetMode(originalMouseMode);
                ShutdownApplication(app);
            }
        });
    }

    private static MainWindow GetTopmostWindow(params MainWindow[] windows)
    {
        var byHandle = windows.ToDictionary(window => new System.Windows.Interop.WindowInteropHelper(window).Handle);
        IntPtr handle = NativeMethods.GetTopWindow(IntPtr.Zero);
        while (handle != IntPtr.Zero)
        {
            if (byHandle.TryGetValue(handle, out MainWindow? window))
                return window;
            handle = NativeMethods.GetWindow(handle, NativeMethods.GW_HWNDNEXT);
        }

        throw new InvalidOperationException("The test windows were not found in the native z-order.");
    }

    [Fact]
    public void SendPageCommandMovesEveryMediaWindowWithoutChangingTheCurrentView()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var first = CreateMediaWindow(1, "first.jpg");
                var second = CreateMediaWindow(1, "second.jpg");
                var target = CreateMediaWindow(2, "target.jpg");

                first.ExecuteCommand("p 2 send page").GetAwaiter().GetResult();

                Assert.Equal(1, settings.CurrentPage);
                Assert.Equal(2, GetPageIndex(first));
                Assert.Equal(2, GetPageIndex(second));
                Assert.Equal(2, GetPageIndex(target));
                Assert.False(first.IsVisible);
                Assert.False(second.IsVisible);
                Assert.False(target.IsVisible);
                Assert.Contains(Application.Current.Windows.OfType<MainWindow>(), window =>
                    GetPageIndex(window) == 1 && string.IsNullOrEmpty(GetImagePath(window)));
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SendingAnEmptyWindowToPageWithAnotherEmptyWindowDoesNotCreateAnExtraWindow()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var existingEmptyWindow = CreateMediaWindow(1, string.Empty);
                var sentEmptyWindow = CreateMediaWindow(1, string.Empty);
                int windowCount = Application.Current.Windows.OfType<MainWindow>().Count();

                sentEmptyWindow.SendWindowToPage(1);

                Assert.Equal(windowCount, Application.Current.Windows.OfType<MainWindow>().Count());
                Assert.True(existingEmptyWindow.IsVisible);
                Assert.True(sentEmptyWindow.IsVisible);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void SwapAndClearPageCommandsExchangeAndRemoveOnlyTheirTargetPage()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 1;
                var originalPageOne = CreateMediaWindow(1, "page-one.jpg");
                var originalPageTwo = CreateMediaWindow(2, "page-two.jpg");

                originalPageOne.ExecuteCommand("p 1 swap 2").GetAwaiter().GetResult();

                Assert.Equal(2, GetPageIndex(originalPageOne));
                Assert.Equal(1, GetPageIndex(originalPageTwo));
                Assert.False(originalPageOne.IsVisible);
                Assert.True(originalPageTwo.IsVisible);
                Assert.Equal(1, settings.CurrentPage);

                originalPageTwo.ExecuteCommand("p 2 clear").GetAwaiter().GetResult();

                Assert.False(originalPageOne.IsVisible);
                Assert.DoesNotContain(originalPageOne, Application.Current.Windows.OfType<MainWindow>());
                Assert.Contains(originalPageTwo, Application.Current.Windows.OfType<MainWindow>());
                Assert.Equal(1, GetPageIndex(originalPageTwo));
                Assert.Equal("Cleared page 2 (1 window).", originalPageTwo.LastMessage);

                originalPageTwo.ExecuteCommand("p 1 clear").GetAwaiter().GetResult();

                var replacementWindow = Assert.Single(Application.Current.Windows.OfType<MainWindow>());
                Assert.Equal(1, GetPageIndex(replacementWindow));
                Assert.Equal("Cleared page 1 (1 window). Opened a new window.", replacementWindow.LastMessage);
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void RelativePageTargetsNavigateAcrossActiveAndInactivePagesWithWraparound()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var settings = Cloudless.Properties.Settings.Default;
            var originalCurrentPage = settings.CurrentPage;
            try
            {
                settings.CurrentPage = 2;
                var currentWindow = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                currentWindow.Show();
                CreateMediaWindow(1, "active-one.jpg");
                CreateMediaWindow(4, "active-four.jpg");

                currentWindow.ExecuteCommand("p na").GetAwaiter().GetResult();
                Assert.Equal(4, settings.CurrentPage);

                currentWindow.ExecuteCommand("p pa").GetAwaiter().GetResult();
                Assert.Equal(1, settings.CurrentPage);

                currentWindow.ExecuteCommand("p ni").GetAwaiter().GetResult();
                Assert.Equal(2, settings.CurrentPage);

                currentWindow.ExecuteCommand("p pi").GetAwaiter().GetResult();
                Assert.Equal(20, settings.CurrentPage);

                for (var page = 1; page <= 8; page++)
                {
                    currentWindow.SimulateKeyEvent((System.Windows.Input.Key)((int)System.Windows.Input.Key.D1 + page - 1), false, false, true).GetAwaiter().GetResult();
                    Assert.Equal(page, settings.CurrentPage);
                }

                currentWindow.SimulateKeyEvent(System.Windows.Input.Key.Left, false, false, true).GetAwaiter().GetResult();
                Assert.Equal(7, settings.CurrentPage);
                currentWindow.SimulateKeyEvent(System.Windows.Input.Key.Right, false, false, true).GetAwaiter().GetResult();
                Assert.Equal(8, settings.CurrentPage);

                currentWindow.SwapViewToPage(20);
                currentWindow.SimulateKeyEvent(System.Windows.Input.Key.Right, false, false, true).GetAwaiter().GetResult();
                Assert.Equal(1, settings.CurrentPage);
                currentWindow.SimulateKeyEvent(System.Windows.Input.Key.Left, false, false, true).GetAwaiter().GetResult();
                Assert.Equal(20, settings.CurrentPage);

                for (var page = 9; page <= 20; page++)
                {
                    var pageDigit = page > 10 ? page - 10 : page;
                    var key = pageDigit == 10
                        ? System.Windows.Input.Key.D0
                        : (System.Windows.Input.Key)((int)System.Windows.Input.Key.D1 + pageDigit - 1);
                    currentWindow.SimulateKeyEvent(key, shift: page > 10, control: false, alt: page <= 10).GetAwaiter().GetResult();
                    Assert.Equal(page, settings.CurrentPage);
                }
            }
            finally
            {
                CloseTestWindows();
                settings.CurrentPage = originalCurrentPage;
                settings.Save();
                ShutdownApplication(app);
            }
        });
    }

    [Fact]
    public void LayoutLockHotkeyTogglesGlobalResizeProtection()
    {
        RunOnStaThread(() =>
        {
            var app = CreateApplication();
            var originalLayoutLocked = MainWindow.LayoutLocked;
            MainWindow? window = null;
            MainWindow? secondWindow = null;
            try
            {
                MainWindow.LayoutLocked = false;
                window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                window.Show();
                secondWindow = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
                secondWindow.Show();
                window.Activate();

                window.SimulateKeyEvent(System.Windows.Input.Key.F, shift: false, control: true, alt: true).GetAwaiter().GetResult();

                Assert.True(MainWindow.LayoutLocked);
                Assert.Equal(ResizeMode.NoResize, window.ResizeMode);
                window.SimulateKeyEvent(System.Windows.Input.Key.F11, shift: false, control: false, alt: false).GetAwaiter().GetResult();
                Assert.Equal(WindowState.Normal, window.WindowState);
                Assert.False(window.Topmost);
                window.ExecuteCommand("aot on").GetAwaiter().GetResult();
                Assert.False(window.Topmost);

                int firstWindowZOrder = GetWindowZOrder(window);
                int secondWindowZOrder = GetWindowZOrder(secondWindow);
                secondWindow.Activate();
                Assert.Equal(firstWindowZOrder < secondWindowZOrder, GetWindowZOrder(window) < GetWindowZOrder(secondWindow));
                window.Activate();
                Assert.Equal(firstWindowZOrder < secondWindowZOrder, GetWindowZOrder(window) < GetWindowZOrder(secondWindow));

                var restrictionMessageMethod = typeof(MainWindow).GetMethod("NotifyLayoutLockRestriction", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(restrictionMessageMethod);
                restrictionMessageMethod!.Invoke(window, null);
                Assert.Contains("Ctrl+Alt+F", window.LastMessage);

                window.SimulateKeyEvent(System.Windows.Input.Key.F, shift: false, control: true, alt: true).GetAwaiter().GetResult();

                Assert.False(MainWindow.LayoutLocked);
                Assert.Equal(ResizeMode.CanResize, window.ResizeMode);
                window.SimulateKeyEvent(System.Windows.Input.Key.F11, shift: false, control: false, alt: false).GetAwaiter().GetResult();
                Assert.Equal(WindowState.Maximized, window.WindowState);
                window.SimulateKeyEvent(System.Windows.Input.Key.F11, shift: false, control: false, alt: false).GetAwaiter().GetResult();
                Assert.Equal(WindowState.Normal, window.WindowState);
            }
            finally
            {
                CloseTestWindows();
                MainWindow.LayoutLocked = originalLayoutLocked;
                ShutdownApplication(app);
            }
        });
    }

    private static MainWindow CreateMediaWindow(int pageIndex, string path)
    {
        var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true);
        SetField(window, "windowPageIndex", pageIndex);
        SetField(window, "currentlyDisplayedImagePath", path);
        window.Show();
        if (pageIndex != Cloudless.Properties.Settings.Default.CurrentPage)
            window.Hide();
        return window;
    }

    private static int GetWindowZOrder(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod("GetZOrderForCurrentProcessWindows", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("The window Z-order method was not found.");
        var zOrder = (Dictionary<IntPtr, int>)method.Invoke(null, null)!;
        return zOrder[window.WindowHandle];
    }

    private static MainWindow CreateMarqueeWindow(double left, double top)
    {
        var window = new MainWindow(string.Empty, 800, 600, workspaceLoad: true)
        {
            Left = left,
            Top = top,
            Width = 200,
            Height = 150
        };
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static int GetPageIndex(MainWindow window) => GetField<int>(window, "windowPageIndex");

    private static string GetImagePath(MainWindow window) => GetField<string>(window, "currentlyDisplayedImagePath");

    private static T GetField<T>(object instance, string name)
    {
        var field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        return (T)field.GetValue(instance)!;
    }

    private static void SetField<T>(object instance, string name, T value)
    {
        var field = instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException($"Field '{name}' was not found.");
        field.SetValue(instance, value);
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

    private static void CloseTestWindows()
    {
        if (Application.Current == null)
            return;
        SlideshowManager.Stop();
        SlideshowManager.ClearTriggers();
        foreach (var window in Application.Current.Windows.OfType<Window>().ToArray())
            window.Close();
    }

    private static void ShutdownApplication(App app)
    {
        app.Shutdown();
        App.SuppressStartupForUiTests = false;
        ResetWpfApplicationSingletonForTestIsolation();
    }

    private static void ResetWpfApplicationSingletonForTestIsolation()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        typeof(Application).GetField("_appInstance", flags)!.SetValue(null, null);
        typeof(Application).GetField("_appCreatedInThisAppDomain", flags)!.SetValue(null, false);
        typeof(Application).GetField("_isShuttingDown", flags)!.SetValue(null, false);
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
            throw new Xunit.Sdk.XunitException($"Page command UI test failed: {failure}");
    }
}
