using WeixinMultiManager.Native;

namespace WeixinMultiManager.Services;

public sealed class WeChatWindowHost
{
    private const int Bleed = 8;
    private const int SmallWindowThreshold = 650;

    private IntPtr _embeddedWindow;
    private IntPtr _originalStyle;
    private IntPtr _originalExStyle;

    private bool _centered;
    private int _centeredWidth;
    private int _centeredHeight;

    public IntPtr EmbeddedWindow => _embeddedWindow;

    public bool IsCentered => _centered;

    public bool IsEmbedded =>
        _embeddedWindow != IntPtr.Zero && Win32Methods.IsWindow(_embeddedWindow);

    public bool IsAttachedAndValid =>
        IsEmbedded && Win32Methods.IsWindowVisible(_embeddedWindow);

    public bool ClearIfInvalid()
    {
        if (_embeddedWindow != IntPtr.Zero && !Win32Methods.IsWindow(_embeddedWindow))
        {
            ClearState();
            return true;
        }

        return false;
    }

    public static void HideWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && Win32Methods.IsWindow(hwnd))
        {
            Win32Methods.ShowWindow(hwnd, Win32Methods.SwHide);
        }
    }

    public bool AttachToHost(IntPtr weChatWindow, IntPtr hostHandle)
    {
        if (weChatWindow == IntPtr.Zero || hostHandle == IntPtr.Zero)
        {
            return false;
        }

        if (!Win32Methods.IsWindow(weChatWindow) || !Win32Methods.IsWindow(hostHandle))
        {
            return false;
        }

        if (_embeddedWindow != IntPtr.Zero && _embeddedWindow != weChatWindow)
        {
            DetachSilent();
        }

        if (Win32Methods.IsIconic(weChatWindow))
        {
            Win32Methods.ShowWindow(weChatWindow, Win32Methods.SwRestore);
        }

        Win32Methods.ShowWindow(weChatWindow, Win32Methods.SwHide);

        Win32Methods.GetClientRect(weChatWindow, out var preRect);
        var preW = preRect.Right - preRect.Left;
        var preH = preRect.Bottom - preRect.Top;

        _originalStyle = Win32Methods.GetWindowLongPtr(weChatWindow, Win32Methods.GwlStyle);
        _originalExStyle = Win32Methods.GetWindowLongPtr(weChatWindow, Win32Methods.GwlExStyle);

        var newStyle = (_originalStyle.ToInt64()
            & ~Win32Methods.WsPopup
            & ~Win32Methods.WsCaption
            & ~Win32Methods.WsThickFrame
            & ~Win32Methods.WsBorder)
            | Win32Methods.WsChild
            | Win32Methods.WsVisible;
        Win32Methods.SetWindowLongPtr(weChatWindow, Win32Methods.GwlStyle, new IntPtr(newStyle));

        var newExStyle = _originalExStyle.ToInt64()
            & ~Win32Methods.WsExClientEdge
            & ~Win32Methods.WsExWindowEdge
            & ~Win32Methods.WsExDlgModalFrame
            & ~Win32Methods.WsExStaticEdge;
        Win32Methods.SetWindowLongPtr(weChatWindow, Win32Methods.GwlExStyle, new IntPtr(newExStyle));

        Win32Methods.SetParent(weChatWindow, hostHandle);
        _embeddedWindow = weChatWindow;

        Win32Methods.SetWindowPos(
            weChatWindow, IntPtr.Zero,
            0, 0, 0, 0,
            Win32Methods.SwpNoZOrder | Win32Methods.SwpNoActivate |
            Win32Methods.SwpFrameChanged | 0x0001 | 0x0002);

        if (preW > 0 && preH > 0 &&
            preW < SmallWindowThreshold && preH < SmallWindowThreshold)
        {
            _centered = true;
            _centeredWidth = preW;
            _centeredHeight = preH;
        }
        else
        {
            _centered = false;
        }

        ApplyLayout(hostHandle);
        Win32Methods.ShowWindow(weChatWindow, Win32Methods.SwShow);
        Win32Methods.SetFocus(weChatWindow);

        return true;
    }

    public void SwitchToFill()
    {
        _centered = false;
    }

    public void ForceShow(IntPtr hostHandle)
    {
        if (_embeddedWindow == IntPtr.Zero || !Win32Methods.IsWindow(_embeddedWindow))
        {
            return;
        }

        if (Win32Methods.IsIconic(_embeddedWindow))
        {
            Win32Methods.ShowWindow(_embeddedWindow, Win32Methods.SwRestore);
        }

        _centered = false;
        Win32Methods.ShowWindow(_embeddedWindow, Win32Methods.SwShow);
        ApplyLayout(hostHandle);
        Win32Methods.SetFocus(_embeddedWindow);
    }

    public void Resize(IntPtr hostHandle)
    {
        if (_embeddedWindow == IntPtr.Zero || hostHandle == IntPtr.Zero)
        {
            return;
        }

        if (!Win32Methods.IsWindow(_embeddedWindow))
        {
            return;
        }

        ApplyLayout(hostHandle);
    }

    public void Detach()
    {
        if (_embeddedWindow == IntPtr.Zero || !Win32Methods.IsWindow(_embeddedWindow))
        {
            ClearState();
            return;
        }

        Win32Methods.SetParent(_embeddedWindow, IntPtr.Zero);
        RestoreStyles();
        Win32Methods.ShowWindow(_embeddedWindow, Win32Methods.SwShow);
        ClearState();
    }

    public void DetachSilent()
    {
        if (_embeddedWindow == IntPtr.Zero || !Win32Methods.IsWindow(_embeddedWindow))
        {
            ClearState();
            return;
        }

        Win32Methods.ShowWindow(_embeddedWindow, Win32Methods.SwHide);
        Win32Methods.SetParent(_embeddedWindow, IntPtr.Zero);
        RestoreStyles();
        ClearState();
    }

    private void ApplyLayout(IntPtr hostHandle)
    {
        if (!Win32Methods.GetClientRect(hostHandle, out var hostRect))
        {
            return;
        }

        var hostW = Math.Max(0, hostRect.Right - hostRect.Left);
        var hostH = Math.Max(0, hostRect.Bottom - hostRect.Top);

        if (hostW <= 0 || hostH <= 0)
        {
            return;
        }

        if (_centered && _centeredWidth > 0 && _centeredHeight > 0)
        {
            var x = Math.Max(0, (hostW - _centeredWidth) / 2);
            var y = Math.Max(0, (hostH - _centeredHeight) / 2);
            Win32Methods.MoveWindow(_embeddedWindow, x, y, _centeredWidth, _centeredHeight, true);
        }
        else
        {
            Win32Methods.MoveWindow(_embeddedWindow, -Bleed, -Bleed, hostW + Bleed * 2, hostH + Bleed * 2, true);
        }
    }

    private void RestoreStyles()
    {
        if (_originalStyle != IntPtr.Zero)
        {
            Win32Methods.SetWindowLongPtr(_embeddedWindow, Win32Methods.GwlStyle, _originalStyle);
        }

        if (_originalExStyle != IntPtr.Zero)
        {
            Win32Methods.SetWindowLongPtr(_embeddedWindow, Win32Methods.GwlExStyle, _originalExStyle);
        }
    }

    private void ClearState()
    {
        _embeddedWindow = IntPtr.Zero;
        _originalStyle = IntPtr.Zero;
        _originalExStyle = IntPtr.Zero;
        _centered = false;
        _centeredWidth = 0;
        _centeredHeight = 0;
    }
}
