using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using WeixinMultiManager.Models;
using WeixinMultiManager.Native;
using WeixinMultiManager.Services;

namespace WeixinMultiManager;

public partial class MainWindow : System.Windows.Window
{
    private static readonly string[] WeChatProcessNames = { "Weixin", "WeChat" };

    private readonly ObservableCollection<WeChatAccountSlot> _accountSlots = new();
    private readonly AppSettingsStore _settingsStore = new();
    private readonly WeChatProcessManager _processManager = new();
    private readonly DispatcherTimer _fallbackTimer;
    private readonly Dictionary<int, bool> _pidCache = new();
    private readonly Dictionary<int, WeChatInstance> _runningInstances = new();

    private AppSettings _settings = new();
    private bool _isBusy;

    public MainWindow()
    {
        InitializeComponent();
        AccountListBox.ItemsSource = _accountSlots;

        _fallbackTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _fallbackTimer.Tick += FallbackTimer_Tick;
    }

    // ── Window lifecycle ──

    private async void Window_Loaded(object sender, System.Windows.RoutedEventArgs e)
    {
        await LoadSettingsAsync();
        _fallbackTimer.Start();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _fallbackTimer.Stop();

        foreach (var slot in _accountSlots)
        {
            slot.WindowHost.Detach();
        }

        try
        {
            _settingsStore.Save(_settings);
        }
        catch
        {
        }
    }

    // ── Per-account panel management ──

    private void CreatePanelForSlot(WeChatAccountSlot slot)
    {
        var panel = new System.Windows.Forms.Panel();
        var formsHost = new WindowsFormsHost
        {
            Child = panel,
            Visibility = System.Windows.Visibility.Collapsed
        };

        PreviewHostGrid.Children.Add(formsHost);

        slot.HostPanel = panel;
        slot.FormsHost = formsHost;
        slot.WindowHost = new WeChatWindowHost();

        panel.Resize += (_, _) =>
        {
            if (slot.HostPanel is not null)
            {
                slot.WindowHost.Resize(slot.HostPanel.Handle);
            }
        };
    }

    private void RemovePanelForSlot(WeChatAccountSlot slot)
    {
        slot.WindowHost.Detach();

        if (slot.FormsHost is not null)
        {
            PreviewHostGrid.Children.Remove(slot.FormsHost);
            slot.FormsHost = null;
        }

        slot.HostPanel = null;
    }

    private void SwitchToAccount(WeChatAccountSlot? account)
    {
        foreach (var slot in _accountSlots)
        {
            if (slot.FormsHost is not null)
            {
                slot.FormsHost.Visibility = slot == account
                    ? System.Windows.Visibility.Visible
                    : System.Windows.Visibility.Collapsed;
            }
        }

        EmptyStateOverlay.Visibility =
            account is not null && (account.WindowHost.IsAttachedAndValid || account.WindowHost.IsEmbedded)
                ? System.Windows.Visibility.Collapsed
                : System.Windows.Visibility.Visible;

        if (account is not null && account.WindowHost.EmbeddedWindow != IntPtr.Zero)
        {
            Win32Methods.SetFocus(account.WindowHost.EmbeddedWindow);
        }

        UpdateSelectedAccountSummary();
    }

    // ── Window scoring ──

