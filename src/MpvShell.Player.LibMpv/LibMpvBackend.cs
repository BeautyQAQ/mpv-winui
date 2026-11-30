using System.Globalization;
using System.Diagnostics;
using MpvShell.Player.Abstractions;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;
using MpvShell.Player.LibMpv.Native;

namespace MpvShell.Player.LibMpv;

public sealed class LibMpvBackend : IPlayerBackend
{
    private readonly MpvPlayerSession _session;
    private readonly object _stateGate = new();
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly SemaphoreSlim _mediaSubmissionGate = new(1, 1);
    private readonly PlayerEventBuffer _events = new();
    private readonly Dictionary<string, object?> _properties = new(StringComparer.Ordinal);
    private readonly PlaybackMemoryProbe? _memoryProbe = PlaybackMemoryProbe.Create();
    private PlaybackState _state = PlaybackState.Initial;
    private IReadOnlyList<TrackInfo> _tracks = Array.Empty<TrackInfo>();
    private InfoPanelSnapshot _info = new(null, null, null, null, null, null, null);
    private bool _paused = true;
    private bool _idle = true;
    private bool _loaded;
    private bool _ended;
    private bool _awaitingStart;
    private long? _pendingEntryId;
    private long? _playingEntryId;
    private bool _mediaActive;
    private bool _isBuffering;
    private bool _ignoreStoppedMediaEvents;
    private long _stopVersion;
    private long _mediaVersion;
    private long _seekabilityVersion;
    private Exception? _terminalError;
    private TaskCompletionSource? _loadCompletion;
    private int _disposed;
    private long _lastDiagnosticTimestamp;

    public LibMpvBackend(MpvPlayerSession session)
    {
        _session = session;
        _session.EventReceived += OnSessionEvent;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        await _session.InitializeAsync(cancellationToken).ConfigureAwait(false);
        lock (_stateGate)
        {
            ThrowIfUnavailable();
            PublishState();
            _memoryProbe?.Start(_session, CaptureMemoryProbeState);
        }
    }

    public async Task LoadUrlAsync(string url, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        var source = ValidateMediaSource(url);
        long stopVersion;
        lock (_stateGate) stopVersion = _stopVersion;
        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = true; // 与提交回调在 _stateGate 内协调；等待结束不等于原生加载结束。
        try
        {
            // Stop 不等待 FileLoaded，但必须排在当前加载提交之后，不能被 pause/loadfile 间的
            // 异步让出反向覆盖。停止前排队的后续加载也不能在停止后自行开始播放。
            await _mediaSubmissionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                lock (_stateGate)
                {
                    ThrowIfUnavailable();
                    if (stopVersion != _stopVersion) throw new OperationCanceledException("加载已被停止操作取消。");
                }
                await _session.SetPropertyAsync("pause", false, cancellationToken).ConfigureAwait(false);
                ThrowIfUnavailable();
                await _session.CommandAsync(["loadfile", source, "replace"], cancellationToken, () =>
                {
                    lock (_stateGate)
                    {
                        if (_disposed != 0 || _terminalError is not null) return;
                        Trace.WriteLine($"[libmpv] 加载媒体：{(Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? $"{uri.Scheme}://{uri.IdnHost}:{uri.Port}/[媒体]" : Path.GetFileName(source))}");
                        _state = _state with { CurrentUrl = source, IsStopped = false };
                        _mediaVersion++;
                        _memoryProbe?.BeginMedia();
                        _events.ResetMedia();
                        _loadCompletion = waiting ? completion : null;
                        _awaitingStart = true;
                        _pendingEntryId = null;
                        _mediaActive = false;
                        _loaded = false;
                        _ended = false;
                        _idle = true;
                        _ignoreStoppedMediaEvents = false;
                        PublishBuffering(false);
                        PublishState();
                    }
                }).ConfigureAwait(false);
            }
            finally { _mediaSubmissionGate.Release(); }
            // loadfile 的命令回复只表示已排队；真正读取媒体头失败必须返回给调用方。
            await completion.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex) { throw new TimeoutException("加载媒体超时，请检查地址或网络连接。", ex); }
        finally
        {
            lock (_stateGate)
            {
                waiting = false;
                if (ReferenceEquals(_loadCompletion, completion)) _loadCompletion = null;
                // 仅移除调用方等待；已提交加载仍由 StartFile / FileLoaded / EndFile 推进。
            }
            _loadGate.Release();
        }
    }

