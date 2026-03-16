using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Media.Imaging;
using WeixinMultiManager.Native;

namespace WeixinMultiManager.Services;

public static class WeChatInfoExtractor
{
    public static BitmapSource? CaptureAvatarFromScreen(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !Win32Methods.IsWindow(hwnd))
        {
            return null;
        }

        if (!Win32Methods.GetWindowRect(hwnd, out var windowRect))
        {
            return null;
        }

        var windowW = windowRect.Right - windowRect.Left;
        var windowH = windowRect.Bottom - windowRect.Top;

        if (windowW < 300 || windowH < 300)
        {
            return null;
        }

        var screenX = windowRect.Left + 5;
        var screenY = windowRect.Top + 38;
        var size = 40;

        Debug.WriteLine($"[Avatar] Window at ({windowRect.Left},{windowRect.Top}) {windowW}x{windowH}, " +
                         $"capturing ({screenX},{screenY}) {size}x{size}");

        try
        {
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(screenX, screenY, 0, 0, new Size(size, size), CopyPixelOperation.SourceCopy);
            }

            var colorVariance = 0;
            var firstPixel = bmp.GetPixel(size / 2, size / 2);
            for (var py = 4; py < size - 4; py += 2)
            {
                for (var px = 4; px < size - 4; px += 2)
                {
                    var pixel = bmp.GetPixel(px, py);
                    colorVariance += Math.Abs(pixel.R - firstPixel.R) +
                                     Math.Abs(pixel.G - firstPixel.G) +
                                     Math.Abs(pixel.B - firstPixel.B);
                }
            }

            Debug.WriteLine($"[Avatar] Color variance: {colorVariance}");

            if (colorVariance < 300)
            {
                return null;
            }

            var debugPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WeixinMultiManager", "avatar_debug.png");
            Directory.CreateDirectory(Path.GetDirectoryName(debugPath)!);
            bmp.Save(debugPath, ImageFormat.Png);
            Debug.WriteLine($"[Avatar] Saved debug image to {debugPath}");

            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.StreamSource = ms;
            bitmapImage.EndInit();
            bitmapImage.Freeze();

            return bitmapImage;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Avatar] Error: {ex.Message}");
            return null;
        }
    }

    public static BitmapSource? LoadAvatarFromFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return null;
        }

        try
        {
            var bitmapImage = new BitmapImage();
            bitmapImage.BeginInit();
            bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
            bitmapImage.UriSource = new Uri(filePath, UriKind.Absolute);
            bitmapImage.DecodePixelWidth = 80;
            bitmapImage.EndInit();
            bitmapImage.Freeze();
            return bitmapImage;
        }
        catch
        {
            return null;
        }
    }

    public static int ParseUnreadFromTitle(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return 0;
        }

        var match = System.Text.RegularExpressions.Regex.Match(title, @"\((\d+)\)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var count))
        {
            return count;
        }

        match = System.Text.RegularExpressions.Regex.Match(title, @"（(\d+)）");
        if (match.Success && int.TryParse(match.Groups[1].Value, out count))
        {
            return count;
        }

        return 0;
    }
}
