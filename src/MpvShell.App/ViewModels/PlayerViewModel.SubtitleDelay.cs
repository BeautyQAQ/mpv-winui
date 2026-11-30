using CommunityToolkit.Mvvm.Input;

namespace MpvShell.App.ViewModels;

public partial class PlayerViewModel
{
    private readonly SemaphoreSlim _subtitleDelayGate = new(1, 1);
    private double _subtitleDelay;
    private long _subtitleDelayGeneration;

    public bool CanAdjustSubtitleDelay => CanAddExternalSubtitle &&
        SubtitleTrackOptions.Any(option => option.Track.Id > 0 && option.IsSelected);

    public string SubtitleDelayLabel => _subtitleDelay switch
    {
        < 0 => $"已提前 {-_subtitleDelay:0.0} 秒",
        > 0 => $"已延后 {_subtitleDelay:0.0} 秒",
        _ => "0.0 秒",
    };

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task AdvanceSubtitlesAsync() => AdjustSubtitleDelayAsync(-0.1);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task DelaySubtitlesAsync() => AdjustSubtitleDelayAsync(0.1);

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task ResetSubtitleDelayAsync() => AdjustSubtitleDelayAsync(null);

    private async Task AdjustSubtitleDelayAsync(double? step)
    {
        if (!CanAdjustSubtitleDelay) return;
        var mediaVersion = _mediaVersion;
        var entry = State.MediaGeneration;
        // 连点及重置按顺序使用上次实际生效的偏移，换片前排队的点击直接丢弃。
        await _subtitleDelayGate.WaitAsync();
        try
        {
            if (!IsCurrentMediaOperation(mediaVersion) || entry != State.MediaGeneration || !CanAdjustSubtitleDelay) return;
            var generation = _subtitleDelayGeneration;
            var target = step.HasValue ? Math.Round(_subtitleDelay + step.Value, 1) : 0;
            var applied = await _backend.SetSubtitleDelayAsync(target, CancellationToken.None, entry);
            // 打开无效路径时旧片仍在播放，已提交的偏移仍有效。成功换片才丢弃旧回执。
            if (_disposed || HasTerminalFailure || generation != _subtitleDelayGeneration) return;
            SetSubtitleDelay(applied);
            if (IsCurrentMediaOperation(mediaVersion)) ErrorMessage = null;
        }
        catch (OperationCanceledException) { } // 原生播放器已进入下一条媒体。
        catch (Exception ex)
        {
            if (!IsCurrentMediaOperation(mediaVersion)) return;
            ShowControls();
            ReportError($"调整字幕时间失败：{ex.Message}");
        }
        finally { _subtitleDelayGate.Release(); }
    }

    private void SetSubtitleDelay(double seconds) =>
        SetProperty(ref _subtitleDelay, seconds, nameof(SubtitleDelayLabel));

    private void ResetSubtitleDelayForMedia()
    {
        _subtitleDelayGeneration++;
        SetSubtitleDelay(0);
    }
}
