using System.Threading.Channels;
using MpvShell.Player.Abstractions;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;

namespace MpvShell.App.Tests;

internal sealed class EventPublishingBackend : IPlayerBackend
{
    private readonly Channel<PlayerEvent> _events = Channel.CreateUnbounded<PlayerEvent>();

    public CancellationToken ObservedCancellationToken { get; private set; }

    public Task InitializationCompletion { get; set; } = Task.CompletedTask;

    public Func<double, CancellationToken, Task>? SeekHandler { get; set; }

    public Func<double, CancellationToken, Task>? SetPositionHandler { get; set; }

    public Func<CancellationToken, Task>? PlayHandler { get; set; }
    public Func<CancellationToken, Task>? PauseHandler { get; set; }
    public Func<CancellationToken, Task>? StopHandler { get; set; }
    public Func<double, CancellationToken, Task>? SpeedHandler { get; set; }
    public Func<CancellationToken, Task<InfoPanelSnapshot>>? InfoHandler { get; set; }
    public Func<CancellationToken, Task<IReadOnlyList<TrackInfo>>>? TracksHandler { get; set; }
    public Func<int, CancellationToken, Task>? VolumeHandler { get; set; }
    public Func<bool, CancellationToken, Task>? MuteHandler { get; set; }

    public Func<int, CancellationToken, Task>? AudioTrackHandler { get; set; }

    public Func<int, CancellationToken, Task>? SubtitleTrackHandler { get; set; }
    public Func<double, CancellationToken, Task<double>>? SubtitleDelayHandler { get; set; }
    public Func<string, CancellationToken, Task>? AddSubtitleHandler { get; set; }
    public Func<string, double, CancellationToken, Task<bool>>? ResumeHandler { get; set; }

    public Func<string, CancellationToken, Task>? LoadHandler { get; set; }

    public TaskCompletionSource InitializationStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int ObserveCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    public void Publish(PlayerEvent playerEvent)
    {
        if (!_events.Writer.TryWrite(playerEvent))
            throw new InvalidOperationException("测试后端已结束，不能继续发布事件。");
    }

    public void FailEventObservation(Exception exception) => _events.Writer.TryComplete(exception);

    public IAsyncEnumerable<PlayerEvent> ObserveEventsAsync(CancellationToken cancellationToken)
    {
        ObserveCalls++;
        ObservedCancellationToken = cancellationToken;
        return _events.Reader.ReadAllAsync(cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _events.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        InitializationStarted.TrySetResult();
        return InitializationCompletion;
    }
    public Task LoadUrlAsync(string url, CancellationToken cancellationToken) =>
        LoadHandler?.Invoke(url, cancellationToken) ?? Task.CompletedTask;
    public Task PlayAsync(CancellationToken cancellationToken) =>
        PlayHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;
    public Task PauseAsync(CancellationToken cancellationToken) => PauseHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;
    public Task StopAsync(CancellationToken cancellationToken) => StopHandler?.Invoke(cancellationToken) ?? Task.CompletedTask;
    public Task SetSpeedAsync(double speed, CancellationToken cancellationToken) => SpeedHandler?.Invoke(speed, cancellationToken) ?? Task.CompletedTask;
    public Task SeekAsync(double deltaSeconds, CancellationToken cancellationToken) =>
        SeekHandler?.Invoke(deltaSeconds, cancellationToken) ?? Task.CompletedTask;
    public Task SetPositionAsync(double absoluteSeconds, CancellationToken cancellationToken) =>
        SetPositionHandler?.Invoke(absoluteSeconds, cancellationToken) ?? Task.CompletedTask;
    public Task SetVolumeAsync(int volume, CancellationToken cancellationToken) => VolumeHandler?.Invoke(volume, cancellationToken) ?? Task.CompletedTask;
    public Task SetMuteAsync(bool muted, CancellationToken cancellationToken) => MuteHandler?.Invoke(muted, cancellationToken) ?? Task.CompletedTask;
    public Task SetAudioTrackAsync(int trackId, CancellationToken cancellationToken) =>
        AudioTrackHandler?.Invoke(trackId, cancellationToken) ?? Task.CompletedTask;
    public Task SetSubtitleTrackAsync(int trackId, CancellationToken cancellationToken) =>
        SubtitleTrackHandler?.Invoke(trackId, cancellationToken) ?? Task.CompletedTask;
    public Task<double> SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken, long? expectedMediaGeneration = null) =>
        SubtitleDelayHandler?.Invoke(seconds, cancellationToken) ?? Task.FromResult(seconds);
    public Task AddSubtitleAsync(string path, CancellationToken cancellationToken) =>
        AddSubtitleHandler?.Invoke(path, cancellationToken) ?? Task.CompletedTask;
    public Task<bool> TryResumeAsync(string source, double position, CancellationToken cancellationToken) =>
        ResumeHandler?.Invoke(source, position, cancellationToken) ?? Task.FromResult(false);

    public Task<IReadOnlyList<TrackInfo>> GetTracksAsync(CancellationToken cancellationToken) =>
        TracksHandler?.Invoke(cancellationToken) ?? Task.FromResult<IReadOnlyList<TrackInfo>>(Array.Empty<TrackInfo>());

    public Task<InfoPanelSnapshot> GetInfoSnapshotAsync(CancellationToken cancellationToken) =>
        InfoHandler?.Invoke(cancellationToken) ?? Task.FromResult(new InfoPanelSnapshot(null, null, null, null, null, null, null));
}
