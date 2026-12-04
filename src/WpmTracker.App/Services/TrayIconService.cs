using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DrawingColor = System.Drawing.Color;
using Forms = System.Windows.Forms;

namespace WpmTracker.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _pauseMenuItem;
    private readonly Icon _activeIcon;
    private readonly Icon _pausedIcon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? TogglePauseRequested;
    public event Action? OpenArchiveRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        _activeIcon = CreateAppIcon(DrawingColor.FromArgb(0x4F, 0x46, 0xE5));
        _pausedIcon = CreateAppIcon(DrawingColor.FromArgb(0x64, 0x74, 0x8B));

        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("Open WPM Tracker");
        openItem.Click += (_, _) => OpenRequested?.Invoke();

        _pauseMenuItem = new Forms.ToolStripMenuItem("Pause Tracking");
        _pauseMenuItem.Click += (_, _) => TogglePauseRequested?.Invoke();

        var archiveItem = new Forms.ToolStripMenuItem("Open Archive Folder");
        archiveItem.Click += (_, _) => OpenArchiveRequested?.Invoke();

        var exitItem = new Forms.ToolStripMenuItem("Quit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(openItem);
        menu.Items.Add(_pauseMenuItem);
        menu.Items.Add(archiveItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _activeIcon,
            Text = "WPM Tracker — Active",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public ImageSource CreateWindowIcon()
    {
        return Imaging.CreateBitmapSourceFromHIcon(
            _activeIcon.Handle,
            Int32Rect.Empty,
            BitmapSizeOptions.FromWidthAndHeight(32, 32));
    }

    public void UpdateStatus(bool isPaused, double todayAvgWpm, int todayBursts)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Icon = isPaused ? _pausedIcon : _activeIcon;
        _pauseMenuItem.Text = isPaused ? "Resume Tracking" : "Pause Tracking";

        var statusText = isPaused
            ? "WPM Tracker — Paused"
            : todayBursts > 0
                ? $"WPM Tracker — {todayAvgWpm:F1} WPM today ({todayBursts} bursts)"
                : "WPM Tracker — Listening";

        // NotifyIcon.Text has a 63-char Win32 limit.
        _notifyIcon.Text = statusText.Length > 63 ? statusText[..63] : statusText;
    }

    public void ShowBalloon(string title, string message)
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(2500);
    }

    private static Icon CreateAppIcon(DrawingColor backgroundColor)
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(DrawingColor.Transparent);

            using var path = CreateRoundedRect(new Rectangle(2, 2, 60, 60), 14);
            using var brush = new SolidBrush(backgroundColor);
            g.FillPath(brush, path);

            using var font = new Font("Segoe UI", 22, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(DrawingColor.White);
            var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("WT", font, textBrush, new RectangleF(0, 2, 64, 62), format);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var diameter = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Y, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _activeIcon.Dispose();
        _pausedIcon.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
