using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Polyline = System.Windows.Shapes.Polyline;

internal sealed partial class FirmwareMapperWindow
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    [STAThread]
    public static int Main()
    {
        try
        {
            new Application();
            new FirmwareMapperWindow(monitorUsb: false).RunChecks();
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    private void RunChecks()
    {
        string[] names = "Num/ Num* Num- Num+ NumEnter Num1 Num2 Num3 Num4 Num5 Num6 Num7 Num8 Num9 Num0 Num.".Split(' ');
        for (int i = 0; i < names.Length; i++)
            Check(PickerChoices.Single(k => k.Usage == 0x54 + i).Name == names[i], names[i]);
        Console.WriteLine("PASS: 16 keypad labels and HID usages");
        var box = outputKeys[0];
        var button = modifierButtons[0];
        box.SelectedItem = ModifierOnly;
        Check(button.IsEnabled, "modifier only unavailable");
        var ctrl = (MenuItem)button.ContextMenu.Items[0];
        ctrl.IsChecked = true;
        ctrl.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var expected = GetBindings();
        Check(expected[0].Usage == 0 && expected[0].Modifiers == 1, "Ctrl alone");
        box.SelectedIndex = 0;
        Check(!button.IsEnabled && modifierMasks[0] == 0 && GetBindings()[0].Equals(new KeyBinding(0)), "disable Ctrl");
        box.SelectedIndex = 2;
        Check(GetBindings()[0].Modifiers == 0, "stale modifier");
        expected[1] = new KeyBinding(0);
        expected[2] = new KeyBinding(0x59, 3);
        SetBindings(expected);
        Check(box.SelectedItem == ModifierOnly && !modifierButtons[1].IsEnabled, "restore zero usages");
        Console.WriteLine("PASS: modifier only, disabled, re-enable and restore");

        var picker = Find<ComboBox>("OrientationPicker");
        var image = Find<Image>("ControllerImage");
        Check(picker.Items.Count == 3 && picker.SelectedIndex == 0 && picker.ItemTemplate == null, "orientation template");
        var lines = rows.Children.OfType<Polyline>().ToArray();
        var markers = rows.Children.OfType<Button>().ToArray();
        var starts = lines.Select(l => l.Points.Last()).ToArray();
        Check(starts.Length == 12 && markers.Length == 12, "map size");
        foreach (int view in new[] { 1, 2, 1, 0 })
        {
            picker.SelectedIndex = view;
            Check(GetBindings().SequenceEqual(expected), "orientation changed keys");
            for (int i = 0; i < starts.Length; i++)
            {
                Vector v = starts[i] - new Point(500, 171.5);
                Point target = new Point(500, 171.5) + image.RenderTransform.Value.Transform(v);
                Point marker = new Point(Canvas.GetLeft(markers[i]) + markers[i].Width / 2, Canvas.GetTop(markers[i]) + markers[i].Height / 2);
                Check((target - marker).Length < .001 && (target - lines[i].Points.Last()).Length < .001, "marker alignment");
            }
            Check(view == 0 ? starts.SequenceEqual(lines.Select(l => l.Points.Last())) :
                (view == 1 ? lines[0].Points.Last().Y > 171.5 : lines[0].Points.Last().Y < 171.5), "turn direction");
        }
        Console.WriteLine("PASS: all orientations, repeated turns, 12 markers, lines and binding preservation");
        string temp = Path.Combine("dist", Guid.NewGuid().ToString("N"));
        string profile = temp + KeybindProfile.Extension;
        string dat = temp + ".dat";
        try
        {
            KeybindProfile.Save(profile, expected);
            SetBindings(KeybindProfile.Load(profile));
            Check(GetBindings().SequenceEqual(expected), "profile round trip");
            Console.WriteLine("PASS: profile round trip");
            foreach (string version in new[] { "1.06", "1.08" })
            {
                string path = "firmware/Zero2_Firmware_v" + version + ".dat";
                if (!File.Exists(path)) { Console.WriteLine("SKIP: " + path); continue; }
                var stock = FirmwarePackage.Load(path);
                File.WriteAllBytes(dat, stock.CreateImage(expected));
                Check(stock.ReadUsbRemap(dat).SequenceEqual(expected), "firmware round trip " + version);
                Console.WriteLine("PASS: firmware file round trip " + version);
            }
        }
        finally { File.Delete(profile); File.Delete(dat); }
    }
}
