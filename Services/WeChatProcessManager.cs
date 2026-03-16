using System.Diagnostics;
using WeixinMultiManager.Models;
using WeixinMultiManager.Native;

namespace WeixinMultiManager.Services;

public interface IWeChatLaunchStrategy
{
    Task LaunchAsync(WeChatLaunchContext context, CancellationToken cancellationToken);
}

public sealed class StandardWeChatLaunchStrategy : IWeChatLaunchStrategy
{
    public Task LaunchAsync(WeChatLaunchContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo
        {
            FileName = context.ExecutablePath,
            UseShellExecute = true
        };

        Process.Start(startInfo);
        return Task.CompletedTask;
    }
}

public sealed class CommandTemplateWeChatLaunchStrategy : IWeChatLaunchStrategy
{
    public Task LaunchAsync(WeChatLaunchContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(context.CommandTemplate))
        {
            throw new InvalidOperationException("命令模板为空，无法使用命令模板模式启动微信。");
        }

        var slotId = context.AccountSlot?.Id.ToString() ?? string.Empty;
        var slotName = context.AccountSlot?.DisplayName ?? string.Empty;
        var slotNotes = context.AccountSlot?.Notes ?? string.Empty;

        var command = context.CommandTemplate
            .Replace("{exe}", QuoteForCommand(context.ExecutablePath), StringComparison.OrdinalIgnoreCase)
            .Replace("{slotId}", QuoteForCommand(slotId), StringComparison.OrdinalIgnoreCase)
            .Replace("{slotName}", QuoteForCommand(slotName), StringComparison.OrdinalIgnoreCase)
            .Replace("{slotNotes}", QuoteForCommand(slotNotes), StringComparison.OrdinalIgnoreCase);

        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/C {command}",
            UseShellExecute = false,
            CreateNoWindow = true
        };

        Process.Start(startInfo);
        return Task.CompletedTask;
    }

    private static string QuoteForCommand(string value)
    {
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}

public sealed class WeChatProcessManager
{
    private static readonly string[] CandidateProcessNames =
    {
        "Weixin",
        "WeChat"
    };

