using Avalonia.Automation;
#if BROWSER
using Owner = WattStudio.StudioWindow;
#else
using Owner = Avalonia.Controls.Window;
#endif

namespace WattStudio;

static class SensorColorPicker
{
    public static Button Button(Owner owner, string label, Func<SensorColor> current, Action<string?> apply)
    {
        var chip = Chip();
        var button = new Button
        {
            Name = "SensorColorButton", Width = 26, Height = 26, Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Content = chip
        };
        void Refresh()
        {
            var color = current();
            chip.Background = color.Stroke;
            string hint = $"Change color for {label} (#{color.Hex})";
            ToolTip.SetTip(button, hint);
            AutomationProperties.SetName(button, hint);
        }
        Refresh();
        SensorPreferences.Watch(button, _ => Refresh());
        button.Click += async (_, _) => await Edit(owner, label, current(), apply);
        return button;
    }

    static Border Chip() => new()
    {
        BorderBrush = Theme.Ink("44000000"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3)
    };

    static Task Edit(Owner owner, string label, SensorColor initial, Action<string?> apply)
    {
        var dialog = new StudioWindow
        {
            Title = "Watt-Studio   /   Sensor color", ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = 370, Height = 326, MinWidth = 280, MinHeight = 210
        };
        var layout = new DockPanel();
        dialog.Content = new Border { Background = Theme.Ink("EDECE7"), Padding = new Thickness(16), Child = layout };
        var reset = new Button { Name = "ColorDefault", Content = "Default", HorizontalAlignment = HorizontalAlignment.Left };
        ToolTip.SetTip(reset, "Restore the default color for this source");
        var cancel = new Button { Name = "ColorCancel", Content = "Cancel", Margin = new Thickness(0, 0, 8, 0) };
        var save = new Button { Name = "ColorApply", Content = "Apply", Classes = { "Primary" } };
        DockPanel.SetDock(save, Dock.Right);
        DockPanel.SetDock(cancel, Dock.Right);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { save, cancel, reset } };
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);

        var body = new StackPanel { Spacing = 8 };
        layout.Children.Add(new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        body.Children.Add(new TextBlock
        {
            Text = label, FontSize = 19, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
        });
        var palette = new UniformGrid { Columns = 4, Rows = 2, Margin = new Thickness(-3, 0) };
        body.Children.Add(palette);
        var hex = new TextBox { Name = "ColorHex", FontFamily = Theme.Mono, FontSize = 15, Text = "#" + initial.Hex };
        body.Children.Add(new Label { Content = "Custom color (#RRGGBB)", Target = hex, FontSize = 13, Padding = new Thickness(0) });
        var preview = Chip();
        preview.Width = 32;
        preview.Height = 24;
        preview.Margin = new Thickness(0, 0, 8, 0);
        var sample = new TextBlock { Text = "Preview", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
        var example = new Border
        {
            Classes = { "Panel" }, Padding = new Thickness(10, 5), Margin = new Thickness(10, 0, 0, 0),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { preview, sample } }
        };
        DockPanel.SetDock(example, Dock.Right);
        body.Children.Add(new DockPanel { Children = { example, hex } });
        var error = new TextBlock
        {
            Text = "Enter six hex digits, e.g. #386274.", Foreground = Theme.AccentText,
            TextWrapping = TextWrapping.Wrap, FontSize = 13
        };
        body.Children.Add(error);

        foreach (var color in SensorColor.Defaults)
        {
            var chip = Chip();
            chip.Background = color.Stroke;
            var preset = new Button
            {
                Name = "ColorPreset" + color.Hex, Height = 40, Padding = new Thickness(3),
                BorderThickness = new Thickness(2), Margin = new Thickness(3),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch, Content = chip
            };
            AutomationProperties.SetName(preset, "Use color #" + color.Hex);
            ToolTip.SetTip(preset, "#" + color.Hex);
            preset.Click += (_, _) => hex.Text = "#" + color.Hex;
            palette.Children.Add(preset);
        }

        SensorColor? selected = null;
        void UpdatePreview()
        {
            selected = SensorColor.Parse(hex.Text);
            error.IsVisible = selected == null;
            save.IsEnabled = selected != null;
            preview.Background = selected == null ? Brushes.Transparent : selected.Stroke;
            sample.Foreground = selected == null ? Theme.Sub : selected.Text;
            for (int i = 0; i < palette.Children.Count; i++)
                ((Button)palette.Children[i]).BorderBrush = SensorColor.Defaults[i].Hex == selected?.Hex
                    ? Theme.Text : Brushes.Transparent;
        }
        hex.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) UpdatePreview(); };
        UpdatePreview();
        reset.Click += (_, _) => { dialog.Close(); apply(null); };
        cancel.Click += (_, _) => dialog.Close();
        void Save()
        {
            if (selected is not { } choice) return;
            dialog.Close();
            apply(choice.Hex);
        }
        save.Click += (_, _) => Save();
        hex.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Save();
        };
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            dialog.Close();
        };
        return dialog.ShowDialog(owner);
    }
}
