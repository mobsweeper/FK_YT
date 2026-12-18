using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FkYouTube;

public partial class MainWindow
{
    private const double CompactNavigationBreakpoint = 1250;
    private const double PreferredFeedCardWidth = 270;

    private static readonly DependencyPropertyKey FeedColumnCountPropertyKey =
        DependencyProperty.RegisterReadOnly(nameof(FeedColumnCount), typeof(int), typeof(MainWindow), new PropertyMetadata(4));
    public static readonly DependencyProperty FeedColumnCountProperty = FeedColumnCountPropertyKey.DependencyProperty;
    public int FeedColumnCount => (int)GetValue(FeedColumnCountProperty);

    private static readonly DependencyPropertyKey IsCompactNavigationPropertyKey =
        DependencyProperty.RegisterReadOnly(nameof(IsCompactNavigation), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));
    public static readonly DependencyProperty IsCompactNavigationProperty = IsCompactNavigationPropertyKey.DependencyProperty;
    public bool IsCompactNavigation => (bool)GetValue(IsCompactNavigationProperty);

    private readonly DispatcherTimer _feedReflowTimer = new(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(140) };
    private bool _appearanceReady, _reflowingFeed;

    private double ResponsiveSidebarWidth => IsCompactNavigation ? 76 : 188;
    private double ResponsiveCommentWidth => IsCompactNavigation ? 270 : 310;

    private static readonly Geometry PlayButtonGeometry = FreezeGeometry("M4,2 L16,9 4,16 Z");
    private static readonly Geometry PauseButtonGeometry = FreezeGeometry("M4,2 H8 V16 H4 Z M11,2 H15 V16 H11 Z");

    private static Geometry FreezeGeometry(string markup)
    {
        var geometry = Geometry.Parse(markup);
        geometry.Freeze();
        return geometry;
    }

    private void InitializeAppearance()
    {
        _appearanceReady = true;
        if (_settings.ListFeed) SetValue(FeedColumnCountPropertyKey, 1);
        RefreshFeedLayoutButtons();
        UpdateSelectedSection("browse");
        NavigationViewport.SizeChanged += (_, _) => FitNavigation();
        FitNavigation();
        SourceInitialized += (_, _) => UseDarkCaption(this);
        Deactivated += (_, _) => ShortcutsPopup.IsOpen = false;
        LocationChanged += (_, _) => ShortcutsPopup.IsOpen = false;
        SizeChanged += (_, _) => ShortcutsPopup.IsOpen = false;
        SelectSettingsSection(SettingsAccountTab);
        UpdatePauseControls();
        UpdateResponsiveNavigation(ActualWidth > 0 ? ActualWidth : Width, applyInitialLayout: true);
        SizeChanged += (_, args) =>
        {
            if (args.WidthChanged) UpdateResponsiveNavigation(args.NewSize.Width);
        };
        VideoList.SizeChanged += (_, _) => ScheduleFeedReflow();
        VideoList.IsVisibleChanged += (_, _) => ScheduleFeedReflow();
        _feedReflowTimer.Tick += ReflowFeedForWidth;
        Closed += (_, _) => _feedReflowTimer.Stop();
    }

    private void UpdateResponsiveNavigation(double width, bool applyInitialLayout = false)
    {
        if (!double.IsFinite(width) || width <= 0) return;
        var compact = width < CompactNavigationBreakpoint;
        if (compact == IsCompactNavigation && !applyInitialLayout) return;
        SetValue(IsCompactNavigationPropertyKey, compact);
        ApplyPlayerViewLayout();
    }

    private void ScheduleFeedReflow()
    {
        _feedReflowTimer.Stop();
        if (!_closing && VideoList.IsVisible && VideoList.ActualWidth > 0) _feedReflowTimer.Start();
    }

    private void ReflowFeedForWidth(object? sender, EventArgs e)
    {
        _feedReflowTimer.Stop();
        if (_closing || !VideoList.IsVisible || VideoList.ActualWidth <= 0) return;
        var columns = _settings.ListFeed ? 1 : Math.Clamp((int)(VideoList.ActualWidth / PreferredFeedCardWidth), 2, 5);
        if (columns == FeedColumnCount) return;

        var scroll = FindFeedVisual<ScrollViewer>(VideoList);
        var anchor = scroll is null ? null : CaptureFeedScrollAnchor(scroll);
        _reflowingFeed = true;
        try
        {
            SetValue(FeedColumnCountPropertyKey, columns);
            RebuildFeedRows();
            if (scroll is not null && anchor is { } position)
                RestoreFeedScrollAnchor(scroll, position.ItemIndex / columns, position.RowFraction);
        }
        finally
        {
            // ScrollIntoView and offset restoration also queue ScrollChanged during layout.
            _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => _reflowingFeed = false));
        }
    }

    private (int ItemIndex, double RowFraction)? CaptureFeedScrollAnchor(ScrollViewer scroll)
    {
        if (scroll.VerticalOffset <= 0 || _rows.Count == 0) return null;
        var viewport = FindFeedVisual<ScrollContentPresenter>(scroll);
        var panel = viewport is null ? null : FindFeedVisual<VirtualizingStackPanel>(viewport);
        if (viewport is not null && panel is not null)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(panel); i++)
            {
                if (VisualTreeHelper.GetChild(panel, i) is not ListBoxItem row || row.ActualHeight <= 0) continue;
                var top = row.TranslatePoint(new Point(), viewport).Y;
                if (top + row.ActualHeight <= 0 || top >= viewport.ActualHeight) continue;
                var index = VideoList.ItemContainerGenerator.IndexFromContainer(row);
                if (index >= 0) return (index * FeedColumnCount, Math.Clamp(-top / row.ActualHeight, 0, 1));
            }
        }

        // A freshly resized, virtualized list may not yet have a realized row at the offset.
        if (scroll.ExtentHeight <= 0) return null;
        var rowPosition = scroll.VerticalOffset / scroll.ExtentHeight * _rows.Count;
        var rowIndex = Math.Clamp((int)rowPosition, 0, _rows.Count - 1);
        return (rowIndex * FeedColumnCount, Math.Clamp(rowPosition - rowIndex, 0, 1));
    }

    private void RestoreFeedScrollAnchor(ScrollViewer scroll, int rowIndex, double rowFraction)
    {
        if (rowIndex < 0 || rowIndex >= _rows.Count) return;
        VideoList.UpdateLayout();
        VideoList.ScrollIntoView(_rows[rowIndex]);
        VideoList.UpdateLayout();
        if (VideoList.ItemContainerGenerator.ContainerFromIndex(rowIndex) is not ListBoxItem row ||
            FindFeedVisual<ScrollContentPresenter>(scroll) is not { } viewport) return;
        var top = row.TranslatePoint(new Point(), viewport).Y;
        scroll.ScrollToVerticalOffset(Math.Max(0, scroll.VerticalOffset + top + row.ActualHeight * rowFraction));
    }

    private static T? FindFeedVisual<T>(DependencyObject root) where T : Visual
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) return match;
            if (FindFeedVisual<T>(child) is { } descendant) return descendant;
        }
        return null;
    }

    private void AppendFeedRowItem(VideoItem item)
    {
        if (_rows.Count == 0 || _rows[^1].Items.Count >= FeedColumnCount) _rows.Add(new());
        _rows[^1].Items.Add(item);
    }

    private void RebuildFeedRows()
    {
        _rows.Clear();
        foreach (var item in _items) AppendFeedRowItem(item);
    }

    private void SettingsSection_Click(object sender, RoutedEventArgs e)
    {
        if (!_appearanceReady || !IsInitialized || sender is not RadioButton { IsChecked: true, Tag: string section }) return;
        ApplySettingsSection(section);
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

    private static void UseDarkCaption(Window window)
    {
        if (SystemParameters.HighContrast || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var enabled = 1;
        // Best effort. DWM leaves the native title bar intact if unsupported.
        _ = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
    }

    private void UpdateSelectedSection(string panel)
    {
        var section = panel == "settings" ? "settings" : _source == "history" ? "localhistory" : _source;
        foreach (var button in NavigationItems.Children.OfType<Button>())
            SetSelectedAction(button, button.Tag as string == section);
    }

    private static void SetSelectedAction(Button button, bool selected)
    {
        button.SetResourceReference(Control.ForegroundProperty, selected ? "Accent" : "TextBrush");
        button.Background = Brushes.Transparent;
        if (selected) button.SetResourceReference(Control.BackgroundProperty, "SelectedBrush");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void RefreshFeedLayoutButtons()
    {
        SetSelectedAction(FeedGridButton, !_settings.ListFeed);
        SetSelectedAction(FeedListButton, _settings.ListFeed);
    }

    private void FeedLayout_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready || AccountWorkBlocked || sender is not Button { Tag: string mode } || mode is not ("list" or "grid")) return;
        bool list = mode == "list";
        if (list == _settings.ListFeed) return;
        _settings.ListFeed = list;
        if (!TrySaveSettings()) { _settings.ListFeed = !list; return; }
        RefreshFeedLayoutButtons();
        ReflowFeedForWidth(null, EventArgs.Empty);
    }

    private void FocusSearch_Click(object sender, RoutedEventArgs e) => FocusSearch();

    private void FocusSearch()
    {
        if (!Header.IsVisible || !SearchBox.IsEnabled) return;
        CloseFeedFind(false);
        ShortcutsPopup.IsOpen = false;
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        FocusSearch();
    }

    private void Shortcuts_Click(object sender, RoutedEventArgs e) => ToggleShortcuts();
    private void ToggleShortcuts()
    {
        if (!Header.IsVisible) return;
        ShortcutsPopup.IsOpen = !ShortcutsPopup.IsOpen;
    }

    private static readonly DependencyPropertyKey FoundFeedItemPropertyKey =
        DependencyProperty.RegisterReadOnly(nameof(FoundFeedItem), typeof(VideoItem), typeof(MainWindow), new PropertyMetadata(null));
    public static readonly DependencyProperty FoundFeedItemProperty = FoundFeedItemPropertyKey.DependencyProperty;
    public VideoItem? FoundFeedItem => (VideoItem?)GetValue(FoundFeedItemProperty);
    private readonly List<int> _matchIndexes = [];
    private int _matchPosition = -1;
    private string _findText = "";

    private bool CanFindInCurrentFeed => _ready && !AccountWorkBlocked && BrowsePanel.IsVisible &&
        WelcomePanel.Visibility != Visibility.Visible && FindInFeedButton.IsEnabled;

    private static void ForgetQuery(TextBox box)
    {
        // Clearing Text alone is undoable. This is a privacy boundary, not an edit.
        var undo = box.IsUndoEnabled;
        try
        {
            box.IsUndoEnabled = false;
            box.Clear();
        }
        finally { box.IsUndoEnabled = undo; }
    }

    private void FindInFeed_Click(object sender, RoutedEventArgs e) => OpenFeedFind();
    private void OpenFeedFind()
    {
        if (!CanFindInCurrentFeed) return;
        ShortcutsPopup.IsOpen = false;
        FeedFindBar.Visibility = Visibility.Visible;
        RefreshFeedMatches();
        FeedFindBox.Focus();
        FeedFindBox.SelectAll();
    }

    private void CloseFeedFind_Click(object sender, RoutedEventArgs e) => CloseFeedFind(true);
    private void CloseFeedFind(bool returnFocus)
    {
        if (FeedFindBar is null || FeedFindBar.Visibility != Visibility.Visible) return;
        FeedFindBar.Visibility = Visibility.Collapsed;
        _matchIndexes.Clear();
        _matchPosition = -1;
        _findText = "";
        SetValue(FoundFeedItemPropertyKey, null);
        ForgetQuery(FeedFindBox);
        if (returnFocus) FindInFeedButton.Focus();
    }

    private bool MatchesFeedQuery(VideoItem item) => _findText.Length != 0 &&
        ((item.Title ?? "").Contains(_findText, StringComparison.OrdinalIgnoreCase) ||
         (item.Channel ?? "").Contains(_findText, StringComparison.OrdinalIgnoreCase));

    private void FeedFind_TextChanged(object sender, TextChangedEventArgs args) => RefreshFeedMatches(true);
    private void RefreshFeedMatches(bool reset = false, VideoItem? replacement = null)
    {
        if (FeedFindBar?.Visibility != Visibility.Visible) return;
        var current = reset ? null : replacement ?? FoundFeedItem;
        var previousIndex = reset ? 0 : Math.Max(0, _matchPosition);
        _matchIndexes.Clear();
        _findText = FeedFindBox.Text.Trim();
        _matchPosition = -1;
        if (_findText.Length != 0)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                if (!MatchesFeedQuery(_items[i])) continue;
                if (ReferenceEquals(_items[i], current)) _matchPosition = _matchIndexes.Count;
                _matchIndexes.Add(i);
            }
        }
        // A background metadata update must not scroll away from the user's viewport.
        SelectFeedMatch(_matchPosition >= 0 ? _matchPosition : Math.Min(previousIndex, _matchIndexes.Count - 1),
            reveal: reset);
    }

    private void IncludeNewFeedMatch(VideoItem item)
    {
        // A page that was already in flight can finish while the field is open.
        if (FeedFindBar?.Visibility != Visibility.Visible || !MatchesFeedQuery(item)) return;
        _matchIndexes.Add(_items.Count - 1);
        if (_matchPosition < 0) SelectFeedMatch(0);
        else RefreshFeedMatchCount();
    }

    private void RefreshFeedMatchCount()
    {
        if (FeedFindBar?.Visibility != Visibility.Visible) return;
        FeedFindPrevious.IsEnabled = FeedFindNext.IsEnabled = _matchIndexes.Count > 1;
        FeedFindCount.Text = _findText.Length == 0
            ? UiText.T("불러온 목록만", "Loaded items only", "読み込み済みのみ")
            : _matchIndexes.Count == 0
                ? UiText.T("일치하는 항목 없음", "No matches", "一致なし")
                : UiText.F("{0:N0} / {1:N0}", "{0:N0} / {1:N0}", "{0:N0} / {1:N0}", _matchPosition + 1, _matchIndexes.Count);
    }

    private void SelectFeedMatch(int position, bool reveal = true)
    {
        if (_matchIndexes.Count == 0)
        {
            _matchPosition = -1;
            SetValue(FoundFeedItemPropertyKey, null);
        }
        else
        {
            _matchPosition = (position + _matchIndexes.Count) % _matchIndexes.Count;
            var index = _matchIndexes[_matchPosition];
            SetValue(FoundFeedItemPropertyKey, _items[index]);
            var row = index / FeedColumnCount;
            if (reveal && row < _rows.Count) VideoList.ScrollIntoView(_rows[row]);
        }
        RefreshFeedMatchCount();
    }

    private void FeedFind_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift)
        {
            e.Handled = true;
            SelectFeedMatch(_matchPosition + (Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1));
        }
    }

    private void MoveFeedFind_Click(object sender, RoutedEventArgs e) =>
        SelectFeedMatch(_matchPosition + (ReferenceEquals(sender, FeedFindPrevious) ? -1 : 1));

    private void FitNavigation()
    {
        var height = NavigationViewport.ActualHeight;
        if (height <= 0) return;
        var tight = height < 342;
        foreach (var child in NavigationItems.Children)
        {
            if (child is Border rule) rule.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
            else if (child is Button button) button.MinHeight = tight ? Math.Clamp(Math.Floor(height / 7) - 2, 30, 40) : 40;
        }
    }

    private void CardActions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        for (DependencyObject? parent = button; parent is Visual; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not Border { ContextMenu: { } menu, Tag: VideoItem item } card) continue;
            if (!ReferenceEquals(item, button.DataContext)) return;
            // Use the real card as placement target so both invocation paths
            // share queue identity, visibility and recommendation permissions.
            menu.PlacementTarget = card;
            menu.PlacementRectangle = button.TransformToVisual(card).TransformBounds(new Rect(button.RenderSize));
            menu.Placement = PlacementMode.Bottom;
            menu.Closed += ResetMenuAnchor;
            menu.IsOpen = true;
            return;
        }
        static void ResetMenuAnchor(object? sender, RoutedEventArgs args)
        {
            if (sender is not ContextMenu menu) return;
            menu.Closed -= ResetMenuAnchor;
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementRectangleProperty);
            menu.ClearValue(ContextMenu.PlacementProperty);
        }
    }

    private void SelectSettingsSection(RadioButton tab)
    {
        if (!_appearanceReady || tab.Tag is not string section) return;
        if (tab.IsChecked != true) tab.IsChecked = true;
        else ApplySettingsSection(section);
    }

    private void ApplySettingsSection(string section)
    {
        SettingsPlaybackSection.Visibility = section == "playback" ? Visibility.Visible : Visibility.Collapsed;
        SettingsAccountSection.Visibility = section == "account" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPrivacySection.Visibility = section == "privacy" ? Visibility.Visible : Visibility.Collapsed;
        SettingsToolsSection.Visibility = section == "tools" ? Visibility.Visible : Visibility.Collapsed;
        if (SettingsScroll.IsLoaded) SettingsScroll.ScrollToTop();
    }

    private async void OpenAccountSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!_appearanceReady || AccountWorkBlocked) return;
        var view = ++_viewGeneration;
        if (!await PrepareMainNavigationAsync() || AccountWorkBlocked || view != _viewGeneration) return;
        ShowPanel("settings");
        SelectSettingsSection(SettingsAccountTab);
        SettingsAccountTab.Focus();
        UpdateToolState();
    }
}
