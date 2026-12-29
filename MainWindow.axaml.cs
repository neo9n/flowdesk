using System;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using FlowDesk.ViewModels;
using FlowDesk.Views;

namespace FlowDesk;

public partial class MainWindow : Window
{
    private MiniWindow? _mini;
    private bool _closing;

    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainViewModel model) : this()
    {
        DataContext = model;
        Topmost = model.AlwaysOnTop;
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(model.AlwaysOnTop)) Topmost = model.AlwaysOnTop; };
        View.MiniRequested += () => OpenMini(model);
        Opened += (_, _) => TintTitleBar();
        _ = model.CheckQuietlyAsync();
        Closing += (_, _) => _closing = true;
        Closed += (_, _) =>
        {
            _mini?.Close();
            model.Dispose();
        };
    }

    private void OpenMini(MainViewModel model)
    {
        if (_mini != null) return;
        _mini = new MiniWindow { DataContext = model, WindowStartupLocation = WindowStartupLocation.Manual };
        _mini.Position = MiniPosition(model);
        _mini.Closing += (_, _) => model.RememberMiniPosition(_mini.Position.X, _mini.Position.Y);
        _mini.Closed += (_, _) =>
        {
            _mini = null;
            if (_closing) return;
            Show();
            Activate();
        };
        model.Close();
        _mini.Show();
        Hide();
    }

    // Where it was last time if that is still on a screen, otherwise the bottom right corner.
    private PixelPoint MiniPosition(MainViewModel model)
    {
        if (model.Settings is { MiniX: { } x, MiniY: { } y })
        {
            var saved = new PixelPoint(x, y);
            if (Screens.All.Any(s => s.WorkingArea.Contains(saved + new PixelPoint(60, 40)))) return saved;
        }

        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return Position;
        var area = screen.WorkingArea;
        return new PixelPoint(area.Right - (int)(330 * screen.Scaling), area.Bottom - (int)(130 * screen.Scaling));
    }

    // Windows 11 lets the title bar match the app; older versions ignore this.
    private void TintTitleBar()
    {
        if (!OperatingSystem.IsWindows() || TryGetPlatformHandle() is not { } handle) return;
        var background = 0x00FEF8F4; // #F4F8FE as BGR
        var text = 0x004A2912; // #12294A as BGR
        _ = DwmSetWindowAttribute(handle.Handle, 35, ref background, sizeof(int));
        _ = DwmSetWindowAttribute(handle.Handle, 36, ref text, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
