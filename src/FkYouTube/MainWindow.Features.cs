using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using FkYouTube.Services;

namespace FkYouTube;

public partial class MainWindow
{
    private Func<string>? _qualityUiText;
    private int _qualityPopupRevision;
    private int _activePlaybackMaxHeight;
    private bool _liveQualityDeferred;
    private int _failedLiveFromStartGeneration=-1;
    private void SetQualityUiText(Func<string> text)
    { _qualityUiText=text;QualityState.Text=text(); }
    private static string QualityCapText(int height)=>height==0
        ?UiText.T("최고 화질 (자동)","Highest quality (Auto)","最高画質（自動）")
        :UiText.F("최대 {0}p","Up to {0}p","最大 {0}p",height);
    private void RefreshQualitySelectionText()
    {
        if(_liveFromStartPlayback && _failedLiveFromStartGeneration==_videoGeneration)
            SetQualityUiText(()=>UiText.F("저장됨: {0} · 영상을 다시 열면 적용", "Saved: {0} · Reopen the video to apply", "保存済み: {0}・動画を開き直すと適用",
                QualityCapText(_settings.MaxHeight)));
        else if(_liveQualityDeferred)
            SetQualityUiText(()=>UiText.F("현재 상한: {0} · 다음 재생: {1}","Current cap: {0} · Next playback: {1}","現在の上限: {0}・次の再生: {1}",
                QualityCapText(_activePlaybackMaxHeight),QualityCapText(_settings.MaxHeight)));
        else SetQualityUiText(()=>QualityCombo.Visibility==Visibility.Visible && QualityCombo.SelectedItem is not null?"":QualityCapText(_settings.MaxHeight));
    }
    private bool ClearDeferredLiveQuality()
    {
        // A failed-load notice can exist without a deferred quality selection.
        var hadFailureNotice=_failedLiveFromStartGeneration>=0;
        _failedLiveFromStartGeneration=-1;
        if(!_liveQualityDeferred && !hadFailureNotice)return false;
        _liveQualityDeferred=false;SetQualityUiText(()=>"");
        return true;
    }
    private void RefreshFeatureUiText()
    { if(_qualityUiText is {} text)QualityState.Text=text();RefreshAudioPlaybackUi();RefreshDownloadUiText(); }

    private bool _updatingAudioOnly;
    private int _audioPreferenceRevision;
    private async void AudioOnly_Changed(object sender,RoutedEventArgs e)
    {
        if(!_ready || _updatingAudioOnly || AccountWorkBlocked)return;
        var previous=_settings.AudioOnly;
        _settings.AudioOnly=AudioOnlyCheck.IsChecked==true;
        if(!TrySaveSettings())
        {
            _settings.AudioOnly=previous;_updatingAudioOnly=true;
            try{AudioOnlyCheck.IsChecked=previous;}finally{_updatingAudioOnly=false;}
            return;
        }
        var revision=++_audioPreferenceRevision;
        // This preference only invalidates future media. Keep current playback,
        // subtitle operations, and active controls in their existing mode.
        _prefetchCts?.Cancel();_prefetchAttempt=null;_preparedItem=null;_preparedPlayback=null;
        _preparedResolutions=[];_preparedCaptions=[];SetPrefetchUiText(()=>"");
        await ClearFuturePrefetchSafelyAsync();
        if(revision==_audioPreferenceRevision && !_closing)await EnsurePrefetchAsync();
    }

    private ContentControl? _popoutAudioStage;
    private void RefreshListeningStage()
    {
        var audio=_activeAudioOnly && _current is not null;
        VideoHost.Visibility=audio?Visibility.Hidden:Visibility.Visible;
        // Keep the HWND parent stable when switching the audio presentation.
        // Only the visible window should own an artwork request.
        AudioStage.Content=audio && _popoutAudioStage is null?_current:null;
        AudioStage.Visibility=AudioStage.Content is null?Visibility.Collapsed:Visibility.Visible;
        if(_popoutAudioStage is {} stage)
        {
            stage.Content=audio?_current:null;
            stage.Visibility=audio?Visibility.Visible:Visibility.Collapsed;
        }
    }

