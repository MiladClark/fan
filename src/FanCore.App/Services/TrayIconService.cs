using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FanCore.Core.Models;

namespace FanCore.App.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Action _showWindow;
    private readonly Action<int> _selectProfile;
    private readonly Action<SmartPreset> _applyPreset;
    private readonly Action _restoreAuto;
    private readonly Action _exitApp;
    private readonly ToolStripMenuItem[] _profileItems = new ToolStripMenuItem[3];
    private readonly ToolStripMenuItem _openItem;
    private readonly ToolStripMenuItem _presetsMenu;
    private readonly ToolStripMenuItem _autoItem;
    private readonly ToolStripMenuItem _exitItem;

    private Icon? _currentIcon;
    private int _lastRenderedTemp = int.MinValue;
    private int _lastGpuTemp = int.MinValue;
    private int _lastCpuTemp = int.MinValue;
    private bool _lastAlert;
    private bool _lastUsedCpuFallback;
    private bool _disposed;

    public TrayIconService(
        Action showWindow,
        Action<int> selectProfile,
        Action<SmartPreset> applyPreset,
        Action restoreAuto,
        Action exitApp)
    {
        _showWindow = showWindow;
        _selectProfile = selectProfile;
        _applyPreset = applyPreset;
        _restoreAuto = restoreAuto;
        _exitApp = exitApp;

        var menu = new ContextMenuStrip();
        _openItem = new ToolStripMenuItem("Open FanCore", null, (_, _) => _showWindow());
        menu.Items.Add(_openItem);
        menu.Items.Add(new ToolStripSeparator());

        for (int i = 0; i < 3; i++)
        {
            var slot = i + 1;
            var item = new ToolStripMenuItem($"Profile {slot}", null, (_, _) => _selectProfile(slot));
            _profileItems[i] = item;
            menu.Items.Add(item);
        }

        menu.Items.Add(new ToolStripSeparator());

        _presetsMenu = new ToolStripMenuItem("Presets");
        _presetsMenu.DropDownItems.Add("ZERO", null, (_, _) => _applyPreset(SmartPreset.ZeroRpm));
        _presetsMenu.DropDownItems.Add("SILENT", null, (_, _) => _applyPreset(SmartPreset.Silent));
        _presetsMenu.DropDownItems.Add("BALANCED", null, (_, _) => _applyPreset(SmartPreset.Balanced));
        _presetsMenu.DropDownItems.Add("TURBO", null, (_, _) => _applyPreset(SmartPreset.Turbo));
        menu.Items.Add(_presetsMenu);

        _autoItem = new ToolStripMenuItem("All Fans AUTO", null, (_, _) => _restoreAuto());
        _exitItem = new ToolStripMenuItem("Exit", null, (_, _) => _exitApp());
        menu.Items.Add(_autoItem);
        menu.Items.Add(_exitItem);

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "FanCore",
            ContextMenuStrip = menu,
            Icon = CreateTempIcon(null, isAlert: false, isCpuSource: false)
        };
        _currentIcon = _notifyIcon.Icon;
        _notifyIcon.DoubleClick += (_, _) => _showWindow();
    }

    public void UpdateProfiles(IReadOnlyList<FanProfile> profiles, int activeSlot)
    {
        if (_disposed) return;
        for (int i = 0; i < 3; i++)
        {
            var slot = i + 1;
            var p = profiles.FirstOrDefault(x => x.Slot == slot);
            var label = string.IsNullOrWhiteSpace(p?.Name) ? slot.ToString() : p!.Name.Trim();
            _profileItems[i].Text = label == slot.ToString() ? $"Profile {slot}" : $"{slot} · {label}";
            _profileItems[i].Checked = slot == activeSlot;
        }
    }

    public void UpdateLanguage(bool isPersian)
    {
        if (_disposed) return;
        _openItem.Text = isPersian ? "باز کردن FanCore" : "Open FanCore";
        _presetsMenu.Text = isPersian ? "حالت‌های سریع" : "Presets";
        _autoItem.Text = isPersian ? "همه فن‌ها AUTO" : "All Fans AUTO";
        _exitItem.Text = isPersian ? "خروج" : "Exit";
    }

    public void UpdateTelemetry(double? gpuTempC, double? cpuTempC, bool isAlert)
    {
        if (_disposed) return;

        var gInt = gpuTempC.HasValue ? (int)Math.Round(gpuTempC.Value) : -1;
        var cInt = cpuTempC.HasValue ? (int)Math.Round(cpuTempC.Value) : -1;

        if (gInt != _lastGpuTemp || cInt != _lastCpuTemp)
        {
            _lastGpuTemp = gInt;
            _lastCpuTemp = cInt;
            var tooltip = $"FanCore | GPU {(gInt >= 0 ? $"{gInt}°C" : "--")} | CPU {(cInt >= 0 ? $"{cInt}°C" : "--")}";
            _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
        }

        var useCpu = gInt < 0 && cInt >= 0;
        var primary = gInt >= 0 ? gInt : cInt;
        if (primary == _lastRenderedTemp && isAlert == _lastAlert && useCpu == _lastUsedCpuFallback)
            return;

        _lastRenderedTemp = primary;
        _lastAlert = isAlert;
        _lastUsedCpuFallback = useCpu;
        var nextIcon = CreateTempIcon(primary >= 0 ? primary : null, isAlert, useCpu);
        var oldIcon = _currentIcon;
        _currentIcon = nextIcon;
        _notifyIcon.Icon = nextIcon;
        oldIcon?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _currentIcon?.Dispose();
        _notifyIcon.Dispose();
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon CreateTempIcon(int? tempC, bool isAlert, bool isCpuSource)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        var bg = isAlert ? Color.FromArgb(220, 38, 38) : Color.White;
        var border = isAlert ? Color.FromArgb(185, 28, 28) : (isCpuSource ? Color.FromArgb(37, 99, 235) : Color.FromArgb(24, 24, 27));
        g.Clear(bg);

        using var borderPen = new Pen(border, 2);
        g.DrawRectangle(borderPen, 1, 1, 29, 29);

        var label = tempC.HasValue
            ? (tempC.Value >= 100 ? "99+" : Math.Clamp(tempC.Value, 0, 99).ToString())
            : "--";
        var fontSize = label.Length >= 3 ? 11f : 13.5f;
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(isAlert ? Color.White : Color.FromArgb(17, 24, 39));
        var size = g.MeasureString(label, font);
        g.DrawString(label, font, brush, (32 - size.Width) / 2f, (32 - size.Height) / 2f);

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
}