    private static readonly string[] CandidateInstallPaths =
    {
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tencent", "Weixin", "Weixin.exe"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tencent", "Weixin", "Weixin.exe"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tencent", "Weixin", "Weixin.exe"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tencent", "WeChat", "WeChat.exe"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Tencent", "WeChat", "WeChat.exe"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tencent", "WeChat", "WeChat.exe")
    };

    private readonly IWeChatLaunchStrategy _launchStrategy;
    private readonly IWeChatLaunchStrategy _commandTemplateLaunchStrategy;

    public WeChatProcessManager(IWeChatLaunchStrategy? launchStrategy = null)
    {
        _launchStrategy = launchStrategy ?? new StandardWeChatLaunchStrategy();
        _commandTemplateLaunchStrategy = new CommandTemplateWeChatLaunchStrategy();
    }

    public IReadOnlyList<WeChatInstance> GetRunningInstances()
    {
        var processes = CandidateProcessNames
            .SelectMany(Process.GetProcessesByName)
            .GroupBy(process => process.Id)
            .Select(group => group.First())
            .Select(process =>
            {
                try
                {
                    return new { Process = process, SortTime = process.StartTime };
                }
                catch
                {
                    return null;
                }
            })
            .Where(item => item is not null)
            .OrderBy(item => item!.SortTime)
            .Select(item => item!.Process)
            .ToList();

        var instances = new List<WeChatInstance>(processes.Count);
        var sequence = 1;

        foreach (var process in processes)
        {
            var visibleWindows = Win32Methods.GetVisibleWindowsForProcess(process.Id);
            var mainWindowHandle = visibleWindows.FirstOrDefault();
            var title = mainWindowHandle != IntPtr.Zero
                ? Win32Methods.GetWindowTitle(mainWindowHandle)
                : string.Empty;

            if (mainWindowHandle == IntPtr.Zero)
            {
                try
                {
                    process.Refresh();
                    mainWindowHandle = process.MainWindowHandle;
                    title = process.MainWindowTitle;
                }
                catch
                {
                }
            }

            instances.Add(new WeChatInstance
            {
                ProcessId = process.Id,
                MainWindowHandle = mainWindowHandle,
                WindowTitle = string.IsNullOrWhiteSpace(title) ? "未识别窗口标题" : title,
                DisplayName = BuildDisplayName(sequence++, title, process.Id),
                IsManagedLaunch = true
            });
        }

        return instances;
    }

    public async Task<bool> CloseAllAsync(TimeSpan gracefulWait, CancellationToken cancellationToken = default)
    {
        var processes = GetAllWeChatProcesses();
        var anyFound = false;

        foreach (var process in processes)
        {
            anyFound = true;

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

        if (!anyFound)
        {
            return true;
        }

        var deadline = DateTime.UtcNow + gracefulWait;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!GetAllWeChatProcesses().Any())
            {
                return true;
            }

            await Task.Delay(300, cancellationToken);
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

        await Task.Delay(600, cancellationToken);
        return !GetAllWeChatProcesses().Any();
    }

    public async Task<WeChatInstance?> LaunchManagedInstanceAsync(
        WeChatLaunchMode launchMode = WeChatLaunchMode.Standard,
        string? executablePathOverride = null,
        string? commandTemplate = null,
        WeChatAccountSlot? accountSlot = null,
        CancellationToken cancellationToken = default)
    {
        var executablePath = ResolveExecutablePath(executablePathOverride);

        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var existingProcessIds = GetAllWeChatProcesses()
            .Select(process => process.Id)
            .ToHashSet();

        var launchContext = new WeChatLaunchContext
        {
            ExecutablePath = executablePath,
            LaunchMode = launchMode,
            CommandTemplate = commandTemplate ?? string.Empty,
            AccountSlot = accountSlot
        };

        var strategy = launchMode switch
        {
            WeChatLaunchMode.CommandTemplate => _commandTemplateLaunchStrategy,
            _ => _launchStrategy
        };

        await strategy.LaunchAsync(launchContext, cancellationToken);

        var process = await WaitForNewProcessAsync(existingProcessIds, cancellationToken);
        if (process is null)
        {
            return null;
        }

        IntPtr handle = IntPtr.Zero;
        string title = string.Empty;

        try
        {
            process.Refresh();
            handle = process.MainWindowHandle;
            title = process.MainWindowTitle;
        }
        catch
        {
        }

        return new WeChatInstance
        {
            ProcessId = process.Id,
            MainWindowHandle = handle,
            WindowTitle = string.IsNullOrWhiteSpace(title) ? "新启动的微信实例" : title,
            DisplayName = BuildDisplayName(null, title, process.Id),
            IsManagedLaunch = true
        };
    }

    public string? ResolveExecutablePath(string? executablePathOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(executablePathOverride) && System.IO.File.Exists(executablePathOverride))
        {
            return executablePathOverride;
        }

        return CandidateInstallPaths.FirstOrDefault(System.IO.File.Exists);
    }

    public IReadOnlyList<(IntPtr Handle, int ProcessId, string Title)> FindAllVisibleWeChatWindows()
    {
        return FindWeChatWindows(visibleOnly: true);
    }

    public IReadOnlyList<(IntPtr Handle, int ProcessId, string Title)> FindAllWeChatTopLevelWindows()
    {
        return FindWeChatWindows(visibleOnly: false);
    }

    private IReadOnlyList<(IntPtr Handle, int ProcessId, string Title)> FindWeChatWindows(bool visibleOnly)
    {
        var result = new List<(IntPtr Handle, int ProcessId, string Title)>();
        var processIds = GetAllWeChatProcesses().Select(p => p.Id).ToHashSet();

        if (processIds.Count == 0)
        {
            return result;
        }

        Win32Methods.EnumWindows((hwnd, _) =>
        {
            Win32Methods.GetWindowThreadProcessId(hwnd, out var windowPid);
            if (processIds.Contains((int)windowPid) && Win32Methods.IsWindow(hwnd))
            {
                if (visibleOnly && !Win32Methods.IsWindowVisible(hwnd))
                {
                    return true;
                }

                var style = Win32Methods.GetWindowLongPtr(hwnd, Win32Methods.GwlStyle).ToInt64();
                if ((style & Win32Methods.WsChild) == 0)
                {
                    var title = Win32Methods.GetWindowTitle(hwnd);
                    result.Add((hwnd, (int)windowPid, title));
                }
            }
            return true;
        }, IntPtr.Zero);

        return result;
    }

    private static string BuildDisplayName(int? index, string? title, int processId)
    {
        var prefix = index.HasValue ? $"微信 {index.Value}" : "微信实例";
        if (!string.IsNullOrWhiteSpace(title))
        {
            return $"{prefix} - {title}";
        }

        return $"{prefix} - PID {processId}";
    }

    private static List<Process> GetAllWeChatProcesses()
    {
        return CandidateProcessNames
            .SelectMany(Process.GetProcessesByName)
            .GroupBy(process => process.Id)
            .Select(group => group.First())
            .ToList();
    }

    private static async Task<Process?> WaitForNewProcessAsync(ISet<int> existingProcessIds, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var newProcess = GetAllWeChatProcesses()
                .Where(process => !existingProcessIds.Contains(process.Id))
                .Select(process =>
                {
                    try
                    {
                        return new { Process = process, SortTime = process.StartTime };
                    }
                    catch
                    {
                        return null;
                    }
                })
                .Where(item => item is not null)
                .OrderByDescending(item => item!.SortTime)
                .Select(item => item!.Process)
                .FirstOrDefault();

            if (newProcess is not null)
            {
                return newProcess;
            }

            await Task.Delay(500, cancellationToken);
        }

        return null;
    }
}