    private void RefreshAudioPlaybackUi()
    {
        RefreshListeningStage();
        SubtitleButton.IsEnabled=!_activeAudioOnly;
        SubtitleButton.ToolTip=_activeAudioOnly
            ?UiText.T("오디오 전용 재생에서는 자막을 사용하지 않습니다.","Subtitles are unavailable during audio-only playback.","音声のみの再生では字幕を使用しません。")
            :_subtitleToolTipText?.Invoke()??UiText.T("자막 목록에서 언어를 선택하거나 자막을 끕니다.","Choose a subtitle language or turn subtitles off.","字幕の言語を選択するか、字幕をオフにします。");
        if(!_activeAudioOnly)return;
        QualityCombo.IsDropDownOpen=false;QualityCombo.IsEnabled=false;QualityCombo.Visibility=Visibility.Collapsed;
        QualityLoadButton.Visibility=Visibility.Collapsed;
        SetQualityUiText(()=>UiText.T("오디오 전용","Audio only","音声のみ"));
    }

    private CookieLease AcquirePlaybackSession()=>_settings.Incognito?new CookieLease(null):_session.Acquire();

    private async Task AutoPlayNextAsync(int videoGeneration,int epoch,bool manual=false)
    {
        if(AccountWorkBlocked || (!manual && !_settings.AutoPlayNext) || epoch!=_autoplayEpoch ||
            videoGeneration!=_videoGeneration || !IsPlaybackPresented)return;
        var intent=++_autoplayIntentRevision;
        NotifyPlaybackQueueChanged();
        var accountToken=_accountCts.Token;
        bool IsCurrent()=>!AccountWorkBlocked && (manual || _settings.AutoPlayNext) && epoch==_autoplayEpoch && videoGeneration==_videoGeneration &&
            intent==_autoplayIntentRevision && IsPlaybackPresented;
        if(!IsCurrent())return;
        try
        {
        var pages=0;
        while(IsCurrent())
        {
            var changed=_playbackQueueChanged.Task;
            // A very short file can end while its UI load is still finishing.
            // Let that load settle its history and queue before auto-advancing.
            if(!manual && _videoCts is not null)
            {await changed.WaitAsync(accountToken);continue;}
            // Display, prefetch and playback all use the same current candidate.
            // Re-read after every await: a context-menu edit may replace the head.
            if(NextQueueCandidate() is {} candidate)
            {
                if(!IsCurrent())return;
                await PlayVideoAsync(candidate,explicitStart:0);
                return;
            }
            if(UsesAttachedPlaybackFeed && _loading)
            {await Task.WhenAny(_feedLoadTask,changed).WaitAsync(accountToken);continue;}
            if(UsesAttachedPlaybackFeed && _hasFeed && _hasMore && pages<4)
            {pages++;await Task.WhenAny(FetchBatchAsync(false),changed).WaitAsync(accountToken);continue;}
            if(UsesAttachedPlaybackFeed && _hasFeed && !_feedExhausted)
            {SetStatus(()=>UiText.T("다음 재생 가능한 영상을 찾지 못했습니다. 목록을 새로고침하거나 직접 선택해 주세요.","Could not find the next playable video. Refresh the list or choose a video.","次に再生できる動画が見つかりませんでした。一覧を更新するか、動画を選択してください。"));return;}
            // The load starts related metadata only after native playback succeeds.
            // Keep an early EOF's intent until that request is assigned or loading ends.
            if(!_relatedRequested)
            {
                if(_videoCts is null)break;
                await changed.WaitAsync(accountToken);continue;
            }
            var pendingRelated=_relatedTask;
            await Task.WhenAny(pendingRelated,changed).WaitAsync(accountToken);
            if(!IsCurrent())return;
            // Refresh replaces both the task and CTS. Follow the newest request,
            // including when the canceled old request has already completed.
            if(!ReferenceEquals(pendingRelated,_relatedTask) || !pendingRelated.IsCompleted || _relatedCts is not null)continue;
            await pendingRelated;
            if(!IsCurrent())return;
            // Completion or a manual edit may have produced a candidate.
            if(NextQueueCandidate() is not null)continue;
            break;
        }
        if(!IsCurrent())return;UpdateUpNext();
        if(NextQueueCandidate() is {} related)await PlayVideoAsync(related,explicitStart:0);
        else SetStatus(()=>UiText.T("목록의 다음 재생 가능한 영상이 없습니다.","There are no more playable videos in the list.","一覧に次に再生できる動画がありません。"));
        }
        catch(OperationCanceledException)when(accountToken.IsCancellationRequested || !IsCurrent()){}
    }

