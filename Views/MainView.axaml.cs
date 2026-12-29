using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FlowDesk.Services;
using FlowDesk.ViewModels;

namespace FlowDesk.Views;

public partial class MainView : UserControl
{
    private readonly Dictionary<Control, DispatcherTimer> _hiding = new();
    private bool _usedPointer;
    private bool _usedKeys;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(3) };
    private Point _pointer;
    private WindowState _windowed;

    public MainView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is MainViewModel vm) Connect(vm); };
        AddHandler(Button.ClickEvent, OnAnyClick, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerPressedEvent, OnAnyPress, RoutingStrategies.Tunnel);
        AttachedToVisualTree += (_, _) =>
        {
            // On the window itself, so the keys work even when nothing has focus.
            TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnAnyKey, RoutingStrategies.Tunnel);
            Root.Focus();
            if (Window is { } window)
            {
                window.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Controls.Window.WindowStateProperty) OnWindowState(); };
            }
        };
        PointerEntered += (_, _) => { _usedKeys = false; ShowIcons(); };
        PointerExited += (_, _) => { _usedKeys = false; ShowIcons(); };
        PointerMoved += (_, e) =>
        {
            var at = e.GetPosition(this);
            if (at != _pointer) Awake();
            _pointer = at;
            Timepiece.Light(at.X / Bounds.Width * 2 - 1, at.Y / Bounds.Height * 2 - 1);
        };
        TaskBox.GotFocus += (_, _) => Model?.OfferRecentTasks();
        TaskBox.TextChanged += (_, _) => { if (TaskBox.IsFocused && string.IsNullOrEmpty(TaskBox.Text)) Model?.OfferRecentTasks(); };
        TaskBox.TemplateApplied += (_, e) =>
        {
            // Fluent halves the placeholder's opacity inside its template, which makes it too pale to read here.
            if (e.NameScope.Find<Control>("PART_Placeholder") is { } placeholder) placeholder.Opacity = 1;
        };
        MiniButton.Click += (_, _) =>
        {
            if (IsFullScreen) ToggleFullScreen();
            MiniRequested?.Invoke();
        };
        FullButton.Click += (_, _) => ToggleFullScreen();
        _idle.Tick += (_, _) => { _idle.Stop(); ShowIcons(); };
        ExportButton.Click += async (_, _) => await ExportAsync();
        LengthPopup.AddHandler(LostFocusEvent, (_, _) => Model?.TidyCustomLengths(), RoutingStrategies.Bubble);
    }

    public event Action? MiniRequested;

    private MainViewModel? Model => DataContext as MainViewModel;

    private void Connect(MainViewModel vm)
    {
        Timepiece.Source = vm.Read;
        Timepiece.Sim.ReduceMotion = vm.ReduceMotion;
        vm.TimerChanged += () => { Timepiece.Refresh(); ShowIcons(); };
        vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(vm.Panel):
                    Show(HistoryPanel, vm.Panel == OpenPanel.History, 600);
                    Show(SettingsPanel, vm.Panel == OpenPanel.Settings, 600);
                    Stage.Margin = new Thickness(0, 0, vm.Panel == OpenPanel.Settings ? SettingsPanel.Width : 0, 0);
                    ShowIcons();
                    break;
                case nameof(vm.IsLengthOpen): Show(LengthPopup, vm.IsLengthOpen, 200); break;
                case nameof(vm.IsRecentOpen): Show(RecentPopup, vm.IsRecentOpen, 200); break;
                case nameof(vm.ReduceMotion): Timepiece.Sim.ReduceMotion = vm.ReduceMotion; break;
            }
        };
        Timepiece.Refresh();
    }

    // Slides something in, or out and then hides it so the keyboard can't reach it.
    private void Show(Control control, bool open, int milliseconds)
    {
        if (_hiding.Remove(control, out var pending)) pending.Stop();
        if (open)
        {
            control.IsVisible = true;
            Dispatcher.UIThread.Post(() => control.Classes.Set("on", true), DispatcherPriority.Loaded);
            return;
        }

        control.Classes.Set("on", false);
        if (!control.IsVisible) return;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _hiding.Remove(control);
            control.IsVisible = false;
        };
        _hiding[control] = timer;
        timer.Start();
    }

    private Window? Window => TopLevel.GetTopLevel(this) as Window;
    private bool IsFullScreen => Window?.WindowState == WindowState.FullScreen;

    private void ToggleFullScreen()
    {
        if (Window is not { } window) return;
        if (!IsFullScreen) _windowed = window.WindowState;
        window.WindowState = IsFullScreen ? _windowed : WindowState.FullScreen;
    }

    private void OnWindowState()
    {
        var full = IsFullScreen;
        FullIcon.Data = (Avalonia.Media.Geometry)this.FindResource(full ? "IconWindow" : "IconFull")!;
        ToolTip.SetTip(FullButton, full ? "Exit full screen (Esc)" : "Full screen (F11)");
        Avalonia.Automation.AutomationProperties.SetName(FullButton, full ? "Exit full screen" : "Full screen");
        Awake();
    }

    // The pointer moved or a key was pressed; in full screen, start counting towards hiding again.
    private void Awake()
    {
        _idle.Stop();
        if (IsFullScreen) _idle.Start();
        ShowIcons();
    }

    // While you focus and the pointer is elsewhere, or resting in full screen, only the essentials stay on screen.
    private void ShowIcons()
    {
        var focusing = Model is { IsRunning: true, Panel: OpenPanel.None };
        var resting = IsFullScreen && !_idle.IsEnabled;
        Icons.Classes.Set("away", focusing && (resting || (!IsPointerOver && !_usedKeys)));
        Root.Cursor = focusing && resting ? new Cursor(StandardCursorType.None) : null;
    }

    private void OnAnyClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Control { Tag: var tag })
        {
            if (tag is not string name) SoundEngine.Play(Sound.Click);
            else if (Enum.TryParse<Sound>(name, out var sound)) SoundEngine.Play(sound);
        }

        // After a mouse click, give the keyboard back to the window so Space always means start or pause.
        if (_usedPointer) Root.Focus();
    }

    private void OnAnyPress(object? sender, PointerPressedEventArgs e)
    {
        _usedPointer = true;
        if (Model is not { } vm || e.Source is not Visual at) return;
        if (!IsInside(at, LengthPopup) && !IsInside(at, TimeButton)) vm.IsLengthOpen = false;
        if (!IsInside(at, RecentPopup) && !IsInside(at, TaskBox)) vm.IsRecentOpen = false;
        if (!IsInTextBox(at)) Root.Focus();
    }

    private void OnAnyKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } vm) return;
        if (e.Key == Key.Tab) (_usedPointer, _usedKeys) = (false, true);
        Awake();
        var typing = e.Source is Visual at && IsInTextBox(at);
        switch (e.Key)
        {
            case Key.F11:
                ToggleFullScreen();
                e.Handled = true;
                break;
            case Key.Escape:
                if (IsFullScreen && vm is { Panel: OpenPanel.None, IsLengthOpen: false, IsRecentOpen: false }) ToggleFullScreen();
                if (vm.Panel != OpenPanel.None) SoundEngine.Play(Sound.Shut);
                vm.Close();
                Root.Focus();
                e.Handled = true;
                break;
            case Key.Enter when typing:
                Root.Focus();
                if (ReferenceEquals(e.Source, TaskBox) && vm.IsReady) vm.ToggleCommand.Execute(null);
                vm.ClosePopups();
                e.Handled = true;
                break;
            case Key.Space when !typing && (e.Source is not Button || _usedPointer) && e.Source is not Avalonia.Controls.Primitives.ToggleButton:
                vm.ToggleCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private static bool IsInTextBox(Visual at)
    {
        for (var v = at; v != null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v)) if (v is TextBox) return true;
        return false;
    }

    private static bool IsInside(Visual at, Visual container)
    {
        for (var v = at; v != null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v)) if (v == container) return true;
        return false;
    }

    private async System.Threading.Tasks.Task ExportAsync()
    {
        if (Model is not { } vm || TopLevel.GetTopLevel(this) is not { } top) return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export sessions", SuggestedFileName = "flowdesk-sessions.csv", DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV") { Patterns = ["*.csv"] }]
        });
        if (file == null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            stream.SetLength(0);
            // The byte order mark makes Excel read Sinhala and other scripts correctly.
            await using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            await writer.WriteAsync(vm.Csv());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            vm.Problem = "The export didn't work. Close the file if it's open in Excel, then try again.";
        }
    }
}
