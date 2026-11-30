using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.LibMpv.Native;

namespace MpvShell.Player.LibMpv;

/// <summary>一份 mpv core 的明确所有权对象；普通 Client API 只在事件/命令线程执行。</summary>
public sealed partial class MpvPlayerSession : IMpvPlayerSession
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly string[] ObservedProperties =
    [
        "pause", "time-pos", "duration", "seekable", "volume", "mute", "speed", "idle-active", "eof-reached",
        "paused-for-cache", "track-list", "video-params", "video-codec", "audio-codec-name",
        "estimated-vf-fps", "container-fps", "cache-buffering-state", "hwdec-current",
        "hwdec-interop", "decoder-frame-drop-count", "frame-drop-count",
    ];

    private readonly object _lifecycle = new();
    private readonly SemaphoreSlim _videoOutputGate = new(1, 1);
    private readonly AutoResetEvent _eventSignal = new(false);
    private readonly ConcurrentQueue<Action<nint>> _commands = new();
    private readonly ConcurrentDictionary<ulong, TaskCompletionSource<object?>> _pending = new();
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly MpvWakeupCallback _wakeupCallback;
    private readonly IReadOnlyDictionary<string, string>? _testOptions;
    private readonly string _logLevel;
    private readonly TimeSpan _requestTimeout;
    private TaskCompletionSource? _renderReleased;
    private Task? _disposeTask;
    private nint _handle;
    private long _nextRequestId;
    private bool _started;
    private bool _disposing;
    private bool _faulted;
    private volatile bool _stop;

    internal event Action<SessionEvent>? EventReceived;

    public MpvPlayerSession() : this(null, NormalizeLogLevel(Environment.GetEnvironmentVariable("MPVSHELL_LOG_LEVEL"))) { }

    internal bool IsDebugLoggingEnabled => _logLevel is "v" or "debug" or "trace";

    internal static string NormalizeLogLevel(string? requestedLevel) => requestedLevel?.Trim().ToLowerInvariant() switch
    {
        "no" => "no", "fatal" => "fatal", "error" => "error", "warn" or "warning" => "warn",
        "info" => "info", "v" or "verbose" => "v", "debug" => "debug", "trace" => "trace",
        _ => "error",
    };

    internal MpvPlayerSession(IReadOnlyDictionary<string, string>? testOptions, string logLevel = "error", TimeSpan? requestTimeout = null)
    {
        _testOptions = testOptions;
        _logLevel = NormalizeLogLevel(logLevel);
        _requestTimeout = requestTimeout ?? RequestTimeout;
        if (_requestTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        _wakeupCallback = _ =>
        {
            // 回调不解析事件、不调用 Client API，不允许托管异常越过 C ABI。
            try { _eventSignal.Set(); }
            catch (ObjectDisposedException) { }
        };
    }

    public ValueTask InitializeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (!_started)
            {
                _started = true;
                new Thread(Run) { IsBackground = true, Name = "MpvShell.LibMpv" }.Start();
            }
        }
        return new ValueTask(_ready.Task.WaitAsync(RequestTimeout, cancellationToken));
    }

    /// <summary>必须由已激活 OpenGL 上下文的渲染线程调用；同一 core 同时只允许一个渲染上下文。</summary>
    public MpvRenderContext CreateRenderContext(Func<string, nint> getProcAddress, Action updateCallback)
    {
        ArgumentNullException.ThrowIfNull(getProcAddress);
        ArgumentNullException.ThrowIfNull(updateCallback);
        nint handle;
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (!_ready.Task.IsCompletedSuccessfully || _faulted)
                throw new InvalidOperationException("必须先初始化 mpv 会话。");
            if (_renderReleased is not null)
                throw new InvalidOperationException("同一 mpv 会话不能同时创建两个渲染上下文。");
            _renderReleased = new(TaskCreationOptions.RunContinuationsAsynchronously);
            handle = _handle;
        }

        // 这里不持有 Client API 线程需要的锁。渲染上下文归还租约前，DisposeAsync 不销毁 core。
        try { return new MpvRenderContext(handle, getProcAddress, updateCallback, ReleaseRenderContext, FailRenderContext); }
        catch { ReleaseRenderContext(); throw; }
    }

    private void ReleaseRenderContext()
    {
        lock (_lifecycle)
        {
            if (_renderReleased?.Task.IsFaulted is true) return;
            _renderReleased?.TrySetResult();
            _renderReleased = null;
        }
    }

    private void FailRenderContext(Exception error)
    {
        lock (_lifecycle)
        {
            _faulted = true;
            _renderReleased?.TrySetException(error);
        }
        Trace.WriteLine($"[libmpv] 渲染资源释放失败，保留 core 至进程结束：{error.Message}");
    }

    internal Task<object?> CommandAsync(string[] arguments, CancellationToken cancellationToken, Action? onSubmitted = null,
        bool completeAfterSubmission = false) =>
        MutatePlaybackAsync(() => CommandCoreAsync(arguments, cancellationToken, onSubmitted, completeAfterSubmission), cancellationToken);

    private Task<object?> CommandCoreAsync(string[] arguments, CancellationToken cancellationToken, Action? onSubmitted = null,
        bool completeAfterSubmission = false) =>
        RequestAsync((handle, id) =>
        {
            using var utf8 = new Utf8Arguments(arguments);
            return MpvNative.CommandAsync(handle, id, utf8.Pointer);
        }, cancellationToken, onSubmitted, completeAfterSubmission);

    internal Task<object?> GetPropertyAsync(string name, CancellationToken cancellationToken) =>
        RequestAsync((handle, id) => MpvNative.GetPropertyAsync(handle, id, name, MpvFormat.Node), cancellationToken);

    internal async Task SetFileSubtitleDelayAsync(long entryId, double seconds, CancellationToken cancellationToken)
    {
        if (await GetPropertyAsync("playlist-playing-pos", cancellationToken).ConfigureAwait(false) is not long index || index < 0)
            throw new OperationCanceledException("字幕所属的媒体已结束。");
        // mpv 执行 set 时才展开属性名。恢复租约或事件排队期间若自动换片，两个条件不再同时满足，
        // 空属性名会拒绝本次写入；本片的有效设置由 mpv 重绘并在卸载后还原。
        var option = FormattableString.Invariant($$$"""${?playlist/{{{index}}}/id=={{{entryId}}}:${?playlist/{{{index}}}/playing:file-local-options/sub-delay}}""");
        try
        {
            await CommandAsync(["expand-properties", "set", option, seconds.ToString("R", CultureInfo.InvariantCulture)],
                cancellationToken, completeAfterSubmission: true).ConfigureAwait(false);
        }
        catch (MpvException error) when (error.ErrorCode == -12) // MPV_ERROR_COMMAND
        {
            if (await GetPlayingEntryIdAsync(CancellationToken.None).ConfigureAwait(false) != entryId)
                throw new OperationCanceledException("媒体已切换，取消调整字幕时间。", error);
            throw;
        }
    }

    internal Task<object?> SetPropertyAsync(string name, object value, CancellationToken cancellationToken) =>
        MutatePlaybackAsync(() => SetPropertyCoreAsync(name, value, cancellationToken), cancellationToken,
            allowAfterRenderingFailure: name is "volume" or "mute" || name == "pause" && value is true);

    private Task<object?> SetPropertyCoreAsync(string name, object value, CancellationToken cancellationToken) =>
        RequestAsync((handle, id) => SetProperty(handle, id, name, value), cancellationToken);

    /// <summary>在加载媒体前禁用已知故障设备的 HEVC 硬解；保留其他编码的原有硬解策略。</summary>
    public async ValueTask DisableHevcHardwareDecodingAsync(CancellationToken cancellationToken)
    {
        await _videoOutputGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var value = await GetPropertyAsync("options/hwdec-codecs", cancellationToken).ConfigureAwait(false) as string
                ?? throw new InvalidOperationException("无法读取硬件解码编码列表。");
            // v0.41.0 的 hwdec-codecs 是逗号分隔字符串，不是 change-list 支持的列表选项。
            var codecs = value.Split(',', StringSplitOptions.RemoveEmptyEntries);
            if (!codecs.Contains("hevc", StringComparer.Ordinal) && !codecs.Contains("all", StringComparer.Ordinal)) return;
            if (codecs.Contains("all", StringComparer.Ordinal))
                codecs = ["h264", "vc1", "vp8", "vp9", "av1", "prores"];
            // 与色彩配置一样由渲染器生命周期串行化；重建方持有播放租约，不能再次等待播放修改锁。
            await SetPropertyCoreAsync("options/hwdec-codecs", string.Join(',', codecs.Where(codec => codec != "hevc")), cancellationToken)
                .ConfigureAwait(false);
            Trace.WriteLine("[libmpv] 旧 Intel 设备兼容策略：HEVC 使用软件解码，其余编码保留 D3D11 硬解。");
        }
        finally { _videoOutputGate.Release(); }
    }

    /// <summary>调用方先暂停呈现，再异步设置色彩目标；全部普通 C API 仍由事件/命令线程执行。</summary>
    public async ValueTask ConfigureVideoOutputAsync(MpvVideoOutputMode mode, double peakLuminance, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (!double.IsFinite(peakLuminance) || peakLuminance <= 0)
            throw new ArgumentOutOfRangeException(nameof(peakLuminance), "目标峰值亮度必须为有限正数。");
        await _videoOutputGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var hdr = mode == MpvVideoOutputMode.Hdr10;
            // 图形恢复期间持有播放修改锁；色彩配置由渲染器生命周期锁与本方法的锁串行化。
            await SetPropertyCoreAsync("options/target-prim", hdr ? "bt.2020" : "bt.709", cancellationToken).ConfigureAwait(false);
            await SetPropertyCoreAsync("options/target-trc", hdr ? "pq" : "srgb", cancellationToken).ConfigureAwait(false);
            // 上游 target-peak 是带 auto 枚举项的整数选项，不接受 MPV_FORMAT_DOUBLE。
            var peak = hdr ? (int)Math.Round(Math.Clamp(peakLuminance, 203, 10000)) : 203;
            await SetPropertyCoreAsync("options/target-peak", peak.ToString(CultureInfo.InvariantCulture), cancellationToken).ConfigureAwait(false);
            await SetPropertyCoreAsync("options/tone-mapping", "mobius", cancellationToken).ConfigureAwait(false);
            // GLES 3.0 不保证 compute shader；使用片源峰值元数据，避免依赖峰值检测计算着色器。
            await SetPropertyCoreAsync("options/hdr-compute-peak", "no", cancellationToken).ConfigureAwait(false);
        }
        finally { _videoOutputGate.Release(); }
    }

    private static unsafe int SetProperty(nint handle, ulong id, string name, object value)
    {
        switch (value)
        {
            case bool flag:
                var nativeFlag = flag ? 1 : 0;
                return MpvNative.SetPropertyAsync(handle, id, name, MpvFormat.Flag, (nint)(&nativeFlag));
            case int integer:
                long nativeInteger = integer;
                return MpvNative.SetPropertyAsync(handle, id, name, MpvFormat.Int64, (nint)(&nativeInteger));
            case double number:
                return MpvNative.SetPropertyAsync(handle, id, name, MpvFormat.Double, (nint)(&number));
            case string text:
                var utf8 = Marshal.StringToCoTaskMemUTF8(text);
                try { return MpvNative.SetPropertyAsync(handle, id, name, MpvFormat.String, (nint)(&utf8)); }
                finally { Marshal.FreeCoTaskMem(utf8); }
            default:
                throw new ArgumentException("不支持的属性值类型。", nameof(value));
        }
    }

    private async Task<object?> RequestAsync(Func<nint, ulong, int> send, CancellationToken cancellationToken, Action? onSubmitted = null,
        bool completeAfterSubmission = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = (ulong)Interlocked.Increment(ref _nextRequestId);
        var completion = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var submissionGate = new object();
        var submitted = false;
        // stop 的调用者可取消等待，但原生已受理后仍须保留内部回复/卸载确认。
        // 同一锁明确裁定取消与原生 send 的先后；恢复租约或事件线程排队期间仍可撤销。
        using var registration = completeAfterSubmission ? cancellationToken.Register(() =>
        {
            lock (submissionGate)
                if (!submitted) completion.TrySetCanceled(cancellationToken);
        }) : default;
        lock (_lifecycle)
        {
            ObjectDisposedException.ThrowIf(_disposing, this);
            if (!_ready.Task.IsCompletedSuccessfully || _stopped.Task.IsCompleted || _faulted)
                throw new InvalidOperationException("mpv 会话尚未初始化或已经停止。");
            _pending[id] = completion;
            _commands.Enqueue(handle =>
            {
                // 排队期间取消的操作无需再进入 mpv；已提交的操作仍允许自然完成。
                lock (submissionGate)
                {
                    if (!_pending.ContainsKey(id) || completion.Task.IsCanceled) return;
                    try
                    {
                        MpvNative.Check(send(handle, id), "播放器请求");
                        submitted = true;
                        // 仅在原生入口接受请求后通知；仍在事件线程，先于该请求引起的事件派发。
                        // 取消等待不撤销已提交请求，因此此通知不能依赖等待者是否仍存在。
                        onSubmitted?.Invoke();
                    }
                    catch (Exception ex) { completion.TrySetException(ex); }
                }
            });
            _eventSignal.Set();
        }

        try { return await completion.Task.WaitAsync(_requestTimeout,
            completeAfterSubmission ? CancellationToken.None : cancellationToken).ConfigureAwait(false); }
        catch (TimeoutException ex) { throw new TimeoutException("播放器请求超时，请检查媒体或重新加载。", ex); }
        finally { _pending.TryRemove(id, out _); }
    }

    private void Run()
    {
        nint handle = 0;
        try
        {
            handle = MpvNative.Create();
            if (handle == 0)
                throw new InvalidOperationException("无法创建 libmpv 播放会话。");

            MpvNative.Check(MpvNative.RequestLogMessages(handle, _logLevel), "订阅播放器日志");
            Trace.WriteLine($"[libmpv] 日志订阅等级：{_logLevel}。");

            foreach (var (name, value) in InitializationOptions())
            {
                if (IsDebugLoggingEnabled) Trace.WriteLine($"[libmpv/options] {name}={value}");
                var result = MpvNative.SetOptionString(handle, name, value);
                // 锁定产物编译时禁用 Lua/JavaScript；相应脚本选项可能不存在。
                if (result == -5 && name is "load-scripts" or "osc" or "ytdl") continue;
                MpvNative.Check(result, $"设置播放器选项 {name}");
            }

            MpvNative.Check(MpvNative.Initialize(handle), "初始化 libmpv");
            MpvNative.SetWakeupCallback(handle, Marshal.GetFunctionPointerForDelegate(_wakeupCallback), 0);
            ulong observation = 1;
            foreach (var property in ObservedProperties)
                MpvNative.Check(MpvNative.ObserveProperty(handle, observation++, property, MpvFormat.Node), $"观察属性 {property}");

            lock (_lifecycle) { _handle = handle; }
            Trace.WriteLine("[libmpv] 会话初始化完成，Client API 2.5，Render API 路线。");
            _ready.TrySetResult();

            while (!_stop)
            {
                // 对请求和事件轮流设置批量上限，避免连续输入饿死事件回复。
                for (var count = 0; count < 64 && _commands.TryDequeue(out var command); count++)
                    command(handle);

                var exhausted = false;
                for (var count = 0; count < 256 && !_stop; count++)
                {
                    var nativeEvent = Marshal.PtrToStructure<MpvEvent>(MpvNative.WaitEvent(handle, 0));
                    if (nativeEvent.Id == MpvEventId.None) { exhausted = true; break; }
                    try { Dispatch(nativeEvent); }
                    catch (Exception ex)
                    {
                        lock (_lifecycle) _faulted = true;
                        // 退出事件线程前尽力暂停 core，避免等待渲染资源归还期间继续播放音频。
                        TryPauseAfterFailure(handle);
                        _stop = true;
                        Publish(new SessionEvent(MpvEventId.Shutdown, Error: ex, ErrorKind: PlayerErrorKind.EventStream));
                    }
                }

                if (!_stop && exhausted && _commands.IsEmpty)
                    _eventSignal.WaitOne();
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[libmpv] 会话初始化或事件处理失败：{ex}");
            lock (_lifecycle) _faulted = true;
            var kind = _ready.Task.IsCompletedSuccessfully ? PlayerErrorKind.Session : PlayerErrorKind.Initialization;
            if (kind == PlayerErrorKind.Session) TryPauseAfterFailure(handle);
            _ready.TrySetException(ex);
            Publish(new SessionEvent(MpvEventId.Shutdown, Error: ex, ErrorKind: kind));
        }
        finally
        {
            foreach (var pending in _pending.Values)
                pending.TrySetException(new ObjectDisposedException(nameof(MpvPlayerSession), "播放器会话已关闭。"));
            Task renderReleased;
            lock (_lifecycle) renderReleased = _renderReleased?.Task ?? Task.CompletedTask;
            // 异常退出也遵守 context → core 的释放顺序。此处不持有任何原生锁；
            // 渲染线程从不等待本线程，仍可独立调用 Render API 完成释放。
            var canDestroy = true;
            try { renderReleased.GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                // context 未能释放时不能销毁仍被它使用的 core；调用方会收到明确错误。
                canDestroy = false;
                _stopped.TrySetException(ex);
            }
            if (handle != 0 && canDestroy)
            {
                MpvNative.SetWakeupCallback(handle, 0, 0);
                MpvNative.TerminateDestroy(handle);
            }
            GC.KeepAlive(_wakeupCallback);
            if (canDestroy)
            {
                lock (_lifecycle) _handle = 0;
                Trace.WriteLine("[libmpv] 会话已销毁。");
            }
            _stopped.TrySetResult();
        }
    }

    private static void TryPauseAfterFailure(nint handle)
    {
        try { MpvNative.Check(SetProperty(handle, 0, "pause", true), "会话失败后暂停"); }
        catch (Exception pauseError) { Trace.WriteLine($"[libmpv] 会话失败后暂停未完成：{pauseError.Message}"); }
    }

    private IEnumerable<KeyValuePair<string, string>> InitializationOptions()
    {
        var options = new Dictionary<string, string>
        {
            ["config"] = "no", ["load-scripts"] = "no", ["osc"] = "no", ["ytdl"] = "no",
            ["input-default-bindings"] = "no", ["input-vo-keyboard"] = "no", ["terminal"] = "no",
            ["vo"] = "libmpv", ["idle"] = "yes", ["osd-level"] = "0",
            // 固定使用 ANGLE 的 D3D11 解码纹理互操作；不支持时由 mpv 回退软件解码，禁止 copy-back。
            ["hwdec"] = "d3d11va", ["gpu-hwdec-interop"] = "d3d11-egl", ["hwdec-software-fallback"] = "3",
            ["target-prim"] = "bt.709", ["target-trc"] = "srgb", ["target-peak"] = "203",
            ["tone-mapping"] = "mobius", ["hdr-compute-peak"] = "no",
            ["network-timeout"] = "10", ["video-timing-offset"] = "0",
            // MPEG-TS 等无关键帧索引的容器，底层 seek 落在 GOP 中间。锁定 libmpv 的
            // mpv-demux-seek-skip-to-keyframe 补丁让视频流从落点之后的第一个关键帧起读，
            // 解码器不再收到无法参考的前导帧；demuxer offset 预留一个 GOP 的回退窗口，
            // 使该关键帧落在目标之前，hr-seek 仍能精确到达目标帧（含恢复重建后的原暂停帧）。
            ["demuxer-skip-to-keyframe"] = "yes",
            ["hr-seek-demuxer-offset"] = "1",
        };
        if (_testOptions is not null)
            foreach (var option in _testOptions) options[option.Key] = option.Value;
        return options;
    }

    private void Dispatch(MpvEvent nativeEvent)
    {
        if (nativeEvent.Id == MpvEventId.Shutdown)
        {
            lock (_lifecycle) _faulted = true;
            _stop = true;
            Publish(new SessionEvent(MpvEventId.Shutdown, ErrorKind: PlayerErrorKind.Session));
            return;
        }
        if (nativeEvent.Id is MpvEventId.CommandReply or MpvEventId.GetPropertyReply or MpvEventId.SetPropertyReply)
        {
            // loadfile 的命令回复携带新条目的原生 playlist_entry_id；归属信息先于请求等待发布，
            // 即使调用方已取消等待（等待表已移除）也要让订阅者拿到它。
            if (nativeEvent.Id == MpvEventId.CommandReply && nativeEvent.Error >= 0 && nativeEvent.Data != 0)
            {
                var command = Marshal.PtrToStructure<MpvEventCommand>(nativeEvent.Data);
                if (MpvNodeReader.Read(command.Result) is Dictionary<string, object?> result
                    && result.TryGetValue("playlist_entry_id", out var entry) && entry is long entryId)
                    Publish(new SessionEvent(nativeEvent.Id, PlaylistEntryId: entryId));
            }
            if (!_pending.TryGetValue(nativeEvent.ReplyUserData, out var pending)) return;
            if (nativeEvent.Error < 0)
                pending.TrySetException(new MpvException("播放器请求", nativeEvent.Error));
            else
                pending.TrySetResult(nativeEvent.Id == MpvEventId.GetPropertyReply
                    ? MpvNodeReader.ReadProperty(Marshal.PtrToStructure<MpvEventProperty>(nativeEvent.Data)) : null);
            return;
        }

        if (nativeEvent.Id == MpvEventId.PropertyChange)
        {
            var property = Marshal.PtrToStructure<MpvEventProperty>(nativeEvent.Data);
            Publish(new SessionEvent(nativeEvent.Id, Marshal.PtrToStringUTF8(property.Name), MpvNodeReader.ReadProperty(property)));
        }
        else if (nativeEvent.Id == MpvEventId.EndFile)
        {
            var end = Marshal.PtrToStructure<MpvEndFile>(nativeEvent.Data);
            Publish(new SessionEvent(nativeEvent.Id, Value: end.Reason,
                Error: end.Reason == 4 ? new MpvException("加载或播放媒体", end.Error) : null,
                PlaylistInsertCount: end.PlaylistInsertCount, PlaylistEntryId: end.PlaylistEntryId));
        }
        else if (nativeEvent.Id == MpvEventId.LogMessage)
        {
            // mpv_event_log_message 的前三个字段为 UTF-8 prefix / level / text。
            var prefix = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(nativeEvent.Data)) ?? "unknown";
            var level = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(nativeEvent.Data, IntPtr.Size)) ?? "unknown";
            var message = Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(nativeEvent.Data, 2 * IntPtr.Size)) ?? "";
            Trace.WriteLine(FormatLogMessage(prefix, level, message));
        }
        else if (nativeEvent.Id == MpvEventId.QueueOverflow)
        {
            // 已丢失的状态不能继续驱动播放按钮；等待重新加载期间暂停实际音视频。
            TryPauseAfterFailure(_handle);
            Publish(new SessionEvent(nativeEvent.Id, Error: new InvalidOperationException("播放器事件队列溢出，请重新加载媒体。")));
        }
        else if (nativeEvent.Id == MpvEventId.StartFile)
        {
            var start = Marshal.PtrToStructure<MpvEventStartFile>(nativeEvent.Data);
            Publish(new SessionEvent(nativeEvent.Id, PlaylistEntryId: start.PlaylistEntryId));
        }
        else
            Publish(new SessionEvent(nativeEvent.Id));
    }

    internal static string FormatLogMessage(string prefix, string level, string message) =>
        $"[libmpv/{prefix}/{level}] " + Regex.Replace(message.TrimEnd('\r', '\n'), @"https?://[^\s]+", "[媒体地址]", RegexOptions.IgnoreCase);

    private void Publish(SessionEvent playerEvent)
    {
        // 订阅者错误不能破坏原生资源释放顺序，也不能结束事件队列的排空。
        try { EventReceived?.Invoke(playerEvent); }
        catch (Exception ex) { Trace.WriteLine($"播放器事件订阅处理失败：{ex.GetType().Name}"); }
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifecycle)
        {
            if (_disposeTask is not null) return new ValueTask(_disposeTask);
            _disposing = true;
            _disposeTask = DisposeCoreAsync(_renderReleased?.Task ?? Task.CompletedTask);
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync(Task renderReleased)
    {
        // 异步等待渲染线程先释放上下文；该等待不占据事件线程，也不持有原生锁。
        await renderReleased.ConfigureAwait(false);
        _stop = true;
        _eventSignal.Set();
        if (_started)
            await _stopped.Task.ConfigureAwait(false);
        else
            _ready.TrySetException(new ObjectDisposedException(nameof(MpvPlayerSession)));
        _eventSignal.Dispose();
    }
}

internal sealed record SessionEvent(MpvEventId Id, string? Property = null, object? Value = null,
    Exception? Error = null, int PlaylistInsertCount = 0, PlayerErrorKind? ErrorKind = null,
    long? PlaylistEntryId = null);
