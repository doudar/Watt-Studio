using System.Text;
using System.Windows.Input;
using System.Windows.Threading;

namespace WattStudio;

partial class MainWindow
{
    void ShowDetails(int i) => Inspector(i).ShowDialog();
    Window Inspector(int i)
    {
        var dialog = new Window
        {
            Title = "Watt-Studio   /   Sensor details",
            Width = 770,
            Height = 572,
            MinWidth = 480,
            MinHeight = 365,
            Style = (Style)FindResource(typeof(Window)),
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        if (IsVisible) dialog.Owner = this;
        var panel = new DockPanel { Margin = new Thickness(18) };
        dialog.Content = panel;
        var top = new StackPanel();
        top.Children.Add(Label(session.Names[i], 21, Theme.Text, FontWeights.SemiBold));
        top.Children.Add(new TextBlock
        {
            Text = review ? "Recorded fields for the visible interval and session metadata." :
            "All reported fields. Rate and longest gap cover this connection. Select text to copy.",
            Foreground = Theme.Sub,
            Margin = new Thickness(0, 5, 0, 12),
            TextWrapping = TextWrapping.Wrap
        });
        DockPanel.SetDock(top, Dock.Top); panel.Children.Add(top);
        var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var close = new Button { Content = "Done", IsCancel = true, Style = (Style)FindResource("Primary") };
        close.Click += (_, _) => dialog.Close();
        DockPanel.SetDock(close, Dock.Right); actions.Children.Add(close);
        var pause = new CheckBox { Content = "Pause updates", VerticalAlignment = VerticalAlignment.Center, Visibility = Visible(!review) };
        actions.Children.Add(pause);
        DockPanel.SetDock(actions, Dock.Bottom); panel.Children.Add(actions);
        var log = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = Theme.Mono,
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Top,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(12)
        };
        panel.Children.Add(log);
        void Update()
        {
            if (pause.IsChecked == true || log.SelectionLength > 0) return;
            var output = new StringBuilder();
            if (review)
            {
                var (first, end) = Graph.Bounds;
                output.AppendLine($"{"FIELD",-30}{"SAMPLES",10}{"MEAN",13}{"MAX",13}");
                foreach (var m in session.Metrics.Where(m => session.Has(i, m)).OrderBy(m => m.Name))
                {
                    var s = session.For(m).Compare(i, i, first, end);
                    output.AppendLine($"{m,-30}{s.Count,10}{Format(s.Average, "0.###"),13}{Format(s.Peak, "0.###"),13}");
                }
            }
            else
            {
                var meter = meters[i];
                output.AppendLine($"{meter.Source.Key}    {meter.Details}");
                if (meter.Source.WheelMm > 0) output.AppendLine($"Wheel circumference    {meter.Source.WheelMm} mm");
                output.AppendLine();
                output.AppendLine($"{"FIELD",-28}{"LATEST",10}{"AGE (s)",10}{"COUNT",9}{"Hz",8}{"GAP (s)",10}");
                foreach (var (m, sample) in meter.Latest.OrderBy(x => x.Key.Name))
                {
                    string rate = sample.Count > 1 ? Format(sample.Hz, "0.00") : "—";
                    string gap = sample.Count > 1 ? Format(sample.MaxGap, "0.00") : "—";
                    output.AppendLine($"{m,-28}{sample.Value,10:0.###}{sample.Age,10:0.0}{sample.Count,9}{rate,8}{gap,10}");
                }
            }
            var details = review ? session.Info(i) : meters[i].Info;
            if (details.Count > 0) output.AppendLine();
            foreach (var (key, value) in details.OrderBy(x => x.Key)) output.AppendLine($"{key,-28}  {value}");
            var offset = log.VerticalOffset;
            var left = log.HorizontalOffset;
            log.Text = output.ToString();
            log.ScrollToVerticalOffset(offset); log.ScrollToHorizontalOffset(left);
        }
        Update();
        if (!review)
        {
            var ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            ticker.Tick += (_, _) => Update();
            dialog.Loaded += (_, _) => ticker.Start();
            dialog.Closed += (_, _) => ticker.Stop();
        }
        return dialog;
    }

    void FilesDropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            e.Handled = true;
            OpenComparison(paths);
        }
    }
    void HotKey(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat || Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.N: AddClick(sender, e); break;
            case Key.I: CompareClick(sender, e); break;
            case Key.O when !Recording: OpenClick(sender, e); break;
            case Key.E when ExportButton.IsEnabled: ExportClick(sender, e); break;
            case Key.R when !review && RecordButton.IsEnabled: RecordClick(sender, e); break;
            case Key.F when n > 0: FieldsClick(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }
}