    private void AutoPlay_Changed(object sender,RoutedEventArgs e)
    {
        if(!_ready)return;
        _autoplayEpoch++;_settings.AutoPlayNext=AutoPlayCheck.IsChecked==true;TrySaveSettings();
        NotifyPlaybackQueueChanged();
        if(_authenticationNoticeGeneration==_videoGeneration)
        {if(_settings.AutoPlayNext)StartAuthenticationSkip();else CancelAuthenticationSkip();}
        if(!_settings.AutoPlayNext){_prefetchCts?.Cancel();_prefetchAttempt=null;_preparedItem=null;_preparedPlayback=null;SetPrefetchUiText(()=>UiText.T("자동재생 꺼짐","Autoplay off","自動再生オフ"));_=ClearFuturePrefetchSafelyAsync();}
        else{SetPrefetchUiText(()=>"");_=EnsurePrefetchAsync();}
    }
    private async void HideMembers_Changed(object sender,RoutedEventArgs e)
    {
        if(!_ready)return;
        _settings.HideMembersOnly=HideMembersCheck.IsChecked==true;TrySaveSettings();
        UpdateUpNext();
        if(_hasFeed){var view=++_viewGeneration;var source=_source;var title=_browseTitle;if(await PrepareMainNavigationAsync() && !_closing && view==_viewGeneration)await OpenFeedAsync(source,title);}
    }
    private async void Incognito_Changed(object sender,RoutedEventArgs e)
    {
        if(!_ready || AccountWorkBlocked)return;
        var enabled=IncognitoCheck.IsChecked==true;
        var openHome=false;
        SetAccountBusy(true);
        try
        {
            // Drain/cancel the old account's work before admitting any private playback.
            if(enabled)PauseHistoryOutbox();
            await ResetAccountAsync();
            _settings.Incognito=enabled;_qualityKey="";_lastSavedKey="";
            Controls.ThumbnailImage.Cache?.SetPrivateMode(enabled);
            var saved=TrySaveSettings();UpdateSessionLabel();
            if(enabled)
            {
                ShowIncognitoLanding();
            }
            else if(_session.IsConnected)openHome=true;
            else ShowStartPage();
            if(!saved)SetStatus(()=>UiText.T("시크릿 모드 변경은 현재 실행에 적용했습니다. 설정 파일 저장은 실패했으므로 다음 실행 때 다시 확인해 주세요.","Incognito mode was changed for this session. Settings could not be saved; check the mode again next time.","シークレットモードの変更を今回の起動中に適用しました。設定の保存に失敗したため、次回起動時にもう一度確認してください。"));
        }
        catch(OperationCanceledException)when(_closing){}
        catch(Exception error)when(IsStorageError(error) || error is InvalidOperationException or InvalidDataException)
        {SetStatus(()=>UiText.T("모드 전환을 완료하지 못했습니다. 현재 적용된 모드 표시를 유지합니다. 저장소 또는 팝아웃 상태를 확인해 주세요.","Could not finish switching modes. The active mode is still shown. Check storage or the popout window.","モードの切り替えを完了できませんでした。現在適用されているモードの表示を維持します。保存先または別ウィンドウの状態を確認してください。"));}
        finally{IncognitoCheck.IsChecked=_settings.Incognito;SetAccountBusy(false);UpdateSessionLabel();}
        if(openHome && !AccountWorkBlocked && !_settings.Incognito)await OpenFeedAsync("home",UiText.T("홈 추천","Home recommendations","ホームのおすすめ"));
    }
    private void ShowIncognitoLanding() => ShowStartPage();

    private void ShowStartPage()
    {
        if(_hasFeed || _source=="localhistory")
        {
            DetachPlaybackQueue();
            _feedCts?.Cancel();_feed.Stop();
            _feedGeneration++;ClearDisplayedItems();
        }
        _source="home";
        _hasFeed=_hasMore=_loading=false;
        _feedExhausted=true;
        _feedNavigationMetadata=null;
        ResetBrowseMetadata("home");
        MoreButton.Visibility=HistoryActions.Visibility=PlayListButton.Visibility=Visibility.Collapsed;
        SetFeedUiText(()=>"");
        ShowPanel("browse");
        WelcomePanel.Visibility=Visibility.Visible;
        if(_current is not null)UpdateUpNext();
        if(_settings.Incognito)
        {
            SetPageUiText(()=>UiText.T("시크릿 모드","Incognito mode","シークレットモード"));
            SetStatus(()=>UiText.T("시크릿 모드 · 로그인 쿠키를 사용하지 않고 시청 기록과 이어보기 위치를 저장하지 않습니다.",
                "Incognito · No sign-in cookies, watch history or saved resume positions.",
                "シークレットモード・ログイン Cookie を使用せず、再生履歴と再開位置を保存しません。"));
        }
        else
        {
            SetPageUiText(()=>UiText.T("홈","Home","ホーム"));
            SetStatus(()=>UiText.T("로그인 없이 검색하거나 YouTube 주소를 열 수 있습니다.",
                "You can search or open YouTube links without signing in.",
                "ログインせずに検索や YouTube リンクの再生ができます。"));
        }
    }