    private static bool IsWeChatPid(int pid, Dictionary<int, bool> cache)
    {
        if (cache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

        bool result;
        try
        {
            var proc = Process.GetProcessById(pid);
            result = WeChatProcessNames.Any(n =>
                string.Equals(n, proc.ProcessName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            result = false;
        }

        if (cache.Count > 500)
        {
            cache.Clear();
        }

        cache[pid] = result;
        return result;
    }

    private static int ScoreWindow(IntPtr hwnd, int processId, string title, HashSet<int> weChatPids)
    {
        var className = Win32Methods.GetWindowClassName(hwnd);

        if (className.Contains("Tray", StringComparison.OrdinalIgnoreCase) &&
            className.Contains("Window", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (className.Contains("WxTrayIconMessageWindow", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (title.Contains("截图", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("capture", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("screenshot", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (className.Contains("ScreenCapture", StringComparison.OrdinalIgnoreCase) ||
            className.Contains("SnipWnd", StringComparison.OrdinalIgnoreCase) ||
            className.Contains("CaptureWnd", StringComparison.OrdinalIgnoreCase))
        {
            return -1;
        }

        if (!Win32Methods.GetClientRect(hwnd, out var clientRect))
        {
            return -1;
        }

        var cw = Math.Max(0, clientRect.Right - clientRect.Left);
        var ch = Math.Max(0, clientRect.Bottom - clientRect.Top);

        if (cw < 100 || ch < 100)
        {
            return -1;
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return -1;
        }

        var score = 0;

        if (title.Contains("微信", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("Weixin", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("WeChat", StringComparison.OrdinalIgnoreCase))
        {
            score += 100;
        }

        if (Win32Methods.IsWindowVisible(hwnd))
        {
            score += 50;
        }

        if (Win32Methods.GetWindowRect(hwnd, out var screenRect))
        {
            var sw = screenRect.Right - screenRect.Left;
            var sh = screenRect.Bottom - screenRect.Top;
            if (sw > 0 && sh > 0 && screenRect.Left > -10000 && screenRect.Top > -10000)
            {
                score += 30;
            }
        }

        if (className.Contains("LoginWnd", StringComparison.OrdinalIgnoreCase) ||
            className.Contains("MainWnd", StringComparison.OrdinalIgnoreCase))
        {
            score += 200;
        }

        if (Win32Methods.HasVisibleOwnedWindows(hwnd, weChatPids))
        {
            score -= 500;
        }

        if (Win32Methods.GetOwner(hwnd) != IntPtr.Zero)
        {
            score += 60;
        }

        Debug.WriteLine($"[WxScore] hwnd=0x{hwnd:X} pid={processId} class={className} " +
                         $"title=\"{title}\" size={cw}x{ch} score={score}");

        return score;
    }

    private IntPtr FindBestWindowForPid(int pid, IntPtr excludeHwnd)
    {
        var allWindows = _processManager.FindAllWeChatTopLevelWindows();
        var weChatPids = allWindows.Select(w => w.ProcessId).Distinct().ToHashSet();

        var best = allWindows
            .Where(w => w.ProcessId == pid)
            .Where(w => w.Handle != excludeHwnd)
            .Select(w => (w.Handle, w.ProcessId, w.Title, Score: ScoreWindow(w.Handle, w.ProcessId, w.Title, weChatPids)))
            .Where(w => w.Score > 0)
            .OrderByDescending(w => w.Score)
            .ThenByDescending(w =>
            {
                Win32Methods.GetClientRect(w.Handle, out var r);
                return (r.Right - r.Left) * (r.Bottom - r.Top);
            })
            .FirstOrDefault();

        if (best.Handle != IntPtr.Zero)
        {
            Debug.WriteLine($"[WxScore] >>> PID {pid} selected hwnd=0x{best.Handle:X} score={best.Score}");
        }

        return best.Handle;
    }

    // ── Fallback timer: per-slot embed loop ──

    private void FallbackTimer_Tick(object? sender, EventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        foreach (var slot in _accountSlots)
        {
            if (slot.HostPanel is null)
            {
                continue;
            }

            var pid = slot.CurrentProcessId ?? slot.LastProcessId;
            if (!pid.HasValue)
            {
                continue;
            }

            var panelIsShown = slot.FormsHost?.Visibility == System.Windows.Visibility.Visible;

            if (slot.WindowHost.IsEmbedded && !panelIsShown)
            {
                continue;
            }

            slot.WindowHost.ClearIfInvalid();

            if (slot.WindowHost.IsAttachedAndValid)
            {
                if (slot.WindowHost.IsCentered &&
                    Win32Methods.GetClientRect(slot.WindowHost.EmbeddedWindow, out var rect))
                {
                    var w = rect.Right - rect.Left;
                    var h = rect.Bottom - rect.Top;
                    if (w >= 650 || h >= 650)
                    {
                        slot.WindowHost.SwitchToFill();
                        slot.WindowHost.Resize(slot.HostPanel.Handle);

                        if (!slot.HasAvatarImage)
                        {
                            Dispatcher.InvokeAsync(async () =>
                            {
                                await Task.Delay(2000);
                                TryExtractAccountInfo(slot);
                            });
                        }
                    }
                }

                var title = Win32Methods.GetWindowTitle(slot.WindowHost.EmbeddedWindow);
                var unread = WeChatInfoExtractor.ParseUnreadFromTitle(title);
                if (unread != slot.UnreadCount)
                {
                    slot.UnreadCount = unread;
                    AccountListBox.Items.Refresh();
                }

                continue;
            }

            if (slot.WindowHost.EmbeddedWindow != IntPtr.Zero)
            {
                if (!Win32Methods.IsWindow(slot.WindowHost.EmbeddedWindow))
                {
                    slot.WindowHost.DetachSilent();
                }
                else
                {
                    continue;
                }
            }

            var bestHwnd = FindBestWindowForPid(pid.Value, slot.WindowHost.EmbeddedWindow);
            if (bestHwnd == IntPtr.Zero)
            {
                continue;
            }

            var attached = slot.WindowHost.AttachToHost(bestHwnd, slot.HostPanel.Handle);
            if (attached)
            {
                slot.CurrentWindowHandle = bestHwnd;
                slot.CurrentWindowTitle = Win32Methods.GetWindowTitle(bestHwnd);
                slot.RuntimeStatus = $"\u8fd0\u884c\u4e2d \u00b7 PID {pid}";

                Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(200);
                    if (slot.HostPanel is not null)
                    {
                        slot.WindowHost.Resize(slot.HostPanel.Handle);
                    }

                    if (slot == SelectedAccount)
                    {
                        EmptyStateOverlay.Visibility = System.Windows.Visibility.Collapsed;
                        UpdateSelectedAccountSummary();
                    }
                });

                Debug.WriteLine($"[Embed] Attached hwnd=0x{bestHwnd:X} to slot {slot.DisplayName}");
            }
        }
    }

    private void TryExtractAccountInfo(WeChatAccountSlot slot)
    {
        if (slot.WindowHost.EmbeddedWindow == IntPtr.Zero)
        {
            return;
        }

        if (slot.FormsHost?.Visibility != System.Windows.Visibility.Visible)
        {
            SetStatus("\u8bf7\u5148\u5207\u6362\u5230\u8be5\u8d26\u53f7\u518d\u63a2\u6d4b");
            return;
        }

        SetStatus($"\u6b63\u5728\u63a2\u6d4b {slot.DisplayName} \u7684\u5934\u50cf...");

        var avatar = WeChatInfoExtractor.CaptureAvatarFromScreen(slot.WindowHost.EmbeddedWindow);

        if (avatar is not null)
        {
            slot.AvatarImage = avatar;
            RefreshAccountList();
            SetStatus($"\u5df2\u6355\u83b7 {slot.DisplayName} \u7684\u5934\u50cf\uff01\u8c03\u8bd5\u56fe\u7247\u5df2\u4fdd\u5b58\u5230 %LocalAppData%\\WeixinMultiManager\\avatar_debug.png");
        }
        else
        {
            SetStatus($"\u672a\u80fd\u6355\u83b7\u5934\u50cf\uff0c\u8c03\u8bd5\u56fe\u7247\u5df2\u4fdd\u5b58\u5230 %LocalAppData%\\WeixinMultiManager\\avatar_debug.png");
        }
    }

    private void SetAvatarFromFile(WeChatAccountSlot slot)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif|所有文件|*.*",
            Title = $"选择 {slot.DisplayName} 的头像"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var destDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WeixinMultiManager", "avatars");
        System.IO.Directory.CreateDirectory(destDir);

        var destFile = System.IO.Path.Combine(destDir, $"{slot.Id}.png");

        try
        {
            System.IO.File.Copy(dialog.FileName, destFile, overwrite: true);
            slot.AvatarPath = destFile;
            slot.AvatarImage = WeChatInfoExtractor.LoadAvatarFromFile(destFile);

            _ = PersistSettingsAsync();
            RefreshAccountList();
            SetStatus($"已设置 {slot.DisplayName} 的头像");
        }
        catch (Exception ex)
        {
            SetStatus($"设置头像失败: {ex.Message}");
        }
    }

    private static void LoadAvatarForSlot(WeChatAccountSlot slot)
    {
        if (!string.IsNullOrWhiteSpace(slot.AvatarPath))
        {
            slot.AvatarImage = WeChatInfoExtractor.LoadAvatarFromFile(slot.AvatarPath);
        }
    }

    // ── UI event handlers ──

    private void SettingsToggle_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (SettingsPanel.Visibility == System.Windows.Visibility.Collapsed)
        {
            SettingsPanel.Visibility = System.Windows.Visibility.Visible;
            SettingsArrow.Text = "▾";
        }
        else
        {
            SettingsPanel.Visibility = System.Windows.Visibility.Collapsed;
            SettingsArrow.Text = "▸";
        }
    }

    private async void BrowsePathButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Weixin.exe / WeChat.exe|Weixin.exe;WeChat.exe|Executable Files (*.exe)|*.exe",
            Title = "选择微信程序"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        WeChatPathTextBox.Text = dialog.FileName;
        await SaveConfiguredPathAsync();
    }

    private async void SavePathButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        await SaveConfiguredPathAsync();
    }

    private async void SaveLaunchStrategyButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        await SaveLaunchStrategyAsync();
    }

    private async void AddAccountButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        var slot = new WeChatAccountSlot
        {
            DisplayName = $"微信 {_accountSlots.Count + 1}"
        };

        _settings.AccountSlots.Add(slot);
        _accountSlots.Add(slot);

        CreatePanelForSlot(slot);

        AccountListBox.SelectedItem = slot;
        RefreshAccountList();
        UpdatePanelVisibility();
        SwitchToAccount(slot);

        try
        {
            SetBusy(true, $"正在启动 {slot.DisplayName}...");
            var pathSaved = await SaveConfiguredPathAsync(silent: true);
            var strategySaved = await SaveLaunchStrategyAsync(silent: true);

            if (!pathSaved || !strategySaved)
            {
                return;
            }

            var instance = await _processManager.LaunchManagedInstanceAsync(
                _settings.LaunchMode,
                _settings.WeChatExecutablePath,
                _settings.LauncherCommandTemplate,
                slot);

            if (instance is not null)
            {
                _pidCache[instance.ProcessId] = true;
                slot.LastProcessId = instance.ProcessId;
                slot.CurrentProcessId = instance.ProcessId;
                slot.LastKnownWindowTitle = instance.WindowTitle;
                slot.LastLaunchedAt = DateTime.Now;
            }

            await PersistSettingsAsync();
            RefreshAccountList();
            UpdateSelectedAccountSummary();
            SetStatus(instance is not null
                ? $"已启动 {slot.DisplayName}，PID: {instance.ProcessId}"
                : $"已添加 {slot.DisplayName}，微信未能自动启动，请检查设置中的路径。");
        }
        catch (Exception exception)
        {
            SetStatus($"启动失败: {exception.Message}");
        }
        finally
        {
            SetBusy(false);
        }

        if (slot.CurrentProcessId.HasValue && slot.HostPanel is not null)
        {
            SwitchToAccount(slot);
            UpdateLayout();

            for (var attempt = 1; attempt <= 10; attempt++)
            {
                await Task.Delay(500);

                if (slot.WindowHost.IsAttachedAndValid)
                {
                    EmptyStateOverlay.Visibility = System.Windows.Visibility.Collapsed;
                    SetStatus($"\u5df2\u81ea\u52a8\u5d4c\u5165 {slot.DisplayName}");
                    break;
                }

                var panelHandle = slot.HostPanel.Handle;
                var panelValid = Win32Methods.IsWindow(panelHandle);
                var hwnd = FindBestWindowForPid(slot.CurrentProcessId.Value, IntPtr.Zero);

                if (hwnd == IntPtr.Zero)
                {
                    SetStatus($"[{attempt}/10] \u7b49\u5f85 {slot.DisplayName} \u7684\u7a97\u53e3\u51fa\u73b0...");
                    continue;
                }

                var ok = slot.WindowHost.AttachToHost(hwnd, panelHandle);

                if (ok)
                {
                    slot.CurrentWindowHandle = hwnd;
                    EmptyStateOverlay.Visibility = System.Windows.Visibility.Collapsed;
                    UpdateSelectedAccountSummary();

                    await Task.Delay(200);
                    slot.WindowHost.Resize(panelHandle);

                    SetStatus($"\u5df2\u5d4c\u5165 {slot.DisplayName}");
                    break;
                }

                SetStatus($"[{attempt}/10] \u5d4c\u5165\u5931\u8d25\uff0c\u5c06\u91cd\u8bd5...");
            }
        }
    }

    private void DetectInfoButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (SelectedAccount is not null)
        {
            TryExtractAccountInfo(SelectedAccount);
        }
    }

    private void SetAvatarButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (SelectedAccount is not null)
        {
            SetAvatarFromFile(SelectedAccount);
        }
    }

    private void SaveAccountButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (SelectedAccount is null)
        {
            return;
        }

        AccountNameTextBox.Text = SelectedAccount.DisplayName;
        AccountNameTextBox.Visibility = System.Windows.Visibility.Visible;
        AccountNameTextBox.Focus();
        AccountNameTextBox.SelectAll();

        AccountNameTextBox.KeyDown += OnRenameKeyDown;

        void OnRenameKeyDown(object s, System.Windows.Input.KeyEventArgs args)
        {
            if (args.Key == System.Windows.Input.Key.Enter)
            {
                AccountNameTextBox.KeyDown -= OnRenameKeyDown;
                var newName = AccountNameTextBox.Text.Trim();
                AccountNameTextBox.Visibility = System.Windows.Visibility.Collapsed;

                if (!string.IsNullOrWhiteSpace(newName))
                {
                    SelectedAccount.DisplayName = newName;
                    _ = PersistSettingsAsync();
                    RefreshAccountList();
                    UpdateSelectedAccountSummary();
                    SetStatus($"已重命名为: {newName}");
                }

                args.Handled = true;
            }
            else if (args.Key == System.Windows.Input.Key.Escape)
            {
                AccountNameTextBox.KeyDown -= OnRenameKeyDown;
                AccountNameTextBox.Visibility = System.Windows.Visibility.Collapsed;
                args.Handled = true;
            }
        }
    }

    private async void DeleteAccountButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (SelectedAccount is null)
        {
            SetStatus("请先选择要删除的账号。");
            return;
        }

        var account = SelectedAccount;
        var accountName = account.DisplayName;
        var result = System.Windows.MessageBox.Show(
            $"确定删除账号 [{accountName}] 吗？\n关联的微信进程不会被关闭。",
            "删除账号",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        RemovePanelForSlot(account);

        _settings.AccountSlots.Remove(account);
        _accountSlots.Remove(account);

        if (_accountSlots.Count > 0)
        {
            AccountListBox.SelectedIndex = 0;
        }

        await PersistSettingsAsync();
        RefreshAccountList();
        UpdatePanelVisibility();

        if (SelectedAccount is not null)
        {
            SwitchToAccount(SelectedAccount);
        }

        SetStatus($"已删除账号: {accountName}");
    }

    private async void AttachSelectedAccount_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        var slot = SelectedAccount;
        if (slot?.HostPanel is null)
        {
            return;
        }

        slot.WindowHost.DetachSilent();
        SetStatus($"\u6b63\u5728\u91cd\u65b0\u6355\u83b7 {slot.DisplayName}...");

        await Task.Delay(300);

        var pid = slot.CurrentProcessId ?? slot.LastProcessId;
        if (!pid.HasValue)
        {
            return;
        }

        var hwnd = FindBestWindowForPid(pid.Value, IntPtr.Zero);
        if (hwnd != IntPtr.Zero)
        {
            var ok = slot.WindowHost.AttachToHost(hwnd, slot.HostPanel.Handle);
            if (ok)
            {
                slot.CurrentWindowHandle = hwnd;
                await Task.Delay(200);
                slot.WindowHost.Resize(slot.HostPanel.Handle);
                EmptyStateOverlay.Visibility = System.Windows.Visibility.Collapsed;
                SetStatus($"\u5df2\u91cd\u65b0\u5d4c\u5165 {slot.DisplayName}");
            }
        }
    }

    private void RefreshInstances_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        RefreshAccountList();
        UpdateSelectedAccountSummary();
        SetStatus($"已刷新，当前管理 {_accountSlots.Count} 个账号。");
    }

