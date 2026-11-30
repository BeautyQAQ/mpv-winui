using MpvShell.Player.Abstractions.Models;

namespace MpvShell.App.ViewModels;

public partial class PlayerViewModel
{
    private string? _resumeSource;
    private string? _openingSource;
    private PlaybackState? _lastBackendPlayback;
    private double? _resumeTargetAwaitingPosition;
    private bool _closing;

    internal void SaveResumePositionBeforeClose()
    {
        if (_closing) return;
        _closing = true;
        // 渲染器卸载可能改变后端状态；关闭只取一次卸载前的位置。
        SaveCurrentResumePosition();
        _resumeSource = null;
    }

    private void SaveCurrentResumePosition()
    {
        var source = _resumeSource;
        if (source is null || SuppressRecentMediaRecording || IsLoading || _resumeTargetAwaitingPosition.HasValue || _hasReachedEnd ||
            _lastBackendPlayback is not { IsStopped: false, IsSeekable: true, HasVideoTrack: true } playback || !MatchesObservedSource(source))
            return;

        var seconds = playback.PositionSeconds;
        var duration = playback.DurationSeconds;
        if (!double.IsFinite(seconds) || !double.IsFinite(duration) || duration <= 0 || seconds < 0) return;
        double? position = seconds > 0 && seconds < duration ? seconds : null;
        _ = StartHistoryOperation(() => _recentUrlStore.SaveResumePositionAsync(source, position), _historyVersion);
    }

    private bool MatchesObservedSource(string source) =>
        Path.IsPathFullyQualified(source) && _lastBackendPlayback?.CurrentUrl is { } observed &&
        string.Equals(Path.GetFullPath(source), observed, StringComparison.OrdinalIgnoreCase);

    private async Task ClearPositionAfterStopAsync(Task stopping, string source, long version)
    {
        // 在停止回复前已登记为历史任务，即使窗口随后关闭也会等待本次清除。
        try { await stopping; }
        catch { return; } // 停止命令负责呈现错误，失败时保留离开前的进度。
        if (version == _mediaVersion) _resumeSource = null;
        await _recentUrlStore.SaveResumePositionAsync(source, null);
    }

    private void ForgetResumePosition(string? source)
    {
        _resumeSource = null;
        if (source is null || _closing || SuppressRecentMediaRecording || !Path.IsPathFullyQualified(source)) return;
        _ = StartHistoryOperation(() => _recentUrlStore.SaveResumePositionAsync(source, null), _historyVersion);
    }
}
