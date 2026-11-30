using FluentAssertions;
using System.Threading.Channels;
using MpvShell.App.Services;
using MpvShell.App.ViewModels;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;

namespace MpvShell.App.Tests;

public sealed class PlayerViewModelSubtitleDelayTests
{
    [Fact]
    public async Task Repeated_clicks_and_reset_should_apply_in_order_while_paused()
    {
        var firstReply = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<double>();
        var backend = new EventPublishingBackend
        {
            SubtitleDelayHandler = (seconds, _) =>
            {
                requests.Add(seconds);
                return requests.Count == 1 ? firstReply.Task : Task.FromResult((double)(float)seconds);
            },
        };
        await using var vm = Create(backend);
        var original = vm.State;
        var first = vm.AdvanceSubtitlesCommand.ExecuteAsync(null);
        var second = vm.AdvanceSubtitlesCommand.ExecuteAsync(null);
        requests.Should().Equal(-0.1);
        vm.SubtitleDelayLabel.Should().Be("0.0 秒");
        firstReply.SetResult((float)-0.1);
        await Task.WhenAll(first, second);
        vm.SubtitleDelayLabel.Should().Be("已提前 0.2 秒");
        await vm.ResetSubtitleDelayCommand.ExecuteAsync(null);
        vm.SubtitleDelayLabel.Should().Be("0.0 秒");
        await vm.DelaySubtitlesCommand.ExecuteAsync(null);
        vm.SubtitleDelayLabel.Should().Be("已延后 0.1 秒");
        requests.Should().Equal(-0.1, -0.2, 0, 0.1);
        vm.State.Should().Be(original);
    }

    [Fact]
    public async Task Opening_media_should_reset_the_offset_and_discard_queued_clicks_and_late_replies()
    {
        var pending = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<double>();
        var backend = new EventPublishingBackend
        {
            SubtitleDelayHandler = (seconds, _) =>
            {
                requests.Add(seconds);
                return requests.Count == 1 ? Task.FromResult(seconds) : pending.Task;
            },
        };
        await using var vm = Create(backend);
        await vm.DelaySubtitlesCommand.ExecuteAsync(null);
        vm.SubtitleDelayLabel.Should().Be("已延后 0.1 秒");
        var old = vm.DelaySubtitlesCommand.ExecuteAsync(null);
        var queued = vm.AdvanceSubtitlesCommand.ExecuteAsync(null);
        vm.UrlText = "second.mkv";
        await vm.OpenUrlCommand.ExecuteAsync(null);
        pending.SetResult(0.2);
        await Task.WhenAll(old, queued);

        requests.Should().Equal(0.1, 0.2);
        vm.SubtitleDelayLabel.Should().Be("0.0 秒");
        vm.CanAdjustSubtitleDelay.Should().BeFalse("新片没有选中的字幕轨道");
        vm.State.CurrentUrl.Should().Be("second.mkv");
    }

    [Fact]
    public async Task A_native_entry_change_should_discard_the_old_label_and_queued_clicks()
    {
        var pending = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<double>();
        var backend = new EventPublishingBackend
        {
            SubtitleDelayHandler = (value, _) =>
            {
                requests.Add(value);
                return requests.Count == 2 ? pending.Task : Task.FromResult(value);
            },
        };
        await using var vm = Create(backend);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        await vm.DelaySubtitlesCommand.ExecuteAsync(null);
        var appliedToOldEntry = vm.DelaySubtitlesCommand.ExecuteAsync(null);
        var queued = vm.DelaySubtitlesCommand.ExecuteAsync(null);
        backend.Publish(new PlaybackStateChanged(vm.State with { MediaGeneration = 2 }));
        (await ui.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))();
        pending.SetResult(0.2);
        await Task.WhenAll(appliedToOldEntry, queued);

        vm.SubtitleDelayLabel.Should().Be("0.0 秒");
        await vm.DelaySubtitlesCommand.ExecuteAsync(null);
        requests.Should().Equal(0.1, 0.2, 0.1);
    }

    [Fact]
    public async Task A_failed_open_should_preserve_the_playing_movies_applied_offset_and_the_new_error()
    {
        var pending = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new EventPublishingBackend
        {
            SubtitleDelayHandler = (_, _) => pending.Task,
            LoadHandler = (_, _) => Task.FromException(new FileNotFoundException("找不到新文件")),
        };
        await using var vm = Create(backend);
        var applying = vm.DelaySubtitlesCommand.ExecuteAsync(null);
        vm.UrlText = "missing.mkv";
        await vm.OpenUrlCommand.ExecuteAsync(null);
        pending.SetResult(0.1);
        await applying;

        vm.State.CurrentUrl.Should().Be("first.mkv");
        vm.SubtitleDelayLabel.Should().Be("已延后 0.1 秒");
        vm.ErrorMessage.Should().Be("找不到新文件");
    }

    private static PlayerViewModel Create(EventPublishingBackend backend)
    {
        var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator())
        {
            State = PlaybackState.Initial with { CurrentUrl = "first.mkv", IsStopped = false, IsPlaying = false, PositionSeconds = 5 },
        };
        vm.Tracks.Add(new TrackInfo(1, "sub", null, "字幕", true));
        return vm;
    }
}
