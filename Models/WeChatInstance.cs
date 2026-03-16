namespace WeixinMultiManager.Models;

public sealed class WeChatInstance
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public int ProcessId { get; init; }

    public IntPtr MainWindowHandle { get; init; }

    public string DisplayName { get; set; } = string.Empty;

    public string WindowTitle { get; set; } = string.Empty;

    public DateTime DetectedAt { get; init; } = DateTime.Now;

    public bool IsManagedLaunch { get; set; }

    public override string ToString()
    {
        return DisplayName;
    }
}
