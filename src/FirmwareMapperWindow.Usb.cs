using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;

internal sealed partial class FirmwareMapperWindow
{
    private Task<UsbReading> usbProbe;
    private TextBlock usbConnection;
    private TextBlock followFirmwareAction;
    private TextBlock retryStockDownloadAction;
    private int? connectedVersion;
    private int? downloadingStockVersion;
    private readonly Dictionary<int, string> stockDownloadErrors = new Dictionary<int, string>();
    private bool followConnectedFirmware = true;
    private string connectionMessage = "Checking for a connected Zero 2…";

    private void StartUsbMonitor()
    {
        usbConnection = Find<TextBlock>("UsbConnection");
        followFirmwareAction = Find<TextBlock>("FollowFirmwareAction");
        retryStockDownloadAction = Find<TextBlock>("RetryStockDownloadAction");
        Find<Hyperlink>("FollowFirmware").Click += (sender, args) =>
        {
            followConnectedFirmware = true;
            AutoLoadConnectedFirmware(true);
        };
        Find<Hyperlink>("RetryStockDownload").Click += (sender, args) =>
        {
            if (connectedVersion.HasValue)
            {
                stockDownloadErrors.Remove(connectedVersion.Value);
                AutoLoadConnectedFirmware(true);
            }
        };
        usbConnection.Visibility = Visibility.Visible;
        usbStatus.Text = "Flash over USB switches the controller into update mode if needed.";
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (sender, args) => RefreshUsbStatus();
        window.Loaded += (sender, args) =>
        {
            RefreshUsbStatus();
            timer.Start();
        };
        window.Closed += (sender, args) => timer.Stop();
    }

    private async void RefreshUsbStatus()
    {
        if (busy || usbProbe != null)
            return;

        usbProbe = Task.Run(() => ReadConnectedFirmware());
        try
        {
            UsbReading reading = await usbProbe;
            if (!busy && window.IsLoaded)
                ShowUsbReading(reading);
        }
        finally
        {
            usbProbe = null;
        }
    }

    private void ShowUsbReading(UsbReading reading)
    {
        connectedVersion = reading.Version;
        connectionMessage = reading.Message;
        AutoLoadConnectedFirmware(false);
        UpdateFlashAction(KeyboardLayout.CountChanges(GetBindings()));
    }

    private void AutoLoadConnectedFirmware(bool force)
    {
        if (!followConnectedFirmware)
            return;

        if (!connectedVersion.HasValue)
        {
            if (force || (firmware == null && !downloadingStockVersion.HasValue))
                ClearAutomaticFirmware("Connect the Zero 2 in normal mode to load its stock firmware.");
            return;
        }

        int version = connectedVersion.Value;
        if (!force && firmware != null && firmware.VersionCode == version)
            return;

        FirmwarePackage stock;
        string path;
        if (StockFirmwareCatalog.TryLoad(version, out stock, out path))
        {
            stockDownloadErrors.Remove(version);
            SetLoadedFirmware(stock, path, true);
            return;
        }

        string label = "v" + FirmwarePackage.FormatVersion(version);
        string error;
        if (!StockFirmwareCatalog.CanDownload(version))
            ClearAutomaticFirmware("No verified stock file found for " + label + ".");
        else if (stockDownloadErrors.TryGetValue(version, out error))
            ClearAutomaticFirmware(error);
        else if (downloadingStockVersion == version)
            ClearAutomaticFirmware("Downloading stock " + label + " from 8BitDo…");
        else if (downloadingStockVersion.HasValue)
            ClearAutomaticFirmware("Waiting to download stock " + label + "…");
        else
            DownloadConnectedStock(version, label);
    }

