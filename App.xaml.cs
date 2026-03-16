using System.Diagnostics;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;
using StartupEventArgs = System.Windows.StartupEventArgs;

namespace WeixinMultiManager;

public partial class App : System.Windows.Application
{
    private static readonly string[] WeChatProcessNames = { "Weixin", "WeChat" };

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        var closed = await EnsureNoWeChatRunningAsync();
        if (!closed)
        {
            Shutdown();
            return;
        }

        var mainWindow = new MainWindow();
        mainWindow.Show();
    }

    private static async Task<bool> EnsureNoWeChatRunningAsync()
    {
        var running = GetAllWeChatProcesses();
        if (running.Count == 0)
        {
            return true;
        }

        var result = MessageBox.Show(
            $"检测到本机已有 {running.Count} 个微信在运行。\n\n" +
            "进入本应用前必须关闭它们，后续微信实例只能由本程序启动。\n\n" +
            "是否立即关闭并继续？",
            "微信多开管理",
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);

        if (result != MessageBoxResult.Yes)
        {
            return false;
        }

        foreach (var process in running)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.CloseMainWindow();
                }
            }
            catch
            {
            }
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (GetAllWeChatProcesses().Count == 0)
            {
                return true;
            }

            await Task.Delay(300);
        }

        foreach (var process in GetAllWeChatProcesses())
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
            }
        }

        await Task.Delay(500);
        return GetAllWeChatProcesses().Count == 0;
    }

    private static List<Process> GetAllWeChatProcesses()
    {
        return WeChatProcessNames
            .SelectMany(Process.GetProcessesByName)
            .GroupBy(p => p.Id)
            .Select(g => g.First())
            .ToList();
    }
}