    private void ResetQualityDisplay(VideoItem item)
    {
        if(_activeAudioOnly){RefreshAudioPlaybackUi();return;}
        if(_qualityKey==$"{_settings.AccountKey}:{_settings.Incognito}:{item.Id}" && _resolutions.Count>0){DisplayResolutions();return;}
        _updatingQuality=true;QualityCombo.ItemsSource=null;QualityCombo.IsEnabled=false;_updatingQuality=false;
        QualityCombo.Visibility=Visibility.Collapsed;QualityLoadButton.Visibility=Visibility.Visible;QualityLoadButton.IsEnabled=true;
        RefreshQualitySelectionText();
    }
    private async void QualityLoad_Click(object sender,RoutedEventArgs e)
    {
        if(AccountWorkBlocked || _activeAudioOnly || _current==null || _qualityCts is {IsCancellationRequested:false})return;
        var generation=_videoMetadataGeneration;
        var popupRevision=++_qualityPopupRevision;
        await LoadResolutionsAsync(_current,generation);
        if(!_closing && !IsInTray && IsVisible && WindowState!=WindowState.Minimized &&
            popupRevision==_qualityPopupRevision && generation==_videoMetadataGeneration && QualityCombo.IsEnabled && QualityCombo.IsVisible)
            QualityCombo.IsDropDownOpen=true;
    }
    private async Task LoadResolutionsAsync(VideoItem item,int generation)
    {
        if(_activeAudioOnly)return;
        using var readLifetime=BeginAccountRead();
        var key=$"{_settings.AccountKey}:{_settings.Incognito}:{item.Id}";
        if(key==_qualityKey && _resolutions.Count>0){DisplayResolutions();return;}
        _qualityCts?.Cancel();using var cts=new CancellationTokenSource();_qualityCts=cts;QualityLoadButton.IsEnabled=false;
        _updatingQuality=true;QualityCombo.ItemsSource=null;QualityCombo.IsEnabled=false;SetQualityUiText(()=>UiText.T("화질 조회 중…","Checking video quality…","画質を確認中…"));_updatingQuality=false;
        try
        {
            var resolutions=await _youtube.GetResolutionsAsync(item.Url,cts.Token,_settings.Incognito);
            if(_closing || _activeAudioOnly || cts.IsCancellationRequested || generation!=_videoMetadataGeneration)return;
            _qualityKey=key;_resolutions=resolutions;DisplayResolutions();
        }
        catch(OperationCanceledException){}
        catch(Exception ex)when(ex is IOException or JsonException or InvalidDataException or Win32Exception)
        {if(!_closing && generation==_videoMetadataGeneration && !cts.IsCancellationRequested)SetQualityUiText(()=>UiText.T("화질 조회 실패 · 재시도","Quality lookup failed · Retry","画質取得失敗 · 再試行"));}
        finally{if(ReferenceEquals(_qualityCts,cts)){_qualityCts=null;QualityLoadButton.IsEnabled=true;}}
    }
    private void PublishPlaybackResolutions(VideoItem item,IReadOnlyList<int> resolutions)
    {
        // A playback response owns this video's transport-specific catalog.
        // Retire the separate lookup before publishing, including its late errors.
        // Its using/finally still owns disposal and the account-read lifetime.
        _qualityCts?.Cancel();
        _qualityKey=$"{_settings.AccountKey}:{_settings.Incognito}:{item.Id}";
        _resolutions=resolutions;
        DisplayResolutions();
    }
    private void DisplayResolutions()
    {
        if(_activeAudioOnly){RefreshAudioPlaybackUi();return;}
        _updatingQuality=true;
        try
        {
            QualityCombo.ItemsSource=_resolutions.Count>0?_resolutions.Prepend(0).ToArray():_resolutions;
            if(_resolutions.Count>0)
            {
                QualityCombo.SelectedItem=_settings.MaxHeight==0?0:_resolutions.Where(h=>h<=_settings.MaxHeight).Select(h=>(int?)h).Max();
                QualityCombo.Visibility=Visibility.Visible;QualityLoadButton.Visibility=Visibility.Collapsed;
                RefreshQualitySelectionText();QualityCombo.IsEnabled=true;
            }
            else{SetQualityUiText(()=>UiText.T("제공되는 영상 화질 정보 없음","No video quality information available","利用できる画質情報がありません"));QualityCombo.IsEnabled=false;}
        }
        finally{_updatingQuality=false;}
    }
}
