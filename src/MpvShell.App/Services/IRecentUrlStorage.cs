namespace MpvShell.App.Services;

public sealed record RecentMediaEntry(string Source, double? PositionSeconds = null)
{
    internal static bool CanStorePosition(string source, double? seconds) =>
        Path.IsPathFullyQualified(source) && (seconds is null || (seconds > 0 && double.IsFinite(seconds.Value)));
}

public interface IRecentUrlStorage
{
    Task<IReadOnlyList<RecentMediaEntry>> ReadAsync(CancellationToken cancellationToken);

    Task WriteAsync(IReadOnlyList<RecentMediaEntry> items, CancellationToken cancellationToken);
}
