using FluentAssertions;

namespace MpvShell.Player.LibMpv.Tests;

public sealed class BackendResumeTests
{
    [Fact]
    public async Task Resume_should_seek_only_within_the_matching_loaded_local_video()
    {
        var movie = Path.Combine(Path.GetTempPath(), $"resume-{Guid.NewGuid():N}.y4m");
        try
        {
            // 12 秒的本地 YUV 视频，可用原生解码和 null 输出直接验证位置。
            using (var output = File.Create(movie))
            {
                output.Write("YUV4MPEG2 W4 H4 F10:1 Ip A1:1 C420jpeg\n"u8);
                var pixels = new byte[24];
                for (var frame = 0; frame < 120; frame++)
                {
                    output.Write("FRAME\n"u8);
                    output.Write(pixels);
                }
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var token = timeout.Token;
            await using var session = new MpvPlayerSession(new Dictionary<string, string> { ["vo"] = "null", ["ao"] = "null" });
            await using var backend = new LibMpvBackend(session);
            await backend.InitializeAsync(token);
            await backend.LoadUrlAsync(movie, token);
            await backend.PauseAsync(token);
            (await backend.TryResumeAsync(movie + ".other", 7, token)).Should().BeFalse();
            (await backend.TryResumeAsync(movie, 99, token)).Should().BeFalse();
            Convert.ToDouble(await session.GetPropertyAsync("time-pos", token)).Should().BeLessThan(3);

            (await backend.TryResumeAsync(movie, 7, token)).Should().BeTrue();
            while (Math.Abs(Convert.ToDouble(await session.GetPropertyAsync("time-pos", token)) - 7) > 0.11)
                await Task.Delay(10, token);
            (await session.GetPropertyAsync("pause", token)).Should().Be(true);

            await backend.StopAsync(token);
            (await backend.TryResumeAsync(movie, 7, token)).Should().BeFalse();
            (await session.GetPropertyAsync("idle-active", token)).Should().Be(true);
        }
        finally { File.Delete(movie); }
    }
}
