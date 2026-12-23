using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FanCore.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Action _showWindow;
    private readonly Action<int> _selectProfile;
    private readonly Action _restoreAuto;
    private readonly Action _exitApp;
    private Icon? _currentIcon;
    private int _lastRenderedTemp = int.MinValue;
    private int _lastGpuTemp = int.MinValue;
    private int _lastCpuTemp = int.MinValue;
    private bool _lastAlert;

    public TrayIconService(
        Action showWindow,
        Action<int> selectProfile,
        Action restoreAuto,
        Action exitApp)
    {
        _showWindow = showWindow;
        _selectProfile = selectProfile;
        _restoreAuto = restoreAuto;
        _exitApp = exitApp;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open FanCore", null, (_, _) => _showWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Profile 1", null, (_, _) => _selectProfile(1));
        menu.Items.Add("Profile 2", null, (_, _) => _selectProfile(2));
        menu.Items.Add("Profile 3", null, (_, _) => _selectProfile(3));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("All Fans AUTO", null, (_, _) => _restoreAuto());
        menu.Items.Add("Exit", null, (_, _) => _exitApp());

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "FanCore",
            ContextMenuStrip = menu,
            Icon = CreateTempIcon(null, false)
        };
        _currentIcon = _notifyIcon.Icon;
        _notifyIcon.DoubleClick += (_, _) => _showWindow();
    }

    public void UpdateTelemetry(double? gpuTempC, double? cpuTempC, bool isAlert)
    {
        var gInt = gpuTempC.HasValue ? (int)Math.Round(gpuTempC.Value) : -1;
        var cInt = cpuTempC.HasValue ? (int)Math.Round(cpuTempC.Value) : -1;

        if (gInt != _lastGpuTemp || cInt != _lastCpuTemp)
        {
            _lastGpuTemp = gInt;
            _lastCpuTemp = cInt;
            var tooltip = $"FanCore | GPU {(gInt >= 0 ? $"{gInt}°C" : "--")} | CPU {(cInt >= 0 ? $"{cInt}°C" : "--")}";
            _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        }

        var primary = gInt >= 0 ? gInt : cInt;
        if (primary == _lastRenderedTemp && isAlert == _lastAlert)
            return;

        _lastRenderedTemp = primary;
        _lastAlert = isAlert;
        var nextIcon = CreateTempIcon(primary >= 0 ? primary : null, isAlert);
        var oldIcon = _currentIcon;
        _currentIcon = nextIcon;
        _notifyIcon.Icon = nextIcon;
        oldIcon?.Dispose();
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _currentIcon?.Dispose();
        _notifyIcon.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon CreateTempIcon(int? tempC, bool isAlert)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.Clear(isAlert ? Color.FromArgb(220, 38, 38) : Color.White);

        using var borderPen = new Pen(isAlert ? Color.FromArgb(185, 28, 28) : Color.FromArgb(24, 24, 27), 2);
        g.DrawRectangle(borderPen, 1, 1, 29, 29);

        var label = tempC.HasValue ? Math.Clamp(tempC.Value, 0, 99).ToString() : "--";
        using var font = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidColorBrushWrapper(isAlert ? Color.White : Color.FromArgb(17, 24, 39));
        var size = g.MeasureString(label, font);
        g.DrawString(label, font, brush.Brush, (32 - size.Width) / 2f, (32 - size.Height) / 2f);

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private sealed class SolidColorBrushWrapper : IDisposable
    {
        public SolidBrush Brush { get; }
        public SolidColorBrushWrapper(Color color) => Brush = new SolidBrush(color);
        public void Dispose() => Brush.Dispose();
    }
}
