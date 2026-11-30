using FluentAssertions;

namespace MpvShell.Player.LibMpv.Tests;

public sealed class BackendExternalSubtitleTests
{
    [Fact]
    public async Task Subtitle_waiting_behind_replacement_must_not_attach_to_the_new_media()
    {
        await using var first = new HttpMediaServer(durationSeconds: 30);
        await using var next = new HttpMediaServer(durationSeconds: 30);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var token = timeout.Token;
        await using var session = new MpvPlayerSession(new Dictionary<string, string> { ["ao"] = "null" });
        await using var backend = new LibMpvBackend(session);
        await backend.InitializeAsync(token);
        await backend.LoadUrlAsync(first.MediaUrl, token);

        var path = Path.Combine(Path.GetTempPath(), $"subtitle-{Guid.NewGuid():N}.srt");
        try
        {
            await File.WriteAllTextAsync(path, "1\n00:00:00,000 --> 00:00:25,000\nFirst movie only\n", token);
            // 让换片占住提交队列，同时第一部影片仍然处于已加载状态。
            var lease = await session.SuspendVideoForRecoveryAsync(token);
            Task replacement;
            Task subtitle;
            try
            {
                replacement = backend.LoadUrlAsync(next.MediaUrl, token);
                subtitle = backend.AddSubtitleAsync(path, token);
                subtitle.IsCompleted.Should().BeFalse();
            }
            finally { await session.AbortVideoRecoveryAsync(lease); }

            await replacement;
            Func<Task> waitForSubtitle = () => subtitle;
            await waitForSubtitle.Should().ThrowAsync<OperationCanceledException>();
            (await session.GetPropertyAsync("path", token)).Should().Be(next.MediaUrl);
            (await backend.GetTracksAsync(token)).Should().NotContain(track => track.Kind == "sub");
        }
        finally { File.Delete(path); }
    }
}
