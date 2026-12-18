using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using FkYouTube.Services;

namespace FkYouTube;

public partial class MainWindow
{
    private ToolchainUpdateService? _toolUpdates;
    private ToolchainUpdateInfo? _toolUpdateInfo;
    private ToolchainStatus? _toolStatus;
    private CancellationTokenSource? _toolUpdateCts;
    private Task _toolUpdateTask = Task.CompletedTask;
    private bool _checkingApp;
    private Func<string>? _appUpdateMessage, _toolUpdateMessage;
    private ToolchainUpdateService ToolUpdates => _toolUpdates ??= new(_paths);
    private ToolchainTool SelectedTool => (ToolUpdateChoice.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "deno"
        ? ToolchainTool.Deno : ToolchainTool.YtDlp;

    private void InitializeToolUpdates()
    {
        AppVersionText.Text = ToolchainUpdateService.AppVersion;
        RefreshAppUpdateText();
        ToolUpdateChoice.SelectionChanged += (_, _) =>
        {
            _toolUpdateInfo = null;
            _toolUpdateMessage = null;
            RefreshToolStatusText();
            RefreshToolUpdateControls();
        };
        // Local state only. No update check or network request at startup.
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            _toolStatus = await ToolUpdates.GetStatusAsync(token);
            RefreshToolStatusText();
        });
    }

    private void RefreshToolStatusText()
    {
        var lines = new List<string>();
        if (_toolStatus is { } status)
        {
            lines.Add($"yt-dlp {status.YtDlpVersion} · Deno {status.DenoVersion}");
            if (status.PendingDescription is { } pending)
                lines.Add(UiText.T("재시작 후 적용 · ", "After restart · ", "再起動後 · ") + pending);
            else if (status.HasPending)
                lines.Add(UiText.T("예약한 도구를 확인하지 못했습니다. 예약을 취소할 수 있습니다.",
                    "The pending tools could not be verified. You can discard the reservation.",
                    "予約済みのツールを確認できませんでした。予約を取り消せます。"));
            if (!string.IsNullOrWhiteSpace(status.StartupMessage)) lines.Add(status.StartupMessage);
        }
        if (_toolUpdateMessage is { } message) lines.Add(message());
        else if (_toolUpdateInfo is { } info && info.Tool == SelectedTool) lines.Add(ToolUpdateInfoText(info));
        ToolUpdateState.Text = string.Join("\n", lines);
    }

    private static string ToolUpdateInfoText(ToolchainUpdateInfo info)
    {
        if (info.IsUpdateAvailable)
            return UiText.F("공식 안정판 {0}을 받을 수 있습니다.", "Official stable {0} is available.", "公式安定版 {0} をダウンロードできます。", info.Version);
        if (info.PendingVersion is { } pending && ToolchainValidation.CompareVersions(info.Version, pending) <= 0 &&
            ToolchainValidation.CompareVersions(pending, info.InstalledVersion) > 0)
            return UiText.F("이미 {0} 버전을 예약했습니다.", "Version {0} is already prepared.", "バージョン {0} は予約済みです。", pending);
        return ToolchainValidation.CompareVersions(info.Version, info.InstalledVersion) == 0
            ? UiText.F("최신 안정판 {0}을 사용 중입니다.", "Using the latest stable release {0}.", "最新の安定版 {0} を使用中です。", info.Version)
            : UiText.F("현재 버전이 공식 안정판 {0}보다 최신입니다.", "Your version is newer than stable {0}.", "現在のバージョンは安定版 {0} より新しいです。", info.Version);
    }

    private void RefreshAppUpdateText() => AppUpdateState.Text = _appUpdateMessage?.Invoke() ??
        UiText.T("버전 확인을 누르면 GitHub에서 정식판 정보를 가져옵니다.",
            "Check for updates to see the latest stable release on GitHub.",
            "更新を確認すると GitHub から安定版の情報を取得します。");

    private void RefreshToolUpdateUiText()
    {
        RefreshAppUpdateText();
        RefreshToolStatusText();
        RefreshToolUpdateControls();
    }

    private void RefreshToolUpdateControls()
    {
        var busy = _toolUpdateCts is not null;
        AppCheckButton.IsEnabled = !busy && !_closing;
        AppReleasesButton.IsEnabled = !_closing;
        AppCancelButton.IsEnabled = busy && _checkingApp && !_closing;
        ToolUpdateChoice.IsEnabled = !busy && !_closing;
        ToolCheckButton.IsEnabled = !busy && !_closing;
        ToolDownloadButton.IsEnabled = !busy && !_closing && _toolUpdateInfo is { IsUpdateAvailable: true } info && info.Tool == SelectedTool;
        ToolRollbackButton.IsEnabled = !busy && !_closing && _toolStatus?.CanRollback == true;
        ToolBundledButton.IsEnabled = !busy && !_closing;
        ToolDiscardButton.IsEnabled = !busy && !_closing && _toolStatus?.HasPending == true;
        ToolCancelButton.IsEnabled = busy && !_checkingApp && !_closing;
    }

    private async Task RunToolOperationAsync(Func<CancellationToken, Task> operation, bool appCheck = false)
    {
        if (_closing || _toolUpdateCts is not null) return;
        using var cts = new CancellationTokenSource();
        _toolUpdateCts = cts;
        _checkingApp = appCheck;
        if (appCheck) _appUpdateMessage = () => UiText.T("FK_YT 정식판 확인 중…", "Checking FK_YT releases…", "FK_YT の安定版を確認中…");
        else _toolUpdateMessage = null;
        RefreshToolUpdateUiText();
        try { await operation(cts.Token); }
        catch (OperationCanceledException)
        {
            if (appCheck) _appUpdateMessage = () => UiText.T("버전 확인을 취소했습니다.", "Update check canceled.", "更新の確認をキャンセルしました。");
            else _toolUpdateMessage = () => UiText.T("취소했습니다. 현재 도구는 유지됩니다.", "Canceled. Current tools are unchanged.", "キャンセルしました。現在のツールは維持されます。");
        }
        catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException
            or System.Net.Http.HttpRequestException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception
            or KeyNotFoundException or FormatException or ArgumentException or OverflowException)
        {
            if (appCheck) _appUpdateMessage = () => UiText.T("정식판을 확인하지 못했습니다. 잠시 후 다시 시도하거나 배포 페이지를 열어 주세요.",
                "Could not verify the latest release. Try again later or open the releases page.",
                "安定版を確認できませんでした。後で再試行するか、リリースページを開いてください。");
            else
            {
                var detail = error.Message;
                _toolUpdateMessage = () => UiText.T("도구 작업을 완료하지 못했습니다. 현재 도구는 유지됩니다.",
                    "Tool operation failed. Current tools are unchanged.",
                    "ツール操作を完了できませんでした。現在のツールは維持されます。") + "\n" + detail;
            }
        }
        finally
        {
            if (ReferenceEquals(_toolUpdateCts, cts)) _toolUpdateCts = null;
            _checkingApp = false;
            if (!_closing) RefreshToolUpdateUiText();
        }
    }

    private async void AppCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing) return;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            var result = await ToolUpdates.CheckAppAsync(token);
            token.ThrowIfCancellationRequested();
            _appUpdateMessage = () => result.Comparison switch
            {
                > 0 => UiText.F("정식판 {0}을 배포 페이지에서 받을 수 있습니다.",
                    "Stable {0} is available on the releases page.", "安定版 {0} をリリースページから入手できます。", result.StableVersion),
                < 0 => UiText.F("현재 빌드가 최신 정식판 {0}보다 앞서 있습니다.",
                    "Your build is newer than stable {0}.", "現在のビルドは安定版 {0} より新しいです。", result.StableVersion),
                _ => UiText.F("최신 정식판 {0}을 사용 중입니다.", "Using the latest stable release {0}.",
                    "最新の安定版 {0} を使用中です。", result.StableVersion)
            };
        }, appCheck: true);
        await _toolUpdateTask;
    }

    private void AppReleases_Click(object sender, RoutedEventArgs e)
    {
        if (_closing) return;
        try
        {
            ToolchainUpdateService.ValidateOfficialUri(new Uri(ToolchainUpdateService.AppReleasesUrl));
            Process.Start(new ProcessStartInfo(ToolchainUpdateService.AppReleasesUrl) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            _appUpdateMessage = () => UiText.T("브라우저에서 열어 주세요.", "Open this link in your browser.", "ブラウザーで開いてください。") +
                "\n" + ToolchainUpdateService.AppReleasesUrl;
            RefreshAppUpdateText();
        }
    }

    private async void ToolCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing) return;
        var tool = SelectedTool;
        _toolUpdateInfo = null;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            _toolUpdateMessage = () => UiText.T("공식 안정판을 확인하는 중…", "Checking official stable releases…", "公式安定版を確認中…");
            RefreshToolStatusText();
            var info = await ToolUpdates.CheckAsync(tool, token);
            token.ThrowIfCancellationRequested();
            _toolUpdateMessage = null;
            if (!_closing && tool == SelectedTool) _toolUpdateInfo = info;
        });
        await _toolUpdateTask;
    }

    private async void ToolDownload_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing || _toolUpdateInfo is not { IsUpdateAvailable: true } info || info.Tool != SelectedTool) return;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            var owner = _toolUpdateCts;
            var acceptingProgress = true;
            var progress = new Progress<ToolchainUpdateProgress>(p =>
            {
                if (!acceptingProgress || _closing || token.IsCancellationRequested || !ReferenceEquals(_toolUpdateCts, owner)) return;
                _toolUpdateMessage = () => p.Message + (p.TotalBytes is > 0
                    ? $" · {p.BytesReceived / 1048576d:N1} / {p.TotalBytes / 1048576d:N1} MiB" : "");
                RefreshToolStatusText();
            });
            // Progress<T> posts to the UI context. Retire queued callbacks before
            // publishing any completion/cancellation/error or successor status.
            try { await ToolUpdates.StageAsync(info, progress, token); }
            finally { acceptingProgress = false; }
            _toolUpdateInfo = null;
            _toolUpdateMessage = null;
            // A normal return means the pending journal was committed. A late
            // Cancel must not hide that successful restart reservation.
            _toolStatus = await ToolUpdates.GetStatusAsync(CancellationToken.None);
            RefreshToolStatusText();
        });
        await _toolUpdateTask;
    }

    private async void ToolRollback_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing) return;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            try { await ToolUpdates.RollbackAsync(token); }
            catch
            {
                // A verified-invalid previous set may have been remembered even
                // though no reservation was published. Refresh only button state;
                // the outer handler must retain the original failure explanation.
                try { if (!_closing) _toolStatus = await ToolUpdates.GetStatusAsync(CancellationToken.None); }
                catch { } // Status refresh must never replace the operation error.
                throw;
            }
            _toolUpdateInfo = null;
            _toolStatus = await ToolUpdates.GetStatusAsync(CancellationToken.None);
            RefreshToolStatusText();
        });
        await _toolUpdateTask;
    }

    private async void ToolBundled_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing) return;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            await ToolUpdates.RestoreBundledAsync(token);
            _toolUpdateInfo = null;
            _toolStatus = await ToolUpdates.GetStatusAsync(CancellationToken.None);
            RefreshToolStatusText();
        });
        await _toolUpdateTask;
    }

    private async void ToolDiscard_Click(object sender, RoutedEventArgs e)
    {
        if (_toolUpdateCts is not null || _closing || _toolStatus?.HasPending != true) return;
        _toolUpdateTask = RunToolOperationAsync(async token =>
        {
            await ToolUpdates.DiscardPendingAsync(token);
            _toolUpdateInfo = null;
            _toolStatus = await ToolUpdates.GetStatusAsync(CancellationToken.None);
            _toolUpdateMessage = () => UiText.T("적용 예약을 취소했습니다.", "Pending changes discarded.", "適用の予約を取り消しました。");
        });
        await _toolUpdateTask;
    }
    private void AppCancel_Click(object sender, RoutedEventArgs e) { if (_checkingApp) _toolUpdateCts?.Cancel(); }
    private void ToolCancel_Click(object sender, RoutedEventArgs e) { if (!_checkingApp) _toolUpdateCts?.Cancel(); }
    private async Task DrainToolUpdatesAsync()
    {
        _toolUpdateCts?.Cancel();
        await _toolUpdateTask;
    }
}