    private async void CloseAllInstances_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_isBusy)
        {
            return;
        }

        var result = System.Windows.MessageBox.Show(
            "这会关闭当前本机运行的全部微信。是否继续？",
            "关闭全部微信",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (result != System.Windows.MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            SetBusy(true, "正在关闭全部微信...");

            foreach (var slot in _accountSlots)
            {
                slot.WindowHost.Detach();
                slot.CurrentProcessId = null;
                slot.CurrentWindowHandle = IntPtr.Zero;
                slot.CurrentWindowTitle = string.Empty;
                slot.RuntimeStatus = "未启动";
            }

            var success = await _processManager.CloseAllAsync(TimeSpan.FromSeconds(5));

            _runningInstances.Clear();
            _pidCache.Clear();
            RefreshAccountList();
            UpdateSelectedAccountSummary();

            if (SelectedAccount is not null)
            {
                EmptyStateOverlay.Visibility = System.Windows.Visibility.Visible;
            }

            SetStatus(success ? "已关闭全部微信。" : "部分微信进程未能关闭，请稍后重试。");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void AccountListBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        SwitchToAccount(SelectedAccount);
    }

    // ── Internal helpers ──

    private WeChatAccountSlot? SelectedAccount => AccountListBox.SelectedItem as WeChatAccountSlot;

    private async Task LoadSettingsAsync()
    {
        _settings = await _settingsStore.LoadAsync();

        _settings.AccountSlots.Clear();
        _accountSlots.Clear();

        WeChatPathTextBox.Text = string.IsNullOrWhiteSpace(_settings.WeChatExecutablePath)
            ? _processManager.ResolveExecutablePath() ?? string.Empty
            : _settings.WeChatExecutablePath;
        LaunchModeComboBox.SelectedIndex = _settings.LaunchMode == WeChatLaunchMode.CommandTemplate ? 1 : 0;
        LauncherCommandTemplateTextBox.Text = _settings.LauncherCommandTemplate;

        await PersistSettingsAsync();
        RefreshAccountList();
    }

    private async Task<bool> SaveConfiguredPathAsync(bool silent = false)
    {
        var path = WeChatPathTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(path) && !System.IO.File.Exists(path))
        {
            SetStatus("配置的微信路径不存在，请重新选择 Weixin.exe 或 WeChat.exe。");
            return false;
        }

        _settings.WeChatExecutablePath = path;
        await PersistSettingsAsync();

        if (!silent)
        {
            SetStatus(string.IsNullOrWhiteSpace(path)
                ? "已清空自定义微信路径，将优先使用自动探测。"
                : "已保存微信程序路径。");
        }

        return true;
    }

    private async Task<bool> SaveLaunchStrategyAsync(bool silent = false)
    {
        _settings.LaunchMode = GetSelectedLaunchMode();
        _settings.LauncherCommandTemplate = LauncherCommandTemplateTextBox.Text.Trim();

        if (_settings.LaunchMode == WeChatLaunchMode.CommandTemplate &&
            string.IsNullOrWhiteSpace(_settings.LauncherCommandTemplate))
        {
            SetStatus("命令模板启动模式下，必须填写启动命令模板。");
            return false;
        }

        await PersistSettingsAsync();

        if (!silent)
        {
            SetStatus(_settings.LaunchMode == WeChatLaunchMode.CommandTemplate
                ? "已保存命令模板启动策略。"
                : "已保存普通启动策略。");
        }

        return true;
    }

    private async Task PersistSettingsAsync()
    {
        await _settingsStore.SaveAsync(_settings);
    }

    private void UpdateSelectedAccountSummary()
    {
        if (SelectedAccount is null)
        {
            SelectedAccountTitleTextBlock.Text = "窗口预览区";
            SelectedAccountMetaTextBlock.Text = "请选择左侧账号";
            return;
        }

        SelectedAccountTitleTextBlock.Text = SelectedAccount.DisplayName;
        SelectedAccountMetaTextBlock.Text = SelectedAccount.StatusText;
    }

    private void RefreshAccountList()
    {
        var selected = AccountListBox.SelectedItem;
        AccountListBox.Items.Refresh();
        if (selected is not null && _accountSlots.Contains((WeChatAccountSlot)selected))
        {
            AccountListBox.SelectedItem = selected;
        }

        AccountListEmptyState.Visibility = _accountSlots.Count == 0
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
        UpdatePanelVisibility();
    }

    private void UpdatePanelVisibility()
    {
        if (_accountSlots.Count == 0)
        {
            WelcomeOverlay.Visibility = System.Windows.Visibility.Visible;
            PreviewPanel.Visibility = System.Windows.Visibility.Collapsed;
        }
        else
        {
            WelcomeOverlay.Visibility = System.Windows.Visibility.Collapsed;
            PreviewPanel.Visibility = System.Windows.Visibility.Visible;
        }
    }

    private void SetBusy(bool isBusy, string? status = null)
    {
        _isBusy = isBusy;
        SetControlsEnabled(!isBusy);

        if (!string.IsNullOrWhiteSpace(status))
        {
            SetStatus(status);
        }
    }

    private void SetControlsEnabled(bool enabled)
    {
        AddAccountButton.IsEnabled = enabled;
        SaveAccountButton.IsEnabled = enabled;
        DeleteAccountButton.IsEnabled = enabled;
        AttachButton.IsEnabled = enabled;
        RefreshButton.IsEnabled = enabled;
        CloseAllButton.IsEnabled = enabled;
        AccountListBox.IsEnabled = enabled;
        BrowsePathButton.IsEnabled = enabled;
        SavePathButton.IsEnabled = enabled;
        LaunchModeComboBox.IsEnabled = enabled;
        LauncherCommandTemplateTextBox.IsEnabled = enabled;
        SaveLaunchStrategyButton.IsEnabled = enabled;
    }

    private void SetStatus(string text)
    {
        StatusTextBlock.Text = text;
    }

    private WeChatLaunchMode GetSelectedLaunchMode()
    {
        return LaunchModeComboBox.SelectedIndex == 1
            ? WeChatLaunchMode.CommandTemplate
            : WeChatLaunchMode.Standard;
    }
}
