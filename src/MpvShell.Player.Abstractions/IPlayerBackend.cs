using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;

namespace MpvShell.Player.Abstractions;

public interface IPlayerBackend : IAsyncDisposable
{
    Task InitializeAsync(CancellationToken cancellationToken);
    /// <summary>
    /// 等待媒体完成加载；取消或超时只结束调用方等待，不撤回已提交的原生加载。
    /// 当前地址从原生接受加载时切换，实际播放状态由事件流同步。
    /// StopAsync 会卸载媒体，并以 OperationCanceledException 结束尚未完成的加载等待。
    /// </summary>
    Task LoadUrlAsync(string url, CancellationToken cancellationToken);
    Task PlayAsync(CancellationToken cancellationToken);
    Task PauseAsync(CancellationToken cancellationToken);
    /// <summary>卸载当前媒体并取消尚未结束的加载等待；保留地址供 Play 从头重播。</summary>
    Task StopAsync(CancellationToken cancellationToken);
    /// <summary>设置 0.25～4 倍速；实际速度由状态事件同步，换媒体与停止后仍保留。</summary>
    Task SetSpeedAsync(double speed, CancellationToken cancellationToken);
    /// <summary>提交相对跳转；命令完成不保证解码已到目标位置，实际进度以状态事件为准。</summary>
    Task SeekAsync(double deltaSeconds, CancellationToken cancellationToken);
    /// <summary>提交绝对跳转；取消等待不等于撤销已提交的跳转。</summary>
    Task SetPositionAsync(double absoluteSeconds, CancellationToken cancellationToken);
    /// <summary>仅对当前已加载的本地视频续播。返回 true 表示已提交跳转，实际落点由状态事件回报。</summary>
    Task<bool> TryResumeAsync(string source, double position, CancellationToken cancellationToken);
    Task SetVolumeAsync(int volume, CancellationToken cancellationToken);
    Task SetMuteAsync(bool muted, CancellationToken cancellationToken);
    Task<IReadOnlyList<TrackInfo>> GetTracksAsync(CancellationToken cancellationToken);
    Task SetAudioTrackAsync(int trackId, CancellationToken cancellationToken);
    Task SetSubtitleTrackAsync(int trackId, CancellationToken cancellationToken);
    /// <summary>设置当前媒体的字幕偏移并返回实际秒数。正值延后，负值提前；换片或重播时归零。</summary>
    Task<double> SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken, long? expectedMediaGeneration = null);
    /// <summary>为当前已加载的媒体添加并选中本地字幕；实际轨道列表由事件流同步。</summary>
    Task AddSubtitleAsync(string path, CancellationToken cancellationToken);
    Task<InfoPanelSnapshot> GetInfoSnapshotAsync(CancellationToken cancellationToken);
    /// <summary>供单个连续消费者同步状态；高频属性可合并，不能用作无损事件历史。</summary>
    IAsyncEnumerable<PlayerEvent> ObserveEventsAsync(CancellationToken cancellationToken);
}
