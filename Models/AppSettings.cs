namespace WeixinMultiManager.Models;

public sealed class AppSettings
{
    public string WeChatExecutablePath { get; set; } = string.Empty;

    public WeChatLaunchMode LaunchMode { get; set; } = WeChatLaunchMode.Standard;

    public string LauncherCommandTemplate { get; set; } = string.Empty;

    public List<WeChatAccountSlot> AccountSlots { get; set; } = new();
}
