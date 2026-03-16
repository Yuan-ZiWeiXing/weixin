namespace WeixinMultiManager.Models;

public sealed class WeChatLaunchContext
{
    public required string ExecutablePath { get; init; }

    public required WeChatLaunchMode LaunchMode { get; init; }

    public string CommandTemplate { get; init; } = string.Empty;

    public WeChatAccountSlot? AccountSlot { get; init; }
}
