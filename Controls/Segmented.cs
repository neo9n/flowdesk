using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;

namespace FlowDesk.Controls;

/// <summary>A row of preset numbers with a thumb that glides to the chosen one.</summary>
public sealed class Segmented : TemplatedControl
{
    public static readonly StyledProperty<string> OptionsProperty = AvaloniaProperty.Register<Segmented, string>(nameof(Options), "");
    public static readonly StyledProperty<string> LabelProperty = AvaloniaProperty.Register<Segmented, string>(nameof(Label), "");
    public static readonly StyledProperty<int> ValueProperty =
        AvaloniaProperty.Register<Segmented, int>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    private readonly List<(int Value, Button Button)> _buttons = new();
    private Panel? _track;
    private Border? _thumb;

    /// <summary>Comma-separated numbers.</summary>
    public string Options { get => GetValue(OptionsProperty); set => SetValue(OptionsProperty, value); }
    /// <summary>What the numbers mean, for screen readers.</summary>
    public string Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    public int Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _track = e.NameScope.Get<Panel>("PART_Track");
        _thumb = e.NameScope.Get<Border>("PART_Thumb");
        var row = e.NameScope.Get<UniformGrid>("PART_Buttons");
        row.Children.Clear();
        _buttons.Clear();
        foreach (var value in Options.Split(',').Select(o => int.Parse(o, CultureInfo.InvariantCulture)))
        {
            var button = new Button { Content = value.ToString(CultureInfo.InvariantCulture) };
            button.Classes.Add("segment");
            AutomationProperties.SetName(button, $"{Label} {value} minutes");
            button.Click += (_, _) => Value = value;
            row.Children.Add(button);
            _buttons.Add((value, button));
        }

        _track.SizeChanged += (_, _) => Place();
        Place();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty) Place();
    }

    private void Place()
    {
        if (_track == null || _thumb == null || _buttons.Count == 0) return;
        var index = _buttons.FindIndex(b => b.Value == Value);
        for (var i = 0; i < _buttons.Count; i++) _buttons[i].Button.Classes.Set("on", i == index);
        _thumb.Opacity = index < 0 ? 0 : 1;
        var width = _track.Bounds.Width / _buttons.Count;
        _thumb.Width = Math.Max(0, width);
        if (index >= 0) _thumb.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse(
            FormattableString.Invariant($"translateX({width * index}px)"));
    }
}
