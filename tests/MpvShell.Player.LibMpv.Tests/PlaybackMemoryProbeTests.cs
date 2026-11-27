using System.Text.Json;
using FluentAssertions;

namespace MpvShell.Player.LibMpv.Tests;

public sealed class PlaybackMemoryProbeTests
{
    [Theory]
    [InlineData("1", 1)]
    [InlineData("60", 60)]
    [InlineData(" +30 ", 30)]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("0", null)]
    [InlineData("61", null)]
    [InlineData("-1", null)]
    [InlineData("1.5", null)]
    public void Interval_should_only_enable_supported_integer_seconds(string? input, int? expected) =>
        PlaybackMemoryProbe.ParseIntervalSeconds(input).Should().Be(expected);

    [Fact]
    public void Cache_should_distinguish_zero_bytes_from_unavailable_and_invalid_nodes()
    {
        MemoryProbeCache.FromNode(new Dictionary<string, object?> { ["total-bytes"] = 0L, ["fw-bytes"] = 0L })
            .Should().Be(new MemoryProbeCache("available", 0, 0));
        MemoryProbeCache.FromNode(null).Should().Be(MemoryProbeCache.Unavailable);
        MemoryProbeCache.FromNode(new Dictionary<string, object?> { ["total-bytes"] = 1_024L })
            .Should().Be(MemoryProbeCache.Error);
        MemoryProbeCache.FromNode(new Dictionary<string, object?> { ["total-bytes"] = 1_024L, ["fw-bytes"] = -1L })
            .Should().Be(MemoryProbeCache.Error);
    }

    [Fact]
    public void Sample_should_serialize_only_the_numeric_metrics_and_known_state_fields()
    {
        var cache = MemoryProbeCache.FromNode(new Dictionary<string, object?>
        {
            ["total-bytes"] = 1_024L,
            ["fw-bytes"] = 512L,
            ["path"] = "https://example.invalid/media?token=test",
        });
        var sample = new MemoryProbeSample(42, 10.25, "playing", 1, 2, 9.5, cache.TotalBytes, cache.ForwardBytes,
            cache.Status, 4_096, 8_192, 6_144, 3, 65_536, 32_768);

        using var json = JsonSerializer.SerializeToDocument(sample);
        var root = json.RootElement;
        root.EnumerateObject().Select(property => property.Name).Should().Equal(
            "ProcessId", "ElapsedSeconds", "Phase", "MediaGeneration", "MediaVersion", "PositionSeconds", "CacheTotalBytes",
            "CacheForwardBytes", "CacheStatus", "ManagedHeapSizeBytes", "ManagedCommittedBytes",
            "ManagedEstimatedBytes", "GcIndex", "PrivateBytes", "WorkingSetBytes");
        root.GetProperty("CacheTotalBytes").GetInt64().Should().Be(1_024L);
        root.GetProperty("CacheForwardBytes").GetInt64().Should().Be(512L);
        root.GetProperty("CacheStatus").GetString().Should().Be("available");
    }
}
