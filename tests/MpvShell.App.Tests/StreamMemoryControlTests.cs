using FluentAssertions;
using MpvShell.App.Diagnostics;

namespace MpvShell.App.Tests;

public sealed class StreamMemoryControlTests
{
    [Theory]
    [InlineData("https://media.example/video.mkv?token=fixture", true)]
    [InlineData("http://media.example/video.mkv", true)]
    [InlineData("file:///C:/video.mkv", false)]
    [InlineData("C:\\video.mkv", false)]
    [InlineData("https://", false)]
    [InlineData("https://media.example/video.mkv\0suffix", false)]
    [InlineData(null, false)]
    public void Stdin_should_only_accept_absolute_http_sources(string? source, bool expected) =>
        StreamMemoryControl.IsValidSource(source).Should().Be(expected);
}
