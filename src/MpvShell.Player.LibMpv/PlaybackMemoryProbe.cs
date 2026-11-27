using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace MpvShell.Player.LibMpv;

internal sealed class PlaybackMemoryProbe(TimeSpan interval) : IAsyncDisposable
{
    private readonly object _lifecycle = new();
    private readonly CancellationTokenSource _cancellation = new();
    private Task? _samplingTask;
    private Task? _disposeTask;
    private bool _cacheQueryTimedOut;

    // 在后端状态锁下维护。一次打开媒体只增加一代，与原生播放列表条目无关。
    internal long MediaGeneration { get; private set; }
    internal bool HasError { get; set; }
    internal bool StopPending { get; set; }

    internal static PlaybackMemoryProbe? Create() =>
        ParseIntervalSeconds(Environment.GetEnvironmentVariable("MPVSHELL_MEMORY_PROBE_INTERVAL_SECONDS")) is int seconds
            ? new(TimeSpan.FromSeconds(seconds)) : null;

    internal static int? ParseIntervalSeconds(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= 60
            ? seconds : null;

    internal void BeginMedia()
    {
        MediaGeneration++;
        HasError = false;
    }

    internal void Start(MpvPlayerSession session, Func<MemoryProbePlaybackState?> captureState)
    {
        lock (_lifecycle)
        {
            if (_disposeTask is not null || _samplingTask is not null) return;
            _samplingTask = Task.Run(() => RunAsync(session, captureState, _cancellation.Token));
        }
    }

    private async Task RunAsync(MpvPlayerSession session, Func<MemoryProbePlaybackState?> captureState, CancellationToken token)
    {
        using var timer = new PeriodicTimer(interval);
        var clock = Stopwatch.StartNew();
        try
        {
            using var process = Process.GetCurrentProcess();
            do
            {
                if (captureState() is not { } before) continue;
                var cache = before.CanQueryCache
                    ? await QueryCacheAsync(session, token).ConfigureAwait(false)
                    : MemoryProbeCache.Unavailable;
                token.ThrowIfCancellationRequested();

                process.Refresh();
                var privateBytes = process.PrivateMemorySize64;
                var workingSetBytes = process.WorkingSet64;
                var gc = GC.GetGCMemoryInfo();
                var managedEstimate = GC.GetTotalMemory(forceFullCollection: false);
                if (captureState() is not { } after || before.Phase != after.Phase ||
                    before.MediaVersion != after.MediaVersion || before.StopVersion != after.StopVersion) continue;

                var sample = new MemoryProbeSample(process.Id, clock.Elapsed.TotalSeconds, after.Phase,
                    after.MediaGeneration, after.MediaVersion, after.PositionSeconds, cache.TotalBytes, cache.ForwardBytes, cache.Status,
                    gc.HeapSizeBytes, gc.TotalCommittedBytes, managedEstimate, gc.Index, privateBytes, workingSetBytes);
                Trace.WriteLine("[memory-probe] " + JsonSerializer.Serialize(sample));
            } while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Win32Exception) { } // 读取进程计数失败时停止采样，避免诊断影响播放。
    }

    private async Task<MemoryProbeCache> QueryCacheAsync(MpvPlayerSession session, CancellationToken token)
    {
        if (_cacheQueryTimedOut) return MemoryProbeCache.Error;
        try
        {
            var value = await session.GetPropertyAsync("demuxer-cache-state", token).ConfigureAwait(false);
            return MemoryProbeCache.FromNode(value);
        }
        catch (MpvException error) when (error.ErrorCode == -10) { return MemoryProbeCache.Unavailable; }
        catch (TimeoutException)
        {
            // 原生请求可能仍排队，只继续读进程计数，避免提交第二个请求。
            _cacheQueryTimedOut = true;
            return MemoryProbeCache.Error;
        }
        catch (Exception error) when (error is MpvException or InvalidOperationException) { return MemoryProbeCache.Error; }
    }

    public ValueTask DisposeAsync()
    {
        lock (_lifecycle) return new(_disposeTask ??= DisposeCoreAsync());
    }

    private async Task DisposeCoreAsync()
    {
        _cancellation.Cancel();
        try
        {
            if (_samplingTask is not null) await _samplingTask.ConfigureAwait(false);
        }
        finally { _cancellation.Dispose(); }
    }
}

internal readonly record struct MemoryProbePlaybackState(string Phase, long MediaGeneration, long MediaVersion,
    long StopVersion, double PositionSeconds, bool CanQueryCache);

internal readonly record struct MemoryProbeCache(string Status, long? TotalBytes, long? ForwardBytes)
{
    internal static MemoryProbeCache Unavailable => new("unavailable", null, null);
    internal static MemoryProbeCache Error => new("error", null, null);

    internal static MemoryProbeCache FromNode(object? value)
    {
        if (value is null) return Unavailable;
        if (value is IReadOnlyDictionary<string, object?> fields &&
            fields.TryGetValue("total-bytes", out var total) && total is long totalBytes && totalBytes >= 0 &&
            fields.TryGetValue("fw-bytes", out var forward) && forward is long forwardBytes && forwardBytes >= 0)
            return new("available", totalBytes, forwardBytes);
        return Error;
    }
}

internal sealed record MemoryProbeSample(int ProcessId, double ElapsedSeconds, string Phase, long MediaGeneration, long MediaVersion,
    double PositionSeconds, long? CacheTotalBytes, long? CacheForwardBytes, string CacheStatus,
    long ManagedHeapSizeBytes, long ManagedCommittedBytes, long ManagedEstimatedBytes, long GcIndex,
    long PrivateBytes, long WorkingSetBytes);
