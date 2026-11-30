using FluentAssertions;
using System.Runtime.CompilerServices;
using MpvShell.App.Services;
using MpvShell.App.ViewModels;
using MpvShell.Player.Abstractions;
using MpvShell.Player.Abstractions.Events;
using MpvShell.Player.Abstractions.Models;

namespace MpvShell.App.Tests;

public sealed class PlayerViewModelTrackSelectionTests
{
    [Theory]
    [InlineData("audio", 7, 7, null)]
    [InlineData("sub", 9, null, 9)]
    [InlineData("sub", 0, null, 0)]
    public async Task Select_track_should_route_to_matching_backend_command(
        string kind,
        int trackId,
        int? expectedAudioTrackId,
        int? expectedSubtitleTrackId)
    {
        var backend = new RecordingBackend();
        var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator()) { State = PlaybackState.Initial with { IsStopped = false, IsSeekable = true } };
        var targetTrack = new TrackInfo(trackId, kind, "en", "Track", false);

        vm.Tracks.Add(targetTrack);

        await vm.SelectTrackCommand.ExecuteAsync(targetTrack);

        backend.LastAudioTrackId.Should().Be(expectedAudioTrackId);
        backend.LastSubtitleTrackId.Should().Be(expectedSubtitleTrackId);
        vm.Tracks.Should().ContainSingle(track => track.Id == trackId && !track.Selected,
            "轨道选中状态必须等待后端事实事件，命令回复不能乐观选中");
    }

    [Fact]
    public async Task Closing_subtitles_request_should_keep_existing_selection_until_the_backend_confirms()
    {
        var backend = new RecordingBackend();
        var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator()) { State = PlaybackState.Initial with { IsStopped = false, IsSeekable = true } };
        vm.Tracks.Add(new TrackInfo(1, "audio", "eng", "音轨", true));
        vm.Tracks.Add(new TrackInfo(1, "sub", "eng", "SRT", true));
        vm.Tracks.Add(new TrackInfo(2, "sub", "zho", "ASS", false));
        var off = new TrackInfo(0, "sub", null, "关闭字幕", false);
        vm.Tracks.Add(off);

        await vm.SelectTrackCommand.ExecuteAsync(off);

        backend.LastSubtitleTrackId.Should().Be(0);
        backend.LastAudioTrackId.Should().BeNull();
        vm.Tracks.Where(track => track.Kind == "audio").Should().ContainSingle().Which.Selected.Should().BeTrue();
        vm.Tracks.Where(track => track.Kind == "sub" && track.Selected).Should().ContainSingle().Which.Id.Should().Be(1);
    }

    [Theory]
    [InlineData(true, "这是 中文字幕.srt")]
    [InlineData(false, "暂停时加载.ass")]
    public async Task Adding_a_subtitle_should_leave_playback_and_recent_media_intact(bool playing, string fileName)
    {
        var path = Path.GetFullPath(fileName);
        var attachments = new List<string>();
        var backend = new EventPublishingBackend
        {
            AddSubtitleHandler = (file, _) => { attachments.Add(file); return Task.CompletedTask; },
        };
        await using var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator());
        var movie = Path.GetFullPath("movie.mkv");
        vm.UrlText = movie;
        await vm.OpenUrlCommand.ExecuteAsync(null);
        await vm.WaitForRecentHistoryAsync();
        var before = vm.State with { IsStopped = false, IsPlaying = playing, PositionSeconds = 77 };
        vm.State = before;

        await vm.AddExternalSubtitleAsync(path, vm.MediaOperationVersion);

        attachments.Should().Equal(path);
        vm.State.Should().Be(before with { AreControlsVisible = true });
        vm.RecentItems.Select(item => item.Source).Should().Equal(movie);
        vm.UrlText.Should().Be(movie);
        vm.Tracks.Should().BeEmpty("新增轨道与选中状态以原生事件为准");
        vm.ErrorMessage.Should().BeNull();
    }

    [Fact]
    public async Task Dropping_a_subtitle_without_media_should_explain_how_to_start()
    {
        var backend = new EventPublishingBackend
        {
            AddSubtitleHandler = (_, _) => throw new InvalidOperationException("空闲时不应提交字幕"),
        };
        await using var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator());

        await vm.AddExternalSubtitleAsync(Path.GetFullPath("test.srt"), vm.MediaOperationVersion);

        vm.StatusMessage.Should().Be("请先打开视频。");
        vm.State.CurrentUrl.Should().BeNull();
        vm.RecentItems.Should().BeEmpty();
    }

    [Fact]
    public async Task An_unreadable_subtitle_should_keep_the_current_movie_and_selected_track()
    {
        var backend = new EventPublishingBackend
        {
            AddSubtitleHandler = (_, _) => Task.FromException(new IOException("无法读取字幕文件")),
        };
        await using var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator())
        {
            State = PlaybackState.Initial with { CurrentUrl = "movie.mkv", IsStopped = false, IsPlaying = true },
        };
        var embedded = new TrackInfo(1, "sub", "eng", "内嵌字幕", true);
        vm.Tracks.Add(embedded);
        var before = vm.State;

        await vm.AddExternalSubtitleAsync(Path.GetFullPath("bad.srt"), vm.MediaOperationVersion);

        vm.StatusMessage.Should().Contain("无法读取字幕文件");
        vm.State.Should().Be(before with { AreControlsVisible = true });
        vm.Tracks.Should().Equal(embedded);
    }

    [Fact]
    public async Task Opening_another_file_should_cancel_a_submitted_subtitle_and_discard_late_drops()
    {
        var load = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var subtitle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<CancellationToken>();
        var backend = new EventPublishingBackend
        {
            AddSubtitleHandler = (_, token) =>
            {
                requests.Add(token);
                return requests.Count == 1 ? subtitle.Task : Task.CompletedTask;
            },
            LoadHandler = (_, _) => load.Task,
        };
        await using var vm = new PlayerViewModel(backend, new PlaybackInteractionCoordinator())
        {
            State = PlaybackState.Initial with { CurrentUrl = "first.mkv", IsStopped = false, IsPlaying = true },
        };
        var previous = vm.MediaOperationVersion;
        var path = Path.GetFullPath("first.srt");
        var pending = vm.AddExternalSubtitleAsync(path, previous);
        vm.UrlText = "second.mkv";
        var opening = vm.OpenUrlCommand.ExecuteAsync(null);
        requests.Should().ContainSingle().Which.IsCancellationRequested.Should().BeTrue();
        await vm.AddExternalSubtitleAsync(path, vm.MediaOperationVersion);
        load.SetResult();
        await opening;
        await vm.AddExternalSubtitleAsync(path, previous);
        subtitle.SetException(new InvalidOperationException("旧字幕读取失败"));
        await pending;

        requests.Should().ContainSingle();
        vm.ErrorMessage.Should().BeNull();
        vm.State.CurrentUrl.Should().Be("second.mkv");
        vm.Tracks.Should().BeEmpty();
    }

    private sealed class RecordingBackend : IPlayerBackend
    {
        public int? LastAudioTrackId { get; private set; }

        public int? LastSubtitleTrackId { get; private set; }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task LoadUrlAsync(string url, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PlayAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task PauseAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SeekAsync(double deltaSeconds, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetSpeedAsync(double speed, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetPositionAsync(double absoluteSeconds, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetVolumeAsync(int volume, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task SetMuteAsync(bool muted, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<IReadOnlyList<TrackInfo>> GetTracksAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TrackInfo>>(Array.Empty<TrackInfo>());

        public Task SetAudioTrackAsync(int trackId, CancellationToken cancellationToken)
        {
            LastAudioTrackId = trackId;
            return Task.CompletedTask;
        }

        public Task<double> SetSubtitleDelayAsync(double seconds, CancellationToken cancellationToken, long? expectedMediaGeneration = null) => Task.FromResult(seconds);
        public Task AddSubtitleAsync(string path, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<bool> TryResumeAsync(string source, double position, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task SetSubtitleTrackAsync(int trackId, CancellationToken cancellationToken)
        {
            LastSubtitleTrackId = trackId;
            return Task.CompletedTask;
        }

        public Task<InfoPanelSnapshot> GetInfoSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new InfoPanelSnapshot(null, null, null, null, null, null, null));

        public async IAsyncEnumerable<PlayerEvent> ObserveEventsAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