    private async void DownloadConnectedStock(int version, string label)
    {
        downloadingStockVersion = version;
        ClearAutomaticFirmware("Downloading stock " + label + " from 8BitDo…");
        var dispatcher = window.Dispatcher;
        Tuple<FirmwarePackage, string> stock = null;
        string failure = null;
        try
        {
            stock = await Task.Run(() =>
            {
                string path;
                var package = StockFirmwareCatalog.Download(version, out path);
                return Tuple.Create(package, path);
            }).ConfigureAwait(false);
        }
        catch (WebException)
        {
            failure = "Could not download stock " + label + " from 8BitDo. Retry or open a stock file.";
        }
        catch (InvalidDataException error)
        {
            failure = error.Message + " Retry or open a stock file.";
        }
        catch (IOException error)
        {
            failure = "Could not download or save stock " + label + ". " + error.Message;
        }
        catch (UnauthorizedAccessException)
        {
            failure = "Windows denied access to the stock firmware cache. Retry or open a stock file.";
        }

        try
        {
            await dispatcher.InvokeAsync(() =>
            {
                downloadingStockVersion = null;
                if (failure != null)
                    stockDownloadErrors[version] = failure;
                if (!window.IsLoaded || busy)
                    return;
                if (stock != null && followConnectedFirmware && connectedVersion == version)
                    SetLoadedFirmware(stock.Item1, stock.Item2, true);
                AutoLoadConnectedFirmware(false);
            }).Task.ConfigureAwait(false);
        }
        catch (TaskCanceledException)
        {
            // The window closed before it could display the download result.
        }
    }

    private void ClearAutomaticFirmware(string message)
    {
        if (firmware == null && firmwareStatus.Text == message)
            return;
        firmware = null;
        firmwareStatus.Text = message;
        firmwareName.Visibility = Visibility.Collapsed;
        UpdateControls();
    }

    private void UpdateFlashAction(int changes)
    {
        bool canFlash = firmware != null && firmware.SupportsUsbFlash;
        bool incompatible = canFlash && connectedVersion.HasValue &&
            !MapperBuild.SupportsUsbSource(connectedVersion.Value, firmware.VersionCode);
        flashButton.IsEnabled = !busy && canFlash && !incompatible && !NeedsModifierFirmware();
        if (!canFlash)
            flashButton.Content = "Flash over USB…";
        else if (!incompatible && connectedVersion.HasValue && connectedVersion.Value > firmware.VersionCode)
            flashButton.Content = "Downgrade to " + firmware.VersionLabel + "…";
        else if (changes == 0)
            flashButton.Content = "Flash stock " + firmware.VersionLabel + "…";
        else
            flashButton.Content = "Flash " + firmware.VersionLabel + " over USB…";

        if (usbConnection != null)
        {
            followFirmwareAction.Visibility = followConnectedFirmware ? Visibility.Collapsed : Visibility.Visible;
            followFirmwareAction.IsEnabled = !busy;
            bool canRetry = followConnectedFirmware && firmware == null && connectedVersion.HasValue &&
                stockDownloadErrors.ContainsKey(connectedVersion.Value);
            retryStockDownloadAction.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
            retryStockDownloadAction.IsEnabled = !busy && !downloadingStockVersion.HasValue;
            string message = connectionMessage;
            if (incompatible)
                message += " Flashing " + firmware.VersionLabel + " requires " + MapperBuild.UsbTargetFirmware + " on the controller.";
            if (usbConnection.Text != message)
                usbConnection.Text = message;
        }
    }

    private static UsbReading ReadConnectedFirmware()
    {
        try
        {
            using (var exclusive = new Mutex(false, UsbFirmwareUpdate.UsbMutexName))
            {
                try
                {
                    if (!exclusive.WaitOne(0))
                        return new UsbReading(null, "The USB updater is busy.");
                }
                catch (AbandonedMutexException)
                {
                    // Windows transferred ownership after a previous updater exited.
                }

                try
                {
                    if (Zero2Usb.IsInUpdateMode())
                        return new UsbReading(null, "Zero 2 is in update mode. Connect in normal mode to read its firmware version.");
                    int? version = Zero2Usb.TryReadRuntimeVersion();
                    return version.HasValue
                        ? new UsbReading(version, "Connected firmware v" + FirmwarePackage.FormatVersion(version.Value))
                        : new UsbReading(null, "Connect one Zero 2 with a USB data cable to read its firmware version.");
                }
                finally
                {
                    exclusive.ReleaseMutex();
                }
            }
        }
        catch (IOException error)
        {
            return new UsbReading(null, error.Message);
        }
        catch (Win32Exception error)
        {
            return new UsbReading(null, "Could not check the USB connection. " + error.Message);
        }
    }

    private sealed class UsbReading
    {
        public readonly int? Version;
        public readonly string Message;

        public UsbReading(int? version, string message)
        {
            Version = version;
            Message = message;
        }
    }
}
