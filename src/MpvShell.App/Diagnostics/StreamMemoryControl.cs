using System.Diagnostics;
using System.Text;
using MpvShell.App.ViewModels;

namespace MpvShell.App.Diagnostics;

internal static class StreamMemoryControl
{
    private static int _claimed;

    internal static bool IsRequested => Environment.GetEnvironmentVariable("MPVSHELL_MEMORY_PROBE_STDIN") == "1";

    internal static async Task RunAsync(PlayerViewModel viewModel, Func<string, Task> openMedia, CancellationToken token)
    {
        // 页面重新挂载时仍共用同一标准输入，整个进程只能有一个读取者。
        if (Interlocked.Exchange(ref _claimed, 1) != 0) return;
        try
        {
            if (!Console.IsInputRedirected)
            {
                Log("input-not-redirected");
                return;
            }
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false, true));
            var source = await ReadLineAsync(input, token);
            token.ThrowIfCancellationRequested();
            if (!IsValidSource(source))
            {
                Log("invalid-source");
                return;
            }

            viewModel.SuppressRecentMediaRecording = true;
            if (!viewModel.State.IsMuted) await viewModel.ToggleMuteCommand.ExecuteAsync(null);
            if (!viewModel.State.IsMuted || viewModel.HasTerminalFailure || viewModel.ErrorMessage is not null)
            {
                Log("mute-failed");
                return;
            }
            Log("ready");

            var completedRound = false;
            while (await ReadCommandAsync(input, "open", token, completedRound))
            {
                try { await openMedia(source!); }
                finally { viewModel.UrlText = string.Empty; }
                if (viewModel.HasTerminalFailure || viewModel.ErrorMessage is not null)
                {
                    Log("open-failed");
                    return;
                }

                if (!await ReadCommandAsync(input, "stop", token)) return;
                await viewModel.StopCommand.ExecuteAsync(null);
                if (viewModel.HasTerminalFailure || viewModel.ErrorMessage is not null)
                {
                    Log("stop-failed");
                    return;
                }
                completedRound = true;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception) { Log("control-failed"); }
    }

    internal static bool IsValidSource(string? source) => source is { Length: > 0 and <= 32_768 } &&
        !source.Contains('\0') && Uri.TryCreate(source, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" && !string.IsNullOrEmpty(uri.Host);

    // Windows 的标准输入可能是同步匿名管道，实际读取不能占用 UI 线程。
    private static Task<string?> ReadLineAsync(StreamReader input, CancellationToken token) =>
        Task.Run(async () => await input.ReadLineAsync(token).ConfigureAwait(false), token);

    private static async Task<bool> ReadCommandAsync(StreamReader input, string expected, CancellationToken token,
        bool mayCompleteOnEndOfInput = false)
    {
        var command = await ReadLineAsync(input, token);
        token.ThrowIfCancellationRequested();
        if (command == expected) return true;
        Log(command is not null ? "unexpected-command" : mayCompleteOnEndOfInput ? "completed" : "input-closed");
        return false;
    }

    private static void Log(string status) => Trace.WriteLine($"[stream-memory-control] {status}");
}