    internal static string ValidateMediaSource(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32_768 || input.Contains('\0'))
            throw new ArgumentException("请输入有效的本地媒体路径或 HTTP / HTTPS 直链。", nameof(input));
        var source = input.Trim();
        if (Path.IsPathFullyQualified(source) && File.Exists(source))
            return Path.GetFullPath(source);
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host))
            return uri.AbsoluteUri;
        throw new ArgumentException("仅支持存在的本地媒体文件及 HTTP / HTTPS 直链。", nameof(input));
    }

    public Task PlayAsync(CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        string? replay;
        lock (_stateGate)
        {
            if (!_loaded && !_ended && !(_state.IsStopped && _state.CurrentUrl is not null))
                throw new InvalidOperationException("请先打开媒体。");
            replay = _ended || _state.IsStopped ? _state.CurrentUrl : null;
        }
        return replay is not null ? LoadUrlAsync(replay, cancellationToken) : SetAsync("pause", false, cancellationToken);
    }
    public Task PauseAsync(CancellationToken cancellationToken) => SetAsync("pause", true, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        cancellationToken.ThrowIfCancellationRequested();
        // 等待者可以退出；原生受理后的停止必须独立收敛，不能留下一个永远没有确认的屏障。
        return StopCoreAsync(cancellationToken).WaitAsync(cancellationToken);
    }

    private async Task StopCoreAsync(CancellationToken cancellationToken)
    {
        await _mediaSubmissionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfUnavailable();
            cancellationToken.ThrowIfCancellationRequested();
            await _session.CommandAsync(["stop"], cancellationToken, () =>
            {
                lock (_stateGate)
                {
                    if (_disposed != 0 || _terminalError is not null) return;
                    _stopVersion++;
                    if (_memoryProbe is not null) _memoryProbe.StopPending = true;
                    _ignoreStoppedMediaEvents = true;
                    _loadCompletion?.TrySetCanceled();
                    _loadCompletion = null;
                    _awaitingStart = false;
                    _pendingEntryId = null;
                }
            }, completeAfterSubmission: true).ConfigureAwait(false);

            // stop 的命令回复只说明设置了 PT_STOP；原生音视频卸载及 EndFile 尚可能未完成。
            // v0.41 在释放音视频并发出 EndFile 后才清 filename，因此 path 不可用是卸载确认。
            // 无媒体/重复停止不会产生 EndFile，也能由同一查询确认。查询请求仍走事件线程。
            var confirmation = Stopwatch.StartNew();
            while (await HasNativeMediaAsync().ConfigureAwait(false))
            {
                if (confirmation.Elapsed > TimeSpan.FromSeconds(15))
                    throw new TimeoutException("停止媒体超时，请重新打开播放器。");
                await Task.Delay(10).ConfigureAwait(false);
            }
            lock (_stateGate)
            {
                ThrowIfUnavailable();
                _loaded = false;
                _ended = false;
                _idle = true;
                _mediaActive = false;
                _events.ResetMedia();
                PublishBuffering(false);
                ClearMedia();
                _state = _state with { IsStopped = true };
                if (_memoryProbe is not null) _memoryProbe.StopPending = false;
                PublishState();
            }
        }
        catch
        {
            if (_memoryProbe is { } probe)
            {
                lock (_stateGate)
                {
                    if (probe.StopPending) probe.HasError = true;
                    probe.StopPending = false;
                }
            }
            throw;
        }
        finally { _mediaSubmissionGate.Release(); }
    }

    private async Task<bool> HasNativeMediaAsync()
    {
        try { return await _session.GetPropertyAsync("path", CancellationToken.None).ConfigureAwait(false) is not null; }
        catch (MpvException error) when (error.ErrorCode == -10) { return false; } // MPV_ERROR_PROPERTY_UNAVAILABLE
    }

    public Task SetSpeedAsync(double speed, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        if (!double.IsFinite(speed) || speed is < 0.25 or > 4)
            throw new ArgumentOutOfRangeException(nameof(speed), "播放速度必须在 0.25～4 倍之间。");
        return SetAsync("speed", speed, cancellationToken);
    }

    public async Task SeekAsync(double deltaSeconds, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        if (!double.IsFinite(deltaSeconds)) throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        double? fromEnd;
        lock (_stateGate)
        {
            ThrowIfStopped();
            fromEnd = _ended && !_loaded ? Math.Max(0, _state.PositionSeconds + deltaSeconds) : null;
        }
        if (fromEnd is double target)
            await SetPositionAsync(target, cancellationToken).ConfigureAwait(false);
        else
            await _session.CommandAsync(["seek", deltaSeconds.ToString("R", CultureInfo.InvariantCulture), "relative+exact"], cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPositionAsync(double absoluteSeconds, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        if (!double.IsFinite(absoluteSeconds) || absoluteSeconds < 0) throw new ArgumentOutOfRangeException(nameof(absoluteSeconds));
        string? replay;
        lock (_stateGate)
        {
            ThrowIfStopped();
            replay = _ended && !_loaded ? _state.CurrentUrl : null;
        }
        if (replay is not null) await LoadUrlAsync(replay, cancellationToken).ConfigureAwait(false);
        await _session.CommandAsync(["seek", absoluteSeconds.ToString("R", CultureInfo.InvariantCulture), "absolute+exact"], cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TryResumeAsync(string source, double position, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(source) || !double.IsFinite(position) || position <= 0) return false;
        var path = Path.GetFullPath(source);
        var version = GetLoadedMediaVersion(path);
        if (version is null) return false;

        await _mediaSubmissionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (version != GetLoadedMediaVersion(path)) return false;
            // FileLoaded 可先于属性观察事件送达。直接读取本片能力，防止使用上一部片的时长。
            if (await _session.GetPropertyAsync("seekable", cancellationToken).ConfigureAwait(false) is not true) return false;
            var duration = Number(await _session.GetPropertyAsync("duration", cancellationToken).ConfigureAwait(false));
            if (!double.IsFinite(duration) || position >= duration) return false;
            var tracks = await _session.GetPropertyAsync("track-list", cancellationToken).ConfigureAwait(false);
            if (!HasSelectedVideoTrack(tracks) || version != GetLoadedMediaVersion(path)) return false;
            await _session.CommandAsync(["seek", position.ToString("R", CultureInfo.InvariantCulture), "absolute+exact"],
                cancellationToken, completeAfterSubmission: true).ConfigureAwait(false);
            return true;
        }
        catch (MpvException ex) when (ex.ErrorCode == -10) { return false; } // 媒体已结束或当前属性不可用。
        finally { _mediaSubmissionGate.Release(); }
    }

    public Task SetVolumeAsync(int volume, CancellationToken cancellationToken) => SetAsync("volume", Math.Clamp(volume, 0, 100), cancellationToken);
    public Task SetMuteAsync(bool muted, CancellationToken cancellationToken) => SetAsync("mute", muted, cancellationToken);
    public Task SetAudioTrackAsync(int trackId, CancellationToken cancellationToken) => SetAsync("aid", trackId <= 0 ? "no" : trackId, cancellationToken);
    public Task SetSubtitleTrackAsync(int trackId, CancellationToken cancellationToken) => SetAsync("sid", trackId <= 0 ? "no" : trackId, cancellationToken);

    public async Task<double> SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken, long? expectedMediaGeneration = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!float.IsFinite((float)seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var mediaVersion = expectedMediaGeneration ?? GetLoadedMediaVersion()
            ?? throw new InvalidOperationException("请先打开媒体，再调整字幕时间。");

        await _mediaSubmissionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long entryId;
            lock (_stateGate)
            {
                if (mediaVersion != GetLoadedMediaVersion() || _playingEntryId is not long playingId)
                    throw new OperationCanceledException("媒体已切换，取消调整字幕时间。");
                entryId = playingId;
            }
            await _session.SetFileSubtitleDelayAsync(entryId, seconds, cancellationToken).ConfigureAwait(false);
            var applied = await _session.GetPropertyAsync("sub-delay", CancellationToken.None).ConfigureAwait(false);
            if (mediaVersion != GetLoadedMediaVersion())
                throw new OperationCanceledException("媒体已切换，取消调整字幕时间。");
            return applied is double value && double.IsFinite(value)
                ? value : throw new InvalidOperationException("无法读取字幕时间偏移。");
        }
        finally { _mediaSubmissionGate.Release(); }
    }

    public async Task AddSubtitleAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var mediaVersion = GetLoadedMediaVersion() ?? throw new InvalidOperationException("请先打开媒体，再加载字幕。");
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\0') || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("请选择本地字幕文件。", nameof(path));
        var source = Path.GetFullPath(path);

        // 等待 sub-add 的原生回复后，再允许提交换片或停止。
        await _mediaSubmissionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (mediaVersion != GetLoadedMediaVersion())
                throw new OperationCanceledException("媒体已切换，取消加载字幕。");
            await _session.CommandAsync(["sub-add", source, "cached", Path.GetFileName(source)], cancellationToken,
                completeAfterSubmission: true).ConfigureAwait(false);
        }
        finally { _mediaSubmissionGate.Release(); }
    }

    private long? GetLoadedMediaVersion(string? expectedSource = null)
    {
        lock (_stateGate)
        {
            ThrowIfUnavailable();
            if (expectedSource is not null && !StringComparer.Ordinal.Equals(expectedSource, _state.CurrentUrl)) return null;
            return _loaded && _mediaActive && !_ended && !_ignoreStoppedMediaEvents ? _mediaVersion : null;
        }
    }

    private void ThrowIfStopped()
    {
        if (_ignoreStoppedMediaEvents || _state.IsStopped)
            throw new InvalidOperationException("媒体已停止，请先播放。");
    }

    private Task SetAsync(string property, object value, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        return _session.SetPropertyAsync(property, value, cancellationToken);
    }

    public Task<IReadOnlyList<TrackInfo>> GetTracksAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateGate) return Task.FromResult(_tracks);
    }

    public Task<InfoPanelSnapshot> GetInfoSnapshotAsync(CancellationToken cancellationToken)
    {
        ThrowIfDisposed();
        cancellationToken.ThrowIfCancellationRequested();
        lock (_stateGate) return Task.FromResult(_info);
    }

    public IAsyncEnumerable<PlayerEvent> ObserveEventsAsync(CancellationToken cancellationToken) =>
        _events.ReadAllAsync(cancellationToken);

    internal void OnSessionEvent(SessionEvent playerEvent)
    {
        lock (_stateGate)
        {
            if (_disposed != 0 || _terminalError is not null) return;
            // stop 已被原生受理后，排队中的媒体事件不能把清空状态、EOF 或错误带回来。
            // 会话故障与全局属性仍须送达；新加载通过提交回调和 entry id 开启下一代媒体。
            if (_ignoreStoppedMediaEvents && playerEvent.Id is MpvEventId.StartFile or MpvEventId.FileLoaded or MpvEventId.EndFile)
                return;
            // 新媒体尚未发出 StartFile 时，忽略排队中的旧媒体状态/结束事件。
            if (_awaitingStart && playerEvent.Id is MpvEventId.EndFile or MpvEventId.FileLoaded)
                return;
            if (playerEvent.Error is not null || playerEvent.Id == MpvEventId.Shutdown)
            {
                var error = playerEvent.Error ?? new InvalidOperationException("播放器会话已关闭。");
                var kind = playerEvent.ErrorKind ?? playerEvent.Id switch
                {
                    MpvEventId.Shutdown => PlayerErrorKind.Session,
                    MpvEventId.QueueOverflow => PlayerErrorKind.EventQueue,
                    MpvEventId.EndFile => _loaded ? PlayerErrorKind.Playback : PlayerErrorKind.Loading,
                    _ => PlayerErrorKind.EventStream,
                };
                var fault = new BackendFaulted(error.Message, kind);
                Trace.WriteLine($"[libmpv] {kind} 错误：{error}");
                if (_memoryProbe is not null) _memoryProbe.HasError = true;
                _mediaActive = false;
                PublishBuffering(false);
                if (fault.IsTerminal)
                {
                    _terminalError = error;
                    _loaded = false;
                    _ended = false;
                    _idle = true;
                    _awaitingStart = false;
                    _loadCompletion?.TrySetException(error);
                    PublishState();
                    Publish(fault);
                    return;
                }
                Publish(fault);
                if (kind == PlayerErrorKind.EventQueue)
                {
                    // 溢出可能丢失 FileLoaded/EndFile，当前加载等待不能再依赖这些事件。
                    // 允许重新加载；旧 FileLoaded 不能单独恢复播放，必须先看到新 StartFile。
                    _loaded = false;
                    _ended = false;
                    _idle = true;
                    _pendingEntryId = null;
                    _events.ClearEnd();
                    _loadCompletion?.TrySetException(error);
                    PublishState();
                    return;
                }
            }

            switch (playerEvent.Id)
            {
                case MpvEventId.CommandReply when playerEvent.PlaylistEntryId is long entryId:
                    // loadfile 的命令回复携带新条目的原生 playlist_entry_id；先于其 StartFile 更新归属期望。
                    _pendingEntryId = entryId;
                    break;
                case MpvEventId.StartFile:
                    // 归属校验：等待新加载期间只接受与 loadfile 回复 ID 一致的 StartFile。旧媒体的迟到
                    // StartFile 若清除等待标记，紧随其后的旧 EndFile 会把仍在加载的新媒体误判为中止。
                    if (_awaitingStart && playerEvent.PlaylistEntryId != _pendingEntryId) return;
                    _events.ResetMedia();
                    _awaitingStart = false;
                    _mediaVersion++;
                    _playingEntryId = playerEvent.PlaylistEntryId;
                    if (_memoryProbe is not null) _memoryProbe.HasError = false;
                    _loaded = false;
                    _ended = false;
                    _mediaActive = true;
                    PublishBuffering(false);
                    ClearMedia();
                    _state = _state with { IsStopped = false, MediaGeneration = _mediaVersion };
                    PublishState();
                    break;
                case MpvEventId.FileLoaded:
                    if (!_mediaActive) break;
                    Trace.WriteLine("[libmpv] 媒体加载完成。");
                    _loaded = true;
                    _idle = false;
                    PublishState();
                    _ = RefreshSeekabilityAsync(_mediaVersion, _seekabilityVersion);
                    _loadCompletion?.TrySetResult();
                    break;
                case MpvEventId.EndFile:
                    _loaded = false;
                    _mediaActive = false;
                    PublishBuffering(false);
                    // 播放列表展开以 EndFile(redirect) 结束当前条目，随后继续加载插入的媒体。
                    // 只有确有后续条目时才保留等待；空列表必须及时结束，不能等到加载超时。
                    if (!(playerEvent.Value is 5 && playerEvent.PlaylistInsertCount > 0)
                        && _loadCompletion is not null && !_loadCompletion.Task.IsCompleted)
                        _loadCompletion.TrySetException(playerEvent.Error ?? new InvalidOperationException("媒体加载已中止。"));
                    if (playerEvent.Value is 0) MarkEnded();
                    PublishState();
                    LogPlaybackDiagnostics(force: true);
                    break;
                case MpvEventId.PropertyChange when playerEvent.Property is not null:
                    if ((_awaitingStart || _ignoreStoppedMediaEvents)
                        && playerEvent.Property is not ("pause" or "volume" or "mute" or "speed")) break;
                    // 媒体播放到结尾时 mpv 先卸载视频链，把 video-params、hwdec-current 等逐项清成 null，
                    // 然后才发 EndFile。保留最后一次已知的媒体信息与丢帧计数，直到下一次 StartFile 重置。
                    if (playerEvent.Value is null && IsMediaInfoProperty(playerEvent.Property)
                        && _properties.TryGetValue(playerEvent.Property, out var known) && known is not null)
                        break;
                    _properties[playerEvent.Property] = playerEvent.Value;
                    if (playerEvent.Property == "seekable") _seekabilityVersion++;
                    UpdateProperty(playerEvent.Property, playerEvent.Value);
                    break;
            }
        }
    }

    private static bool IsMediaInfoProperty(string property) => property is "video-params" or "video-codec"
        or "audio-codec-name" or "estimated-vf-fps" or "container-fps" or "cache-buffering-state" or "hwdec-current"
        or "hwdec-interop" or "decoder-frame-drop-count" or "frame-drop-count";

    private async Task RefreshSeekabilityAsync(long mediaVersion, long propertyVersion)
    {
        // mpv 会合并观察值，相邻两份媒体均为 true 时不保证再次发送 PropertyChange。
        // 每次加载后异步补读一次；查询不得阻塞事件线程，旧媒体或新观察事件优先。
        object? value;
        try { value = await _session.GetPropertyAsync("seekable", CancellationToken.None).ConfigureAwait(false); }
        catch (MpvException ex) when (ex.ErrorCode == -10) { value = null; }
        catch (Exception ex)
        {
            Trace.WriteLine($"[libmpv] 补读媒体定位能力未完成：{ex.GetType().Name}。");
            return;
        }
        lock (_stateGate)
        {
            if (_disposed != 0 || _terminalError is not null || !_loaded || !_mediaActive
                || _awaitingStart || _ignoreStoppedMediaEvents || mediaVersion != _mediaVersion
                || propertyVersion != _seekabilityVersion) return;
            _properties["seekable"] = value;
            PublishState();
        }
    }

    private void ClearMedia()
    {
        _properties.Clear();
        _state = _state with { PositionSeconds = 0, DurationSeconds = 0, IsSeekable = false, HasVideoTrack = false };
        _tracks = Array.Empty<TrackInfo>();
        _info = new(null, null, null, null, null, null, null);
        Publish(new TracksChanged(_tracks));
        Publish(new MediaInfoChanged(_info));
    }

    private void UpdateProperty(string property, object? value)
    {
        switch (property)
        {
            case "pause": _paused = value is true; PublishState(); break;
            case "idle-active": _idle = value is true; PublishState(); break;
            case "eof-reached":
                if (value is true) MarkEnded();
                else if (value is false && _loaded)
                {
                    _ended = false;
                    _events.ClearEnd();
                }
                PublishState(); break;
            case "time-pos" when value is not null:
                _state = _state with { PositionSeconds = Number(value) }; PublishState(); break;
            case "duration" when value is not null:
                _state = _state with { DurationSeconds = Number(value) }; PublishState(); break;
            case "seekable": PublishState(); break;
            case "volume" when value is not null:
                _state = _state with { Volume = (int)Math.Round(Number(value)) }; PublishState(); break;
            case "mute": _state = _state with { IsMuted = value is true }; PublishState(); break;
            case "speed" when value is not null:
                _state = _state with { Speed = Number(value) }; PublishState(); break;
            case "paused-for-cache": PublishBuffering(value is true && _mediaActive && !_ended); break;
            case "track-list":
                _tracks = ParseTracks(value);
                Publish(new TracksChanged(_tracks));
                var hasVideo = HasSelectedVideoTrack(value);
                if (_state.HasVideoTrack != hasVideo)
                {
                    _state = _state with { HasVideoTrack = hasVideo };
                    PublishState();
                }
                // EOF 清空整份轨道列表时保留最后媒体信息；视频仍在播放且音轨全部取消选择，
                // 则是当前媒体的音频关闭。无论 codec=null 与 track-list 的送达顺序如何，都清除旧编码。
                if (_loaded && _mediaActive && !_ended && value is object?[] nodes
                    && nodes.OfType<Dictionary<string, object?>>().Any(node =>
                        Text(node.GetValueOrDefault("type")) == "video" && node.GetValueOrDefault("selected") is true)
                    && _tracks.Any(track => track.Kind == "audio")
                    && !_tracks.Any(track => track.Kind == "audio" && track.Selected))
                {
                    _properties["audio-codec-name"] = null;
                    PublishInfo();
                }
                break;
            default:
                PublishInfo();
                break;
        }
        LogPlaybackDiagnostics(force: property is "hwdec-current" or "hwdec-interop" or "video-params"
            or "pause" or "idle-active" or "paused-for-cache" or "video-codec" or "audio-codec-name");
    }

    private void PublishInfo()
    {
        var next = BuildInfo(_properties);
        if (next != _info) { _info = next; Publish(new MediaInfoChanged(_info)); }
    }

    private void LogPlaybackDiagnostics(bool force = false)
    {
        if (!_session.IsDebugLoggingEnabled) return;
        var now = Stopwatch.GetTimestamp();
        if (!force && _lastDiagnosticTimestamp != 0 && Stopwatch.GetElapsedTime(_lastDiagnosticTimestamp, now).TotalSeconds < 5) return;
        _lastDiagnosticTimestamp = now;
        Trace.WriteLine($"[playback] position={_state.PositionSeconds:0.000}s / {_state.DurationSeconds:0.000}s; " +
            $"playing={_state.IsPlaying}; paused={_paused}; buffering={_isBuffering}; loaded={_loaded}; {_info}");
    }

    private void MarkEnded()
    {
        if (_ended) return;
        _ended = true;
        // mpv 的 time-pos 停在最后一帧的时间戳（8 秒视频约 7.97 秒），UI 向下取整会显示 00:07 / 00:08。
        // 播放已经到达结尾，进度按时长对齐；下一次加载由 StartFile 重置为 0。
        if (_state.DurationSeconds > 0)
            _state = _state with { PositionSeconds = _state.DurationSeconds };
        PublishBuffering(false);
        Trace.WriteLine("[libmpv] 播放结束 EOF。");
        Publish(new EndReached());
    }

    private void PublishState()
    {
        // seekable 是 demuxer 的实际 bool 属性，不能从时长推断。属性可能先于 FileLoaded
        // 到达，先记录再在加载完成时公开；失去媒体/故障后，迟到属性不能恢复定位能力。
        _state = _state with
        {
            IsPlaying = _loaded && !_paused && !_idle && !_ended,
            IsSeekable = _loaded && _mediaActive && !_ignoreStoppedMediaEvents
                && _properties.GetValueOrDefault("seekable") is true,
        };
        Publish(new PlaybackStateChanged(_state));
    }

    private void PublishBuffering(bool isBuffering)
    {
        if (_isBuffering == isBuffering) return;
        _isBuffering = isBuffering;
        Publish(new BufferingChanged(isBuffering));
    }

    private void Publish(PlayerEvent playerEvent) => _events.Publish(playerEvent);

    private static bool HasSelectedVideoTrack(object? value) =>
        value is object?[] nodes && nodes.OfType<Dictionary<string, object?>>().Any(track =>
            Text(track.GetValueOrDefault("type")) == "video" && track.GetValueOrDefault("selected") is true &&
            track.GetValueOrDefault("image") is not true && track.GetValueOrDefault("albumart") is not true);

    internal static IReadOnlyList<TrackInfo> ParseTracks(object? value)
    {
        if (value is not object?[] nodes) return Array.Empty<TrackInfo>();
        var result = new List<TrackInfo>();
        foreach (var node in nodes.OfType<Dictionary<string, object?>>())
        {
            var kind = Text(node.GetValueOrDefault("type"));
            if (kind is not ("audio" or "sub")) continue;
            var id = (int)Number(node.GetValueOrDefault("id"));
            var language = Text(node.GetValueOrDefault("lang"));
            var title = Text(node.GetValueOrDefault("title"));
            result.Add(new TrackInfo(id, kind, language,
                title ?? $"{(kind == "audio" ? "音轨" : "字幕")} {id}{(language is null ? "" : $" · {language}")}",
                node.GetValueOrDefault("selected") is true));
        }
        if (result.Any(track => track.Kind == "sub"))
            result.Add(new TrackInfo(0, "sub", null, "关闭字幕", !result.Any(track => track.Kind == "sub" && track.Selected)));
        return result.ToArray();
    }

    internal static InfoPanelSnapshot BuildInfo(IReadOnlyDictionary<string, object?> properties)
    {
        var video = properties.GetValueOrDefault("video-params") as Dictionary<string, object?>;
        var width = Number(video?.GetValueOrDefault("w"));
        var height = Number(video?.GetValueOrDefault("h"));
        var gamma = Text(video?.GetValueOrDefault("gamma"));
        var dynamicRange = gamma switch { "pq" => VideoDynamicRange.Pq, "hlg" => VideoDynamicRange.Hlg, null => VideoDynamicRange.Unknown, _ => VideoDynamicRange.Sdr };
        var hdr = dynamicRange switch { VideoDynamicRange.Pq => "HDR10 / PQ", VideoDynamicRange.Hlg => "HLG", VideoDynamicRange.Sdr => "SDR", _ => null };
        var fps = Number(properties.GetValueOrDefault("estimated-vf-fps"));
        if (fps <= 0) fps = Number(properties.GetValueOrDefault("container-fps"));
        // mpv 0.41 不暴露 plane-depth；硬件帧按底层像素格式识别，未知格式不猜测。
        var bits = PixelBitDepth(Text(video?.GetValueOrDefault("hw-pixelformat")) ?? Text(video?.GetValueOrDefault("pixelformat")));
        var cache = properties.GetValueOrDefault("cache-buffering-state");
        var decoder = Text(properties.GetValueOrDefault("hwdec-current"));
        var decodeMode = decoder switch
        {
            null or "" => VideoDecodeMode.Unknown,
            "no" => VideoDecodeMode.Software,
            "d3d11va" => VideoDecodeMode.D3D11,
            _ when decoder.EndsWith("-copy", StringComparison.Ordinal) => VideoDecodeMode.CopyBack,
            _ => VideoDecodeMode.OtherHardware,
        };
        var diagnostics = new VideoDecodeDiagnostics(decodeMode, decoder,
            Text(properties.GetValueOrDefault("hwdec-interop")), Text(video?.GetValueOrDefault("pixelformat")),
            Text(video?.GetValueOrDefault("hw-pixelformat")),
            Counter(properties.GetValueOrDefault("decoder-frame-drop-count")),
            Counter(properties.GetValueOrDefault("frame-drop-count")));
        return new InfoPanelSnapshot(
            Text(properties.GetValueOrDefault("video-codec")), Text(properties.GetValueOrDefault("audio-codec-name")), hdr,
            width > 0 && height > 0 ? $"{width:0} × {height:0}" : null,
            bits is not null ? $"{bits} bit" : null, fps > 0 ? $"{fps:0.###} fps" : null,
            cache is null ? null : $"缓冲 {Number(cache):0}%", diagnostics, dynamicRange);
    }

    private static string? Text(object? value) => value as string;
    private static int? PixelBitDepth(string? format) => format switch
    {
        "nv12" or "nv21" or "yuv420p" or "yuv422p" or "yuv444p" or "gbrp" or "rgb24" or "bgr24" or "rgba" or "bgra" => 8,
        "p010" or "p010le" or "p010be" or "yuv420p10" or "yuv420p10le" or "yuv420p10be" or
            "yuv422p10" or "yuv422p10le" or "yuv422p10be" or "yuv444p10" or "yuv444p10le" or "yuv444p10be" or "gbrp10" => 10,
        "p012" or "p012le" or "p012be" or "yuv420p12" or "yuv420p12le" or "yuv420p12be" or
            "yuv422p12" or "yuv422p12le" or "yuv422p12be" or "yuv444p12" or "yuv444p12le" or "yuv444p12be" or "gbrp12" => 12,
        "p016" or "p016le" or "p016be" or "yuv420p16" or "yuv420p16le" or "yuv420p16be" or
            "yuv422p16" or "yuv422p16le" or "yuv422p16be" or "yuv444p16" or "yuv444p16le" or "yuv444p16be" or "gbrp16" => 16,
        _ => null,
    };
    private static long? Counter(object? value) => value switch { long count when count >= 0 => count, int count when count >= 0 => count, _ => null };
    private static double Number(object? value) => value switch { double number => number, long integer => integer, int integer => integer, _ => 0 };
    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

    private void ThrowIfUnavailable()
    {
        ThrowIfDisposed();
        lock (_stateGate)
            if (_terminalError is not null)
                throw new InvalidOperationException("播放器已停止，请重新启动。", _terminalError);
    }

    private MemoryProbePlaybackState? CaptureMemoryProbeState()
    {
        lock (_stateGate)
        {
            // 原生停止已提交但未确认卸载时，不能把旧缓存归到停止后。
            if (_memoryProbe is not { } probe || _disposed != 0 ||
                (probe.StopPending && _terminalError is null)) return null;

            var phase = _terminalError is not null ? "error"
                : _state.IsStopped && probe.MediaGeneration > 0 ? "stopped"
                : probe.HasError ? "error"
                : _ended ? "ended"
                : _awaitingStart || (_mediaActive && !_loaded) ? "loading"
                : _isBuffering ? "buffering"
                : _state.IsPlaying ? "playing"
                : _loaded && _paused ? "paused"
                : "idle";

            var position = phase == "loading" ? 0 : _state.PositionSeconds;
            return new(phase, probe.MediaGeneration, _mediaVersion, _stopVersion,
                double.IsFinite(position) ? position : 0, _terminalError is null);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _session.EventReceived -= OnSessionEvent;
            lock (_stateGate)
            {
                _loadCompletion?.TrySetException(new ObjectDisposedException(nameof(LibMpvBackend)));
                _mediaActive = false;
                PublishBuffering(false);
            }
            _events.Complete();
        }
        try
        {
            if (_memoryProbe is not null) await _memoryProbe.DisposeAsync().ConfigureAwait(false);
        }
        finally { await _session.DisposeAsync().ConfigureAwait(false); }
    }
}
