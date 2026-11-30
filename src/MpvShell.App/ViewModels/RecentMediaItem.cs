using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using MpvShell.App.Services;

namespace MpvShell.App.ViewModels;

public sealed class RecentMediaItem : ObservableObject
{
    private string _resumeLabel = string.Empty;
    public string Source { get; }
    public string Label { get; }
    public string Tooltip { get; }
    public string ResumeLabel => _resumeLabel;
    public Visibility ResumeVisibility => ResumeLabel.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public string AccessibleLabel => ResumeLabel.Length == 0 ? Label : $"{Label}，{ResumeLabel}";

    public RecentMediaItem(RecentMediaEntry entry)
    {
        Source = entry.Source;
        if (Uri.TryCreate(Source, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            // 点击仍使用完整地址，显示和朗读只用主机名和路径。
            var path = uri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped);
            Label = $"{uri.Authority}/{path}";
            Tooltip = $"{uri.Scheme}://{Label}";
        }
        else
        {
            var name = Path.GetFileName(Source);
            Label = string.IsNullOrEmpty(name) ? Source : name;
            Tooltip = Source;
        }
        UpdatePosition(entry.PositionSeconds);
    }

    internal void UpdatePosition(double? seconds)
    {
        const long maxSeconds = long.MaxValue / TimeSpan.TicksPerSecond;
        var label = seconds is > 0 and <= maxSeconds && Path.IsPathFullyQualified(Source)
            ? $"上次看到 {PlayerViewModel.FormatTime(Math.Floor(seconds.Value))}"
            : string.Empty;
        if (!SetProperty(ref _resumeLabel, label, nameof(ResumeLabel))) return;
        OnPropertyChanged(nameof(ResumeVisibility));
        OnPropertyChanged(nameof(AccessibleLabel));
    }

    public override string ToString() => AccessibleLabel;
}
