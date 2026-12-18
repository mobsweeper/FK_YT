using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FkYouTube;

public partial class MainWindow
{
    private enum CustomQueueState { Pending, Loading, Held }
    private sealed class CustomQueueEntry(VideoItem item)
    {
        public VideoItem Item { get; set; } = item;
        public CustomQueueState State { get; set; }
    }
    private sealed record QueueRemoval(CustomQueueEntry? Entry, int Index, string VideoId,
        int MetadataGeneration, string Account, CancellationToken AccountToken);

    // Occurrences are separate from the browsing feed and from server recommendation actions.
    private readonly List<CustomQueueEntry> _customQueue = [];
    private readonly HashSet<string> _queueRemovedVideos = [];
    private CustomQueueEntry? _activeCustomQueueEntry;
    private QueueRemoval? _queueRemoval;
    private bool _customQueueActive;
    private bool UsesPlaybackFeed => !_customQueueActive && HasPlaybackList;
    private bool UsesAttachedPlaybackFeed => !_customQueueActive && PlaybackFeedAttached;
    private static bool IsVideoQueueItem(VideoItem item) => item.Kind == "video" &&
        Services.YouTubeService.TryVideoUrl(item.Url, out _, out _);
    private bool IsCustomQueuePlayable(CustomQueueEntry entry) => entry.State == CustomQueueState.Pending &&
        (!_settings.HideMembersOnly || !entry.Item.MembersOnly);
    private CustomQueueEntry? NextCustomQueueEntry() => _customQueue.FirstOrDefault(IsCustomQueuePlayable);

    private IEnumerable<VideoItem> RunnableQueueItems()
    {
        if (_customQueueActive && NextCustomQueueEntry() is not null)
        {
            foreach (var entry in _customQueue.Where(IsCustomQueuePlayable)) yield return entry.Item;
            yield break;
        }
        if (UsesPlaybackFeed)
        {
            var found = false;
            foreach (var item in PlaybackItems.Skip(_playingIndex + 1).Where(IsPlayableQueueItem))
            { found = true; yield return item; }
            if (found || UsesAttachedPlaybackFeed && _hasFeed && !_feedExhausted) yield break;
        }
        foreach (var item in _relatedItems.Where(item => IsPlayableQueueItem(item) &&
                     item.Id != _current?.Id && !_autoplaySeen.Contains(item.Id))) yield return item;
    }

    private VideoItem? NextQueueCandidate() => RunnableQueueItems().FirstOrDefault();

