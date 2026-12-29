using Avalonia.Controls;
using Avalonia.Input;

namespace FlowDesk.Views;

/// <summary>A small always-on-top timer. Drag it anywhere; double-click for the full window.</summary>
public partial class MiniWindow : Window
{
    public MiniWindow()
    {
        InitializeComponent();
        Card.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Card).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) Close();
            else BeginMoveDrag(e);
        };
        ExpandButton.Click += (_, _) => Close();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }
}
