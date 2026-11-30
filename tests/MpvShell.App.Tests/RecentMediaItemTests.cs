using FluentAssertions;
using Microsoft.UI.Xaml;
using MpvShell.App.ViewModels;

namespace MpvShell.App.Tests;

public sealed class RecentMediaItemTests
{
    [Theory]
    [InlineData(@"C:\较长的共同目录\电影一.mkv", "电影一.mkv")]
    [InlineData(@"C:\较长的共同目录\电影二.mkv", "电影二.mkv")]
    [InlineData(@"\\server\videos\共享媒体.mp4", "共享媒体.mp4")]
    public void Local_items_should_show_the_file_name_and_keep_the_full_path_in_the_tooltip(string source, string expected)
    {
        var item = new RecentMediaItem(new(source));
        item.Label.Should().Be(expected);
        item.Tooltip.Should().Be(source);
    }

    [Theory]
    [InlineData("https://media.example/series/episode-1.mkv?token=secret#fragment", "media.example/series/episode-1.mkv", "https://media.example/series/episode-1.mkv")]
    [InlineData("http://user:password@localhost:8080/live/stream.m3u8?key=secret", "localhost:8080/live/stream.m3u8", "http://localhost:8080/live/stream.m3u8")]
    [InlineData("https://media.example/%E4%B8%AD%E6%96%87.mp4", "media.example/中文.mp4", "https://media.example/中文.mp4")]
    public void Network_items_should_show_host_and_path_without_credentials_query_or_fragment(string source, string label, string tooltip)
    {
        var item = new RecentMediaItem(new(source, 320));
        item.Source.Should().Be(source);
        item.Label.Should().Be(label);
        item.Tooltip.Should().Be(tooltip);
        item.ToString().Should().Be(label);
        item.ResumeVisibility.Should().Be(Visibility.Collapsed);
    }

    [Theory]
    [InlineData(0.9, "00:00")]
    [InlineData(59.99, "00:59")]
    [InlineData(60, "01:00")]
    [InlineData(3665.7, "1:01:05")]
    [InlineData(90061, "25:01:01")]
    public void Local_progress_should_display_whole_seconds_and_total_hours(double seconds, string timestamp)
    {
        var item = new RecentMediaItem(new(@"C:\movie.mkv", seconds));
        item.ResumeLabel.Should().Be($"上次看到 {timestamp}");
        item.ResumeVisibility.Should().Be(Visibility.Visible);
        item.ToString().Should().Be($"movie.mkv，上次看到 {timestamp}");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-1.0)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.MaxValue)]
    public void Missing_or_invalid_progress_should_leave_the_file_on_one_line(double? seconds)
    {
        var item = new RecentMediaItem(new(@"C:\movie.mkv", 35));
        item.UpdatePosition(seconds);
        item.ResumeLabel.Should().BeEmpty();
        item.ResumeVisibility.Should().Be(Visibility.Collapsed);
        item.AccessibleLabel.Should().Be("movie.mkv");
    }
}