    private void VideoQueueMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var item = menu.DataContext as VideoItem;
        var index = _customQueue.FindIndex(v => ReferenceEquals(v.Item, item));
        var entry = index >= 0 ? _customQueue[index] : null;
        foreach (var child in menu.Items.OfType<MenuItem>())
        {
            if (child.Tag is not string action || !action.StartsWith("queue_", StringComparison.Ordinal)) continue;
            child.IsEnabled = !AccountWorkBlocked && item is not null && IsVideoQueueItem(item) &&
                entry?.State != CustomQueueState.Loading;
            if (action == "queue_remove")
                child.IsEnabled &= entry is not null || item is not null && _upNext.Any(candidate => ReferenceEquals(candidate, item));
            if (action is "queue_up" or "queue_down")
            {
                child.Visibility = entry is not null && IsCustomQueuePlayable(entry) ? Visibility.Visible : Visibility.Collapsed;
                child.IsEnabled &= QueueMoveTarget(index, action == "queue_up" ? -1 : 1) >= 0;
            }
        }
    }

    private int QueueMoveTarget(int index, int step)
    {
        if (index < 0 || !IsCustomQueuePlayable(_customQueue[index])) return -1;
        for (var i = index + step; i >= 0 && i < _customQueue.Count; i += step)
            if (IsCustomQueuePlayable(_customQueue[i])) return i;
        return -1;
    }

    private void QueueMoveUp_Click(object sender, RoutedEventArgs e) => MoveFromQueueMenu(sender, e, -1);
    private void QueueMoveDown_Click(object sender, RoutedEventArgs e) => MoveFromQueueMenu(sender, e, 1);
    private void MoveFromQueueMenu(object sender, RoutedEventArgs e, int step)
    {
        e.Handled = true;
        if (sender is MenuItem { DataContext: VideoItem item }) MoveQueueItem(item, step, focus: false);
    }

    private void NextList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyboardDevice.Modifiers != ModifierKeys.Alt) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is not (Key.Up or Key.Down)) return;
        // The video and channel buttons receive focus without selecting the row.
        var index = ReferenceEquals(e.OriginalSource, NextList) ? NextList.SelectedIndex : -1;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(NextList, source) is ListBoxItem row)
            index = NextList.ItemContainerGenerator.IndexFromContainer(row);
        if (index < 0 || index >= _upNext.Count) return;
        e.Handled = true;
        MoveQueueItem(_upNext[index], key == Key.Up ? -1 : 1, focus: true);
    }

    private void MoveQueueItem(VideoItem item, int step, bool focus)
    {
        if (AccountWorkBlocked || _current is null) return;
        var index = _customQueue.FindIndex(entry => ReferenceEquals(entry.Item, item));
        var target = QueueMoveTarget(index, step);
        if (target < 0) return;
        (_customQueue[index], _customQueue[target]) = (_customQueue[target], _customQueue[index]);
        UpdateUpNext();
        SetStatus(() => step < 0
            ? UiText.T("대기열에서 한 칸 위로 옮겼습니다.", "Moved up one place in the queue.", "キューで一つ上に移動しました。")
            : UiText.T("대기열에서 한 칸 아래로 옮겼습니다.", "Moved down one place in the queue.", "キューで一つ下に移動しました。"));

        // VideoItem has value equality. Select and realize the exact occurrence by index.
        var position = _customQueue.Take(target).Count(IsCustomQueuePlayable);
        if (position >= _upNext.Count || !ReferenceEquals(_upNext[position], item)) return;
        NextList.SelectedIndex = position;
        if (!NextList.IsVisible || IsInTray) return;
        FindFeedVisual<VirtualizingStackPanel>(NextList)?.BringIndexIntoViewPublic(position);
        NextList.UpdateLayout();
        if (NextList.ItemContainerGenerator.ContainerFromIndex(position) is not ListBoxItem row) return;
        row.BringIntoView();
        if (focus && IsActive) row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private async void QueuePlayNext_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is MenuItem { DataContext: VideoItem item }) await AddCustomQueueAsync(item, playNext: true);
    }

    private async void QueueAppend_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is MenuItem { DataContext: VideoItem item }) await AddCustomQueueAsync(item, playNext: false);
    }

    private async Task AddCustomQueueAsync(VideoItem item, bool playNext)
    {
        if (AccountWorkBlocked || !IsVideoQueueItem(item)) return;
        var entry = _customQueue.FirstOrDefault(v => ReferenceEquals(v.Item, item));
        if (entry?.State == CustomQueueState.Loading) return;
        _queueRemovedVideos.Remove(item.Id);
        _customQueueActive = true;
        if (entry is null)
            entry = new(item with { LocalDetail = null, LocalDetailFactory = null });
        else
        {
            DetachQueueEntry(entry);
            entry.Item = entry.Item with { LocalDetail = null, LocalDetailFactory = null };
            entry.State = CustomQueueState.Pending;
        }
        if (playNext)
        {
            _customQueue.Insert(0, entry);
            if (_queueRemoval is { Entry: not null } removed) _queueRemoval = removed with { Index = removed.Index + 1 };
        }
        else _customQueue.Add(entry);
        UpdateUpNext();
        SetStatus(() => playNext
            ? UiText.T("바로 다음에 재생합니다. 지정한 목록이 끝나면 마지막 영상의 추천으로 이어집니다.",
                "Queued to play next. After your queue, recommendations follow the last video.",
                "次に再生します。指定した一覧の後は、最後の動画のおすすめに続きます。")
            : UiText.T("대기열 끝에 추가했습니다. 지정한 목록이 끝나면 마지막 영상의 추천으로 이어집니다.",
                "Added to the queue. After your queue, recommendations follow the last video.",
                "キューの最後に追加しました。一覧の後は、最後の動画のおすすめに続きます。"));
        if (_current is null && NextCustomQueueEntry() is { } first)
            await PlayVideoAsync(first.Item, explicitStart: 0);
        else if (_snapshot is { Ended: true } && _videoCts is null && (playNext || _settings.AutoPlayNext))
            await AutoPlayNextAsync(_videoGeneration, _autoplayEpoch, manual: true);
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (AccountWorkBlocked || _current is null || sender is not MenuItem { DataContext: VideoItem item }) return;
        var index = _customQueue.FindIndex(v => ReferenceEquals(v.Item, item));
        var entry = index >= 0 ? _customQueue[index] : null;
        if (entry?.State == CustomQueueState.Loading) return;
        if (entry is not null) _customQueue.RemoveAt(index);
        else if (!_upNext.Any(candidate => ReferenceEquals(candidate, item)) || !_queueRemovedVideos.Add(item.Id)) return;
        _queueRemoval = new(entry, index, item.Id, _videoMetadataGeneration, RatingAccountStamp, _accountCts.Token);
        UpdateUpNext();
        SetStatus(() => UiText.T("이 재생 대기열에서 제거했습니다. YouTube 추천 설정은 바꾸지 않았습니다.",
            "Removed from this queue. Your YouTube recommendation settings were not changed.",
            "この再生キューから削除しました。YouTube のおすすめ設定は変更していません。"));
    }

    // Keep the removed slot stable through Play next, append and acceptance of a loading entry.
    // Reordering swaps two live occurrences without moving that slot.
    private void DetachQueueEntry(CustomQueueEntry entry)
    {
        var index = _customQueue.IndexOf(entry);
        _customQueue.RemoveAt(index);
        if (_queueRemoval is { Entry: not null } removed && index < removed.Index)
            _queueRemoval = removed with { Index = removed.Index - 1 };
    }

    private bool CanUndoQueueRemoval(QueueRemoval removed)
    {
        if (_current is null || _closing ||
            removed.MetadataGeneration != _videoMetadataGeneration || removed.AccountToken.IsCancellationRequested ||
            removed.AccountToken != _accountCts.Token || removed.Account != RatingAccountStamp) return false;
        if (removed.Entry is not null) return true;
        // A refreshed feed can replace the original recommendation. Only unhide an
        // eligible item in the current source, never inject a saved copy into it.
        if (!_queueRemovedVideos.Contains(removed.VideoId) || NextCustomQueueEntry() is not null) return false;
        bool Matches(VideoItem item) => item.Id == removed.VideoId && IsRelatedVideo(item);
        if (UsesPlaybackFeed && PlaybackItems.Skip(_playingIndex + 1).Any(Matches)) return true;
        return removed.VideoId != _current.Id && !_autoplaySeen.Contains(removed.VideoId) && _relatedItems.Any(Matches);
    }

    private void RefreshQueueRemoveUndo()
    {
        if (_queueRemoval is { } removed && !CanUndoQueueRemoval(removed)) _queueRemoval = null;
        UndoQueueRemoveButton.Visibility = _queueRemoval is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UndoQueueRemove_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (AccountWorkBlocked) return;
        RefreshQueueRemoveUndo();
        if (_queueRemoval is not { } removed) return;
        _queueRemoval = null;
        if (removed.Entry is { } entry) _customQueue.Insert(removed.Index, entry);
        else _queueRemovedVideos.Remove(removed.VideoId);
        UpdateUpNext();
        SetStatus(() => UiText.T("대기열에서 마지막으로 제거한 항목을 복원했습니다.",
            "Restored the last item removed from the queue.", "キューから最後に削除した項目を元に戻しました。"));
    }

    private void ClearCustomQueue_Click(object sender, RoutedEventArgs e)
    {
        if (AccountWorkBlocked) return;
        _queueRemoval = null;
        _customQueue.RemoveAll(entry => entry.State != CustomQueueState.Loading);
        // Keep the custom sequence's recommendation tail, rather than reviving an old feed.
        UpdateUpNext();
    }

    private CustomQueueEntry? BeginCustomQueuePlayback(VideoItem item, bool preserveWatch)
    {
        var entry = preserveWatch ? _activeCustomQueueEntry :
            _customQueue.FirstOrDefault(v => ReferenceEquals(v.Item, item));
        if (!preserveWatch && _activeCustomQueueEntry is { State: CustomQueueState.Loading } previous &&
            !ReferenceEquals(previous, entry)) HoldCustomQueueEntry(previous);
        if (entry is not null && !_customQueue.Contains(entry)) entry = null;
        _activeCustomQueueEntry = entry;
        if (entry is not null) entry.State = CustomQueueState.Loading;
        return entry;
    }

    private void FinishCustomQueuePlayback(CustomQueueEntry? entry, int generation, bool accepted)
    {
        if (entry is null || generation != _videoGeneration || !_customQueue.Contains(entry)) return;
        if (accepted)
        {
            DetachQueueEntry(entry);
            if (ReferenceEquals(_activeCustomQueueEntry, entry)) _activeCustomQueueEntry = null;
        }
        else HoldCustomQueueEntry(entry);
        if (!_closing) UpdateUpNext();
    }

    private static void HoldCustomQueueEntry(CustomQueueEntry entry)
    {
        entry.State = CustomQueueState.Held;
        entry.Item = entry.Item with
        {
            LocalDetailFactory = () => UiText.T("재생 보류 · 우클릭으로 다시 대기열에 넣기",
                "Held · Right-click to queue again", "再生保留・右クリックでキューに戻す")
        };
    }

    private void ResetCustomQueue()
    {
        _queueRemoval = null;
        UndoQueueRemoveButton.Visibility = Visibility.Collapsed;
        _customQueue.Clear(); _queueRemovedVideos.Clear();
        _activeCustomQueueEntry = null; _customQueueActive = false;
    }
}
