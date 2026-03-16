using System.Text.Json.Serialization;
using System.Windows.Forms.Integration;
using WeixinMultiManager.Services;

namespace WeixinMultiManager.Models;

public sealed class WeChatAccountSlot
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string DisplayName { get; set; } = "未命名账号";

    public string ProfileName { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public int? LastProcessId { get; set; }

    public string LastKnownWindowTitle { get; set; } = string.Empty;

    public DateTime? LastLaunchedAt { get; set; }

    public string AvatarPath { get; set; } = string.Empty;

    [JsonIgnore]
    public int? CurrentProcessId { get; set; }

    [JsonIgnore]
    public IntPtr CurrentWindowHandle { get; set; }

    [JsonIgnore]
    public string CurrentWindowTitle { get; set; } = string.Empty;

    [JsonIgnore]
    public string RuntimeStatus { get; set; } = "未启动";

    [JsonIgnore]
    public int UnreadCount { get; set; }

    [JsonIgnore]
    public System.Windows.Media.Imaging.BitmapSource? AvatarImage { get; set; }

    [JsonIgnore]
    public bool HasAvatarImage => AvatarImage is not null;

    [JsonIgnore]
    public System.Windows.Visibility AvatarImageVisibility =>
        HasAvatarImage ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

    [JsonIgnore]
    public System.Windows.Visibility AvatarTextVisibility =>
        HasAvatarImage ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

    [JsonIgnore]
    public WeChatWindowHost WindowHost { get; set; } = new();

    [JsonIgnore]
    public WindowsFormsHost? FormsHost { get; set; }

    [JsonIgnore]
    public System.Windows.Forms.Panel? HostPanel { get; set; }

    [JsonIgnore]
    public string SidebarDisplayName =>
        string.IsNullOrWhiteSpace(ProfileName) ? DisplayName : ProfileName;

    [JsonIgnore]
    public string AvatarText
    {
        get
        {
            var text = SidebarDisplayName?.Trim();
            return string.IsNullOrWhiteSpace(text) ? "微" : text[..1];
        }
    }

    [JsonIgnore]
    public bool IsRunning => CurrentProcessId.HasValue;

    [JsonIgnore]
    public string StatusDotColor => IsRunning ? "#22C55E" : "#94A3B8";

    [JsonIgnore]
    public string StatusText => IsRunning ? $"运行中 · PID {CurrentProcessId}" : "未启动";

    [JsonIgnore]
    public string UnreadBadge => UnreadCount > 0 ? (UnreadCount > 99 ? "99+" : UnreadCount.ToString()) : string.Empty;

    [JsonIgnore]
    public System.Windows.Visibility UnreadBadgeVisibility =>
        UnreadCount > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
}
