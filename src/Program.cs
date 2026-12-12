using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using Microsoft.Win32;

internal sealed partial class FirmwareMapperWindow
{
    private readonly Window window;
    private readonly ComboBox[] outputKeys = new ComboBox[KeyboardLayout.Buttons.Length];
    private readonly Button[] modifierButtons = new Button[KeyboardLayout.Buttons.Length];
    private readonly byte[] modifierMasks = new byte[KeyboardLayout.Buttons.Length];
    private readonly TextBlock firmwareStatus, firmwareName, footerStatus, usbStatus;
    private readonly Button exportButton, resetButton, flashButton, openButton;
    private readonly Button saveProfileButton, importProfileButton;
    private readonly Canvas rows;
    private FirmwarePackage firmware;
    private string firmwareDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private string profilePath;
    private bool populating, busy;

    public FirmwareMapperWindow(bool monitorUsb = true)
    {
        using (var layout = Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
            window = (Window)XamlReader.Load(layout);

        firmwareStatus = Find<TextBlock>("FirmwareStatus");
        firmwareName = Find<TextBlock>("FirmwareName");
        footerStatus = Find<TextBlock>("FooterStatus");
        usbStatus = Find<TextBlock>("UsbStatus");
        exportButton = Find<Button>("ExportButton");
        resetButton = Find<Button>("ResetButton");
        flashButton = Find<Button>("FlashButton");
        openButton = Find<Button>("OpenButton");
        saveProfileButton = Find<Button>("SaveProfileButton");
        importProfileButton = Find<Button>("ImportProfileButton");
        openButton.Click += OpenFirmware;
        saveProfileButton.Click += SaveProfile;
        importProfileButton.Click += ImportProfile;
        flashButton.Click += FlashFirmware;
        Find<Hyperlink>("FirmwareHelp").Click += ShowFirmwareHelp;
        Find<Hyperlink>("InstallHelp").Click += ShowInstallHelp;
        exportButton.Click += ExportFirmware;
        resetButton.Click += (sender, args) => SetFactoryKeys();

        window.Closing += (sender, args) => { if (busy) args.Cancel = true; };
        rows = Find<Canvas>("MappingRows");
        CreateControllerMap();
        var localStockFolder = StockFirmwareCatalog.Folder;
        if (Directory.Exists(localStockFolder))
            firmwareDirectory = localStockFolder;
        if (monitorUsb)
            StartUsbMonitor();
        SetFactoryKeys();
    }

    public Window Window { get { return window; } }

    public void LoadFirmware(string path)
    {
        try
        {
            FirmwarePackage loaded = FirmwarePackage.Load(path);
            SetLoadedFirmware(loaded, Path.GetFullPath(path), false);
        }
        catch (Exception error)
        {
            ReportFileError(error, "Could not open firmware");
        }
    }

    private void SetLoadedFirmware(FirmwarePackage package, string path, bool automatic)
    {
        firmware = package;
        followConnectedFirmware = automatic;
        firmwareDirectory = Path.GetDirectoryName(path);
        firmwareStatus.Text = package.VersionLabel + " · " + package.ImageLayout +
            (package.RequiresGd32Target ? " flash target required" : "");
        firmwareName.Text = (automatic ? "Auto-loaded " : "") + Path.GetFileName(path);
        firmwareName.ToolTip = path + Environment.NewLine + "SHA-256 " + package.StockHash;
        firmwareName.Visibility = Visibility.Visible;
        UpdateControls();
    }

    private T Find<T>(string name) where T : class
    {
        return (T)window.FindName(name);
    }

    private Button CreateModifierButton(int index)
    {
        var button = new Button
        {
            Style = (Style)window.FindResource("Action"),
            Height = 25,
            MinHeight = 0,
            Padding = new Thickness(3, 0, 3, 0),
            Margin = new Thickness(6, 0, 0, 0),
            FontSize = 11
        };
        AutomationProperties.SetName(button, KeyboardLayout.Buttons[index] + " modifiers");
        ToolTipService.SetShowOnDisabled(button, true);
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        for (int bit = 0; bit < KeyboardLayout.ModifierNames.Length; bit++)
        {
            byte flag = (byte)(1 << bit);
            var item = new MenuItem
            {
                Header = flag == KeyboardLayout.CommandModifier ? "Command (⌘) / Windows" : KeyboardLayout.ModifierNames[bit],
                IsCheckable = true,
                StaysOpenOnClick = true
            };
            item.Click += (sender, args) =>
            {
                modifierMasks[index] = item.IsChecked
                    ? (byte)(modifierMasks[index] | flag) : (byte)(modifierMasks[index] & ~flag);
                UpdateControls();
            };
            menu.Items.Add(item);
        }
        menu.Opened += (sender, args) =>
        {
            if (!button.IsEnabled)
            {
                menu.IsOpen = false;
                return;
            }
            for (int bit = 0; bit < menu.Items.Count; bit++)
                ((MenuItem)menu.Items[bit]).IsChecked = (modifierMasks[index] & (1 << bit)) != 0;
        };
        button.ContextMenu = menu;
        button.Click += (sender, args) => { menu.IsOpen = true; };
        return button;
    }

    // Only the picker needs two entries for usage zero. Profiles and firmware
    // already distinguish a modifier-only report by its nonzero mask.
    private static readonly KeyChoice ModifierOnly = new KeyChoice("Modifier only", 0);
    private static readonly KeyChoice[] PickerChoices = KeyboardLayout.Choices.Take(1)
        .Concat(new[] { ModifierOnly }).Concat(KeyboardLayout.Choices.Skip(1)).ToArray();

    private static bool IsDisabled(KeyChoice key)
    {
        return key == null || (key.Usage == 0 && key != ModifierOnly);
    }

    private KeyBinding BindingFor(KeyChoice key, int index)
    {
        return IsDisabled(key) ? new KeyBinding(0) : new KeyBinding(key.Usage, modifierMasks[index]);
    }

    private KeyBinding[] GetBindings()
    {
        return outputKeys.Select((box, index) =>
            BindingFor((KeyChoice)box.SelectedItem, index)).ToArray();
    }

    private void SetFactoryKeys()
    {
        SetBindings(KeyboardLayout.FactoryBindings);
    }

    private void SetBindings(KeyBinding[] bindings)
    {
        populating = true;
        for (int index = 0; index < outputKeys.Length; index++)
        {
            var binding = bindings[index];
            outputKeys[index].SelectedItem = binding.Usage == 0 && binding.Modifiers != 0
                ? ModifierOnly : KeyboardLayout.Choices.First(key => key.Usage == binding.Usage);
            modifierMasks[index] = bindings[index].Modifiers;
        }
        populating = false;
        UpdateControls();
    }

    private void UpdateControls()
    {
        int changes = KeyboardLayout.CountChanges(GetBindings());
        bool needsModifierFirmware = NeedsModifierFirmware();
        for (int i = 0; i < modifierButtons.Length; i++)
        {
            byte mask = modifierMasks[i];
            var selected = KeyboardLayout.ModifierNames.Where((name, bit) => (mask & (1 << bit)) != 0).ToArray();
            string label = String.Join("+", selected);
            modifierButtons[i].Content = mask == 0 ? "Modifiers…" :
                label.Length > 9 ? selected.Length + " modifiers" : label;
            var key = (KeyChoice)outputKeys[i].SelectedItem;
            modifierButtons[i].IsEnabled = !busy && !IsDisabled(key);
            if (IsDisabled(key))
            {
                modifierButtons[i].Content = "None";
                modifierButtons[i].ToolTip = "Disabled sends neither a key nor modifiers.";
                continue;
            }
            if (key == ModifierOnly && mask == 0)
            {
                modifierButtons[i].Content = "Choose...";
                modifierButtons[i].ToolTip = "Choose modifiers. An empty selection saves as Disabled.";
                continue;
            }
            modifierButtons[i].ToolTip = mask == 0 ? "Choose modifiers to hold with this key. Firmware export with modifiers requires " +
                MapperBuild.ModifierFirmware + "." : label;
        }
        resetButton.IsEnabled = !busy && changes > 0;
        exportButton.IsEnabled = !busy && firmware != null && changes > 0 && !needsModifierFirmware;
        UpdateFlashAction(changes);
        openButton.IsEnabled = !busy;
        saveProfileButton.IsEnabled = !busy;
        importProfileButton.IsEnabled = !busy;
        rows.IsEnabled = !busy;
        Find<ComboBox>("OrientationPicker").IsEnabled = !busy;
        if (busy)
            return;
        if (needsModifierFirmware)
            footerStatus.Text = "Load stock " + MapperBuild.ModifierFirmware + " to use this layout with modifiers.";
        else if (firmware == null)
            footerStatus.Text = "Load a stock firmware file to start.";
        else if (changes == 0)
            footerStatus.Text = "Choose an output key to change the firmware.";
        else
            footerStatus.Text = String.Format("{0} of 12 keys changed · Firmware v{1}", changes, firmware.Version);
    }

    private bool NeedsModifierFirmware()
    {
        return (firmware == null || !firmware.SupportsModifiers) && modifierMasks.Any(mask => mask != 0);
    }

    private string ProfileDirectory
    {
        get { return profilePath == null ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : Path.GetDirectoryName(profilePath); }
    }

    private void SaveProfile(object sender, RoutedEventArgs args)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Save Zero 2 keybind profile",
            Filter = KeybindProfile.Filter,
            DefaultExt = KeybindProfile.Extension,
            InitialDirectory = ProfileDirectory,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = profilePath == null ? "Zero2-keybinds" : Path.GetFileName(profilePath)
        };
        if (dialog.ShowDialog(window) != true)
            return;
        try
        {
            KeybindProfile.Save(dialog.FileName, GetBindings());
            profilePath = dialog.FileName;
            footerStatus.Text = "Saved " + Path.GetFileName(profilePath);
        }
        catch (Exception error) { ReportFileError(error, "Could not save the keybind profile"); }
    }

    private void ImportProfile(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Zero 2 keybind profile",
            Filter = KeybindProfile.Filter,
            InitialDirectory = ProfileDirectory,
            CheckFileExists = true
        };
        if (dialog.ShowDialog(window) != true)
            return;
        try { ApplyProfile(dialog.FileName); }
        catch (Exception error) { ReportFileError(error, "Could not import the keybind profile"); }
    }

    private void ApplyProfile(string path)
    {
        SetBindings(KeybindProfile.Load(path));
        profilePath = path;
        footerStatus.Text = "Imported " + Path.GetFileName(path) +
            (NeedsModifierFirmware() ? " · Modifiers require " + MapperBuild.ModifierFirmware + " firmware." : "");
    }

    private void OpenFirmware(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open a stock Zero 2 firmware file",
            Filter = "Zero 2 firmware packages (*.dat;*.zip)|*.dat;*.zip",
            InitialDirectory = firmwareDirectory,
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(window) == true)
            LoadFirmware(dialog.FileName);
    }

    private void ExportFirmware(object sender, RoutedEventArgs args)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export modified Zero 2 firmware",
            Filter = "Zero 2 firmware (*.dat)|*.dat",
            DefaultExt = ".dat",
            InitialDirectory = firmwareDirectory,
            AddExtension = true,
            OverwritePrompt = false,
            FileName = "Zero2_v" + firmware.Version + "_custom.dat"
        };
        if (dialog.ShowDialog(window) != true)
            return;
        ExportImage(dialog.FileName);
    }

    private async void FlashFirmware(object sender, RoutedEventArgs args)
    {
        KeyBinding[] bindings = GetBindings();
        var package = firmware;
        string version = package.VersionLabel;
        string operation = KeyboardLayout.CountChanges(bindings) == 0
            ? "flash stock " + version
            : "write the selected " + version + " remap";
        string change = "";
        if (connectedVersion.HasValue && connectedVersion.Value != package.VersionCode)
        {
            string verb = connectedVersion.Value > package.VersionCode ? "downgrade" : "upgrade";
            change = "This will " + verb + " the controller from v" + FirmwarePackage.FormatVersion(connectedVersion.Value) +
                " to " + version + ". ";
        }
        string hardwareCheck = package.RequiresGd32Target
            ? "The bootloader must identify a compatible GD32 flash target before the write can start. " : "";
        if (MessageBox.Show(window,
            change + "The updater will " + operation + " on the connected Zero 2. " +
            hardwareCheck +
            "If it is already in update mode, confirm it was running " + MapperBuild.UsbTargetFirmware + ". " +
            "Keep it charged and connected. Disconnect other 8BitDo devices and keep a stock copy for recovery.",
            "Confirm USB firmware write", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        busy = true;
        UpdateControls();
        string result = null;
        try
        {
            var pendingProbe = usbProbe;
            if (pendingProbe != null)
                await pendingProbe;
            var progress = new Progress<string>(message => { if (busy) footerStatus.Text = message; });
            await Task.Run(() => UsbFirmwareUpdate.Flash(package, bindings, progress));
            result = "USB write complete. Start with R + Start and test the keys.";
            usbStatus.Text = "The 8BitDo updater confirmed the write.";
        }
        catch (Exception error)
        {
            usbStatus.Text = "USB write was not confirmed.";
            result = "USB write was not confirmed.";
            ReportFileError(error, "USB firmware write did not complete");
        }
        finally
        {
            busy = false;
            UpdateControls();
            if (result != null)
                footerStatus.Text = result;
            RefreshUsbStatus();
        }
    }

    private void ExportImage(string path)
    {
        try
        {
            if (File.Exists(path))
                throw new IOException("Choose a new filename to keep the existing file.");
            byte[] image = firmware.CreateImage(GetBindings());
            AtomicFile.Write(path, image);
            footerStatus.Text = "Exported " + Path.GetFileName(path);
        }
        catch (Exception error)
        {
            ReportFileError(error, "Could not export firmware");
        }
    }

    private void ReportFileError(Exception error, string title)
    {
        MessageBox.Show(window, error.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void ShowFirmwareHelp(object sender, RoutedEventArgs args)
    {
        MessageBox.Show(window,
            "The editor accepts specific original Zero 2 images for v1.03, v1.04, v1.05, v1.06, and v1.08. " +
            "See the project README for stock file sources and SHA-256 fingerprints." + Environment.NewLine + Environment.NewLine +
            "Open the stock file for the version you want to write. Older packages cover the GD32 hardware. " +
            "The v1.06 and v1.08 packages also contain a Yichip image.",
            "Supported firmware files", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ShowInstallHelp(object sender, RoutedEventArgs args)
    {
        MessageBox.Show(window,
            "1. Connect your Zero 2 in normal mode with a data-capable micro-USB cable." + Environment.NewLine +
            "2. The app loads matching stock firmware automatically and downloads a missing v1.06 or v1.08 file from 8BitDo. " +
            "Use Open stock firmware to choose another version. " +
            "Stock v1.03, v1.04, and v1.05 require a verified GD32 flash target and support single-key mappings." + Environment.NewLine +
            "3. Choose your mappings and select Flash over USB. Confirm the write. " +
            "The editor switches the controller into update mode if needed." + Environment.NewLine +
            "4. After a successful update, start the Zero 2 with R + Start and test the keys on another device." +
            Environment.NewLine + Environment.NewLine +
            "If the bootloader does not answer, unplug the Zero 2, turn it off, press L + R + Start, then reconnect USB and retry.",
            "Install and verify", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] == "--usb-write")
            return UsbFirmwareUpdate.RunWorker(args[1], args[2]);

        var application = new Application();
        var editor = new FirmwareMapperWindow();
        if (args.Length == 1)
            editor.Window.Loaded += (sender, eventArgs) => editor.LoadFirmware(args[0]);
        return application.Run(editor.Window);
    }
}
