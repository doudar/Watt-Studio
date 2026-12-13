using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;

namespace WattStudio;

partial class MainWindow
{
    void CheckBatch()
    {
        var existing = new Meter(new("Trainer", "localhost"));
        meters.Add(existing);
        ResetLive();
        var started = new List<Meter>();
        void Start(Meter meter)
        {
            Verify(n == 4 && cards.Count == 4, "whole batch visible before first connection");
            started.Add(meter);
            recorder.Receive(meter, 100 + started.Count);
        }
        AddSensors([
            new("Trainer", AntId: 42, AntType: 11),
            new("Trainer", AntId: 42, AntType: 17),
            new("Trainer", Address: 123, WheelMm: 2150)
        ], Start);
        Verify(meters[0] == existing && started.SequenceEqual(meters.Skip(1)), "only new sensors started once");
        Verify(meters.Select(m => m.Source.Name).SequenceEqual(["Trainer", "Trainer (2)", "Trainer (3)", "Trainer (4)"]),
            "unique card names across transports");
        Verify(meters[1].Source.Key != meters[2].Source.Key && meters[3].Source.WheelMm == 2150,
            "same-number ANT+ profiles and BLE settings retained");
        recorder.Receive(existing, 80);
        recorder.Flush(true);
        var first = Enumerable.Range(0, n).Select(i => session.Rows.Select(row => row[i]).First(double.IsFinite));
        Verify(first.SequenceEqual([80d, 101d, 102d, 103d]), "first samples retained in channel order");
        var overflow = Enumerable.Range(0, Picker.MaxSensors - meters.Count + 1)
            .Select(i => new Source("Extra", Address: (ulong)(500 + i))).ToArray();
        AddSensors(overflow, Start);
        Verify(meters.Count == 4 && started.Count == 3, "oversized batch rejected intact");
        AddSensors(overflow[..^1], started.Add);
        Verify(n == Picker.MaxSensors && started.Count == Picker.MaxSensors - 1
            && AddButton.Visibility == Visibility.Collapsed, "fill all remaining sensor slots");
        foreach (var meter in meters) meter.Dispose();
        meters.Clear();
        ResetLive();
    }
}

partial class Picker
{
    internal static void CheckSelection()
    {
        static void Expect(bool ok, string check)
        {
            if (!ok) throw new Exception("Sensor picker: " + check);
        }
        var picker = new Picker([]);
        var pedals = new Source("Dual pedals", Address: 0xAA0123456789, Rssi: -57);
        var strap = new Source("Heart rate strap", Address: 0xBD1234567890, Rssi: -64);
        var trainer = new Source("Smart trainer", "192.0.2.10");
        picker.Found(pedals, true);
        picker.Found(strap, true);
        picker.Found(trainer, true);
        picker.AntFound(new(11, 12345, 212));
        picker.AntFound(new(17, 12345, 215));
        Expect(picker.Nearby.Items.Count == 5 && !picker.ConnectButton.IsEnabled, "independent ANT profiles and empty selection");

        ListBoxItem Row(Source src) => picker.devices[src.Key];
        TextBox Editor(Source src, string name) => (TextBox)Row(src).Template.FindName(name, Row(src));
        // Exercise the actual checkbox template without taking desktop focus.
        static void Toggle(ListBoxItem item)
        {
            var box = (CheckBox)item.Template.FindName("SelectSensor", item);
            var peer = new CheckBoxAutomationPeer(box);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)!).Toggle();
        }
        MainWindow.Render(picker, "picker", 674, 610);
        Toggle(Row(pedals));
        Toggle(Row(strap));
        Toggle(Row(trainer));
        Expect(picker.Nearby.SelectedItems.Count == 3, "multi-select via checkboxes");
        MainWindow.Render(picker, "picker", 674, 610);
        Editor(pedals, "Alias").Text = "Road bike";
        Editor(pedals, "Wheel").Text = "2120";
        Editor(trainer, "Wheel").Text = "0";
        picker.Found(pedals with { Name = "Power pedals" }, true);
        picker.Found(new("Speed sensor", Address: 0xAB0000000001), true);
        Expect(picker.Nearby.SelectedItems.Count == 3 && picker.Nearby.Items.Count == 6, "scan updates preserve selection");
        Expect(picker.CollectSelection() && picker.Results[0].Name == "Road bike" && picker.Results[0].WheelMm == 2120
            && picker.Results[1] == strap && picker.Results[2].WheelMm == 0, "independent aliases and wheel settings");
        MainWindow.Render(picker, "picker", 674, 610);
        Toggle(Row(strap));
        Expect(!Row(strap).IsSelected && picker.Nearby.SelectedItems.Count == 2, "deselect just one");
        Editor(trainer, "Wheel").Text = "12";
        Expect(!picker.CollectSelection(), "invalid settings block the entire batch");
        Editor(trainer, "Wheel").Text = "2105";
        var unknown = new Source("Other BLE", Address: 0xAC0000000001);
        picker.Found(unknown, false);
        picker.Other.IsChecked = true;
        picker.UpdateSelection();
        Row(unknown).IsSelected = true;
        picker.Other.IsChecked = false;
        picker.UpdateSelection();
        Expect(Row(unknown).Visibility == Visibility.Visible && picker.Nearby.SelectedItems.Count == 3, "checked sensor survives filtering");

        picker.Manual.IsExpanded = true;
        picker.Host.Text = trainer.Host;
        Expect(picker.SelectManual() && picker.Nearby.SelectedItems.Count == 3, "deduplicate discovered endpoint");
        picker.Host.Text = "192.0.2.11";
        Expect(picker.CollectSelection() && picker.Results.Count == 4 && picker.Results[^1].Host == "192.0.2.11", "manual and scanned together");
        picker.Nearby.UnselectAll();
        Expect(!picker.ConnectButton.IsEnabled && Row(unknown).Visibility == Visibility.Collapsed, "clear selection");
        picker.Close();

        var existing = Enumerable.Range(1, 7).Select(i => new Meter(new Source($"Trainer {i}", $"device{i}"))).ToArray();
        var last = new Picker(existing);
        last.Found(existing[0].Source, true);
        last.Found(strap, true);
        last.Found(pedals, true);
        last.devices[strap.Key].IsSelected = true;
        Expect(last.devices.Count == 2 && !last.devices[pedals.Key].IsEnabled && last.CollectSelection()
            && last.Results.Single() == strap, "only remaining slot allowed");
        last.devices[strap.Key].IsSelected = false;
        Expect(last.devices[pedals.Key].IsEnabled, "deselection frees a slot");
        last.Close();
        foreach (var meter in existing) meter.Dispose();
    }
}
