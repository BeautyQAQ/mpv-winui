using System.Diagnostics;
using System.Security;
using System.Text.Json;

namespace MpvShell.App.Services;

public sealed class RecentUrlStore
{
    private const int MaximumItems = 10;
    private const int MaximumSourceLength = 32768;
    private readonly IRecentUrlStorage? _storage;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile RecentMediaEntry[] _entries = [];
    private bool _initialized;
    private bool _hasUnsavedChanges;

    // 无参实例用于纯内存场景；生产实例显式传入用户目录中的持久化服务。
    public RecentUrlStore() { }

    public RecentUrlStore(IRecentUrlStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
    }

    public IReadOnlyList<string> Items => Array.AsReadOnly(_entries.Select(entry => entry.Source).ToArray());
    internal IReadOnlyList<RecentMediaEntry> Entries => Array.AsReadOnly(_entries);

    public string? PersistenceError { get; private set; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await InitializeCoreAsync(cancellationToken).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    public Task AddAsync(string url, CancellationToken cancellationToken = default) =>
        RecordOpenAsync(url, resetPosition: false, cancellationToken);

    internal async Task RecordOpenAsync(string url, bool resetPosition, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsValidSource(url)) return;

            var existing = resetPosition ? null : _entries.FirstOrDefault(entry => entry.Source == url);
            _entries = _entries.Where(entry => entry.Source != url).Prepend(existing ?? new RecentMediaEntry(url))
                .Take(MaximumItems).ToArray();
            await PersistCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<double?> GetResumePositionAsync(string source, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return _entries.FirstOrDefault(entry => entry.Source == source)?.PositionSeconds;
        }
        finally { _gate.Release(); }
    }

    public async Task SaveResumePositionAsync(string source, double? position, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            // 进度更新不创建或提升历史条目；清空或被挤出后的迟到写入也不会复活它。
            var index = Array.FindIndex(_entries, entry => entry.Source == source);
            if (index < 0 || !RecentMediaEntry.CanStorePosition(source, position))
                return;
            if (_entries[index].PositionSeconds == position && !_hasUnsavedChanges) return;

            var updated = (RecentMediaEntry[])_entries.Clone();
            updated[index] = updated[index] with { PositionSeconds = position };
            _entries = updated;
            await PersistCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task RemoveAsync(string source, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = _entries.Where(entry => entry.Source != source).ToArray();
            if (remaining.Length == _entries.Length && !_hasUnsavedChanges) return;

            _entries = remaining;
            await PersistCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task ClearAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await InitializeCoreAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            _entries = [];
            await PersistCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        if (_initialized) return;

        try
        {
            if (_storage is not null)
            {
                var loaded = await _storage.ReadAsync(cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                _entries = loaded.Where(entry => IsValidSource(entry.Source))
                    .DistinctBy(entry => entry.Source, StringComparer.Ordinal).Take(MaximumItems)
                    .Select(entry => entry.PositionSeconds is double seconds && !RecentMediaEntry.CanStorePosition(entry.Source, seconds)
                        ? entry with { PositionSeconds = null } : entry)
                    .ToArray();
            }
            PersistenceError = null;
            _initialized = true;
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            ReportPersistenceFailure("无法读取最近打开记录，本次仍可正常打开媒体。", exception);
            _initialized = true;
        }
    }

    private async Task PersistCoreAsync(CancellationToken cancellationToken)
    {
        _hasUnsavedChanges = true;
        try
        {
            if (_storage is not null)
                await _storage.WriteAsync(_entries, cancellationToken).ConfigureAwait(false);
            _hasUnsavedChanges = false;
            PersistenceError = null;
        }
        catch (Exception exception) when (IsPersistenceFailure(exception))
        {
            ReportPersistenceFailure("最近打开记录未能保存，重启后可能恢复此前记录。", exception);
        }
    }

    private void ReportPersistenceFailure(string message, Exception exception)
    {
        PersistenceError = message;
        // 异常消息可能含路径、地址或原始 JSON，只记录异常类型。
        Trace.WriteLine($"[最近打开] {message} 错误类型：{exception.GetType().Name}");
    }

    private static bool IsPersistenceFailure(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or SecurityException or JsonException or InvalidDataException;

    private static bool IsValidSource(string? source)
    {
        if (string.IsNullOrWhiteSpace(source) || source.Length > MaximumSourceLength || source.IndexOf('\0') >= 0) return false;
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host))
            return true;

        // 历史条目无需当前存在；真正打开时仍由播放后端校验媒体。
        return Path.IsPathFullyQualified(source) && source.IndexOfAny(Path.GetInvalidPathChars()) < 0;
    }
}
