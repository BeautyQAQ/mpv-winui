using System.Threading.Channels;
using FluentAssertions;
using Microsoft.UI.Xaml;
using MpvShell.App.Services;
using MpvShell.App.ViewModels;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;

namespace MpvShell.App.Tests;

public sealed class PlayerViewModelResumeTests
{
    private static readonly string Movie = Path.GetFullPath("电影 A.mkv");
    private static readonly string Next = Path.GetFullPath("电影 B.mp4");

    [Fact]
    public async Task Only_the_recent_entry_should_request_the_saved_position()
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Movie);
        await history.SaveResumePositionAsync(Movie, 38.75);
        var seeks = new List<(string Source, double Position)>();
        var backend = new EventPublishingBackend
        {
            ResumeHandler = (source, position, _) => { seeks.Add((source, position)); return Task.FromResult(true); },
        };
        await using var vm = Create(backend, history);
        vm.UrlText = Movie;
        await vm.OpenUrlCommand.ExecuteAsync(null);
        await vm.OpenRecentAsync(Next);
        seeks.Should().BeEmpty();

        await vm.OpenRecentAsync(Movie);
        seeks.Should().Equal((Movie, 38.75));
    }

    [Fact]
    public async Task Starting_over_should_clear_only_the_selected_position_and_resume_from_new_progress_after_close()
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Next);
        await history.SaveResumePositionAsync(Next, 42);
        await history.AddAsync(Movie);
        await history.SaveResumePositionAsync(Movie, 65);
        var seeks = new List<(string Source, double Position)>();
        var backend = new EventPublishingBackend
        {
            ResumeHandler = (source, seconds, _) => { seeks.Add((source, seconds)); return Task.FromResult(true); },
        };
        await using (var vm = Create(backend, history))
        {
            var ui = Channel.CreateUnbounded<Action>();
            vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
            await vm.InitializeAsync();
            await vm.StartRecentFromBeginningAsync(Movie);
            await vm.WaitForRecentHistoryAsync();

            vm.State.CurrentUrl.Should().Be(Movie);
            seeks.Should().BeEmpty();
            vm.RecentItems.Single(item => item.Source == Movie).ResumeVisibility.Should().Be(Visibility.Collapsed);
            (await history.GetResumePositionAsync(Movie)).Should().BeNull();
            (await history.GetResumePositionAsync(Next)).Should().Be(42);
            await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 7.5, 180)));
            vm.SaveResumePositionBeforeClose();
        }

        (await history.GetResumePositionAsync(Movie)).Should().Be(7.5);
        var reopenedBackend = new EventPublishingBackend { ResumeHandler = backend.ResumeHandler };
        await using var reopened = Create(reopenedBackend, history);
        await reopened.OpenRecentAsync(Movie);
        seeks.Should().Equal((Movie, 7.5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task An_unsuccessful_start_over_should_preserve_the_previous_position(bool replaced) =>
        SingleThreadTestContext.RunAsync(async () =>
        {
            var history = new RecentUrlStore();
            await history.AddAsync(Movie);
            await history.SaveResumePositionAsync(Movie, 65);
            var tracks = new TaskCompletionSource<IReadOnlyList<TrackInfo>>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new EventPublishingBackend { TracksHandler = _ => tracks.Task };
            await using var vm = Create(backend, history);
            await vm.InitializeAsync();
            await vm.WaitForRecentHistoryAsync();
            var opening = vm.StartRecentFromBeginningAsync(Movie);
            (await history.GetResumePositionAsync(Movie)).Should().Be(65);

            if (replaced)
            {
                backend.TracksHandler = null;
                await vm.OpenRecentAsync(Next);
                tracks.SetResult([]);
            }
            else
            {
                tracks.SetException(new IOException("无法读取轨道"));
            }
            await opening;
            await vm.WaitForRecentHistoryAsync();

            (await history.GetResumePositionAsync(Movie)).Should().Be(65);
            vm.RecentItems.Single(item => item.Source == Movie).ResumeVisibility.Should().Be(Visibility.Visible);
        });

    [Fact]
    public async Task A_failed_restart_of_the_already_open_movie_should_not_clear_its_saved_position()
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Movie);
        await history.SaveResumePositionAsync(Movie, 65);
        var backend = new EventPublishingBackend();
        await using var vm = Create(backend, history);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        vm.UrlText = Movie;
        await vm.OpenUrlCommand.ExecuteAsync(null);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 0, 180)));
        backend.LoadHandler = (_, _) => Task.FromException(new IOException("无法重新打开影片"));

        await vm.StartRecentFromBeginningAsync(Movie);
        await vm.WaitForRecentHistoryAsync();

        vm.ErrorMessage.Should().Be("无法重新打开影片");
        (await history.GetResumePositionAsync(Movie)).Should().Be(65);
    }

    [Theory]
    [InlineData(true, true, 40, 150, 40.0)]
    [InlineData(true, false, 40, 150, null)]
    [InlineData(false, true, 40, 150, null)]
    [InlineData(true, true, 40, 0, null)]
    [InlineData(true, true, 0, 150, null)]
    [InlineData(true, true, 150, 150, null)]
    public async Task Closing_should_save_only_confirmed_seekable_video_progress(
        bool video, bool seekable, double position, double duration, double? expected)
    {
        var history = new RecentUrlStore();
        var backend = new EventPublishingBackend();
        await using var vm = Create(backend, history);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        await vm.OpenRecentAsync(Movie);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, position, duration) with { IsSeekable = seekable, HasVideoTrack = video }));

        vm.SaveResumePositionBeforeClose();
        await ApplyAsync(backend, ui, new EndReached());
        await vm.DisposeAsync();

        (await history.GetResumePositionAsync(Movie)).Should().Be(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Switch_should_remember_the_previous_movie_and_stop_or_eof_should_clear_it(bool end)
    {
        var history = new RecentUrlStore();
        var backend = new EventPublishingBackend();
        await using var vm = Create(backend, history);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        await vm.OpenRecentAsync(Movie);
        var movieRow = vm.RecentItems.Should().ContainSingle().Which;
        movieRow.ResumeVisibility.Should().Be(Visibility.Collapsed);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 29.25, 90)));
        await vm.OpenRecentAsync(Next);
        await vm.WaitForRecentHistoryAsync();
        vm.RecentItems[1].Should().BeSameAs(movieRow);
        movieRow.ResumeVisibility.Should().Be(Visibility.Visible);
        movieRow.ResumeLabel.Should().Contain("00:29");
        (await history.GetResumePositionAsync(Movie)).Should().Be(29.25);
        (await history.GetResumePositionAsync(Next)).Should().BeNull();

        await vm.OpenRecentAsync(Movie);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 31, 90)));
        if (end) await ApplyAsync(backend, ui, new EndReached());
        else await vm.StopCommand.ExecuteAsync(null);
        await vm.WaitForRecentHistoryAsync();
        vm.RecentItems[0].Should().BeSameAs(movieRow);
        movieRow.ResumeVisibility.Should().Be(Visibility.Collapsed);
        await vm.DisposeAsync();

        (await history.GetResumePositionAsync(Movie)).Should().BeNull();
        history.Items.Should().Contain(Movie);
    }

    [Fact]
    public async Task Removing_the_playing_movie_should_preserve_playback_and_other_progress_through_close_and_reopen()
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Next);
        await history.SaveResumePositionAsync(Next, 36);
        var backend = new EventPublishingBackend();
        await using (var vm = Create(backend, history))
        {
            var ui = Channel.CreateUnbounded<Action>();
            vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
            await vm.InitializeAsync();
            await vm.OpenRecentAsync(Movie);
            await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 42, 120)));
            var playing = vm.State;
            await vm.RemoveRecentHistoryItemAsync(Movie);
            vm.State.Should().Be(playing);
        }

        history.Items.Should().Equal(Next);
        (await history.GetResumePositionAsync(Next)).Should().Be(36);
        await using var reopened = Create(new EventPublishingBackend(), history);
        reopened.UrlText = Movie;
        await reopened.OpenUrlCommand.ExecuteAsync(null);
        await reopened.WaitForRecentHistoryAsync();
        history.Items.Should().Equal(Movie, Next);
        (await history.GetResumePositionAsync(Movie)).Should().BeNull();
    }

    [Fact]
    public async Task Replacing_a_pending_resume_should_cancel_the_old_seek_and_keep_the_new_movie()
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Movie);
        await history.SaveResumePositionAsync(Movie, 17);
        var seek = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken firstToken = default;
        var backend = new EventPublishingBackend
        {
            ResumeHandler = (_, _, token) => { firstToken = token; return seek.Task; },
        };
        await using var vm = Create(backend, history);
        var first = vm.OpenRecentAsync(Movie);
        await vm.OpenRecentAsync(Next);
        firstToken.IsCancellationRequested.Should().BeTrue();
        seek.SetException(new InvalidOperationException("旧媒体跳转失败"));
        await first;

        vm.State.CurrentUrl.Should().Be(Next);
        vm.ErrorMessage.Should().BeNull();
        (await history.GetResumePositionAsync(Movie)).Should().Be(17);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Closing_during_a_pending_stop_should_preserve_position_only_if_stop_fails(bool succeeds)
    {
        var history = new RecentUrlStore();
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new EventPublishingBackend();
        backend.StopHandler = _ => stopped.Task;
        var vm = Create(backend, history);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        await vm.OpenRecentAsync(Movie);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, 42, 120)));
        var stopping = vm.StopCommand.ExecuteAsync(null);
        vm.SaveResumePositionBeforeClose();
        var closing = vm.DisposeAsync().AsTask();
        if (succeeds) stopped.SetResult();
        else stopped.SetException(new IOException("停止失败"));
        await Task.WhenAll(stopping, closing).WaitAsync(TimeSpan.FromSeconds(5));

        (await history.GetResumePositionAsync(Movie)).Should().Be(succeeds ? null : 42.0);
    }

    [Theory]
    [InlineData(false, false, 38.5)]
    [InlineData(false, true, 41.0)]
    [InlineData(true, false, null)]
    public async Task Save_after_resuming_should_wait_for_native_position_unless_the_user_seeks(
        bool seekToStart, bool nativePositionArrived, double? expected)
    {
        var history = new RecentUrlStore();
        await history.AddAsync(Movie);
        await history.SaveResumePositionAsync(Movie, 38.5);
        var backend = new EventPublishingBackend();
        backend.ResumeHandler = (_, _, _) => Task.FromResult(true);
        await using var vm = Create(backend, history);
        var ui = Channel.CreateUnbounded<Action>();
        vm.SetUiDispatcher(action => ui.Writer.TryWrite(action));
        await vm.InitializeAsync();
        await vm.OpenRecentAsync(Movie);
        await ApplyAsync(backend, ui, new PlaybackStateChanged(Active(Movie, nativePositionArrived ? 41 : 0, 120)));
        if (seekToStart) await vm.SeekToAsync(0);
        await vm.DisposeAsync();

        (await history.GetResumePositionAsync(Movie)).Should().Be(expected);
    }

    private static PlayerViewModel Create(EventPublishingBackend backend, RecentUrlStore history) =>
        new(backend, new PlaybackInteractionCoordinator(), new GestureDecisionEngine(), history, new InfoPanelViewModel());

    private static PlaybackState Active(string source, double position, double duration) => PlaybackState.Initial with
    {
        CurrentUrl = source, IsStopped = false, IsSeekable = true, HasVideoTrack = true, PositionSeconds = position, DurationSeconds = duration,
    };

    private static async Task ApplyAsync(EventPublishingBackend backend, Channel<Action> ui, PlayerEvent update)
    {
        backend.Publish(update);
        (await ui.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))();
    }
}
