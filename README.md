# Zero2FirmwareMapper
![Project Screenshot](src/assets/screenshot.png)


A Windows tool for remapping the 8BitDo Zero 2’s Bluetooth keyboard mode. It changes the keys the controller sends to paired devices and supports USB flashing, firmware export, and reusable keybind profiles. Sorry, but it's 100% vibe coded. I've tested it with two different Zero 2 controllers and it has worked without issues. Perfect for use with Procreate/Clip Studio on an iPad, assuming you have a Windows PC to flash the controller with.

NB: You will need firmware version 1.06 or 1.08 in order to support key combinations such as Ctrl+Z, Ctrl+Y, Win+Shift+P, etc.

## Quick start

1. Extract the Windows ZIP from GitHub Releases and run `Zero2FirmwareMapper.exe`.
2. Connect one Zero 2 in normal mode with a micro-USB data cable. The mapper loads matching stock firmware and downloads a missing v1.06 or v1.08 file directly from 8BitDo. You can also choose **Open stock firmware**.
3. Assign keys on the controller map. Use **Save profile** and **Import profile** to reuse a layout.
4. Select the firmware write action and confirm, or select **Export firmware** to save a custom `.dat`. To upgrade or downgrade, open the stock file for the version you want to write.
5. After flashing, disconnect USB and press **R + Start** to test the mappings in keyboard mode.

If the bootloader does not respond, unplug the controller, turn it off, press **L + R + Start**, then reconnect USB and retry. The first flash downloads and verifies the 8BitDo Windows updater library. Keep a copy of your stock firmware for recovery. [8BitDo support](https://support.8bitdo.com/#zero2)

## Stock firmware

The release ZIP contains the mapper and its documentation. Automatic downloads use 8BitDo’s updater server and are verified by version and SHA-256 before caching in `%LOCALAPPDATA%\Zero2FirmwareMapper\firmware`. If a download fails, use **Retry download** or **Open stock firmware**.

For local auto-loading, save the original package as `Zero2_Firmware_v1.xx.dat` or `Zero2_Firmware_v1.xx.zip` in a `firmware` folder beside the executable, using the actual version in the filename.

| Version | Mapping and USB support | 8BitDo download |
| --- | --- | --- |
| v1.03 | Single keys, GD32 target required | [ZIP](https://download.8bitdo.com/Firmware/Controller/Zero2/Zero2_Firmware_v1.03.zip) |
| v1.04 | Single keys, GD32 target required | [ZIP](https://download.8bitdo.com/Firmware/Controller/Zero2/Zero2_Firmware_v1.04.zip) |
| v1.05 | Single keys, GD32 target required | [ZIP](https://download.8bitdo.com/Firmware/Controller/Zero2/Zero2_Firmware_v1.05.zip) |
| v1.06 | Single keys and modifiers, GD32 and Yichip images | [DAT](http://dl.8bitdo.com:8080/firmwareFile/upload/3832eccc-c022-4f34-9f51-f13eb33b18ef.dat) |
| v1.08 | Single keys and modifiers, GD32 and Yichip images | [DAT](http://dl.8bitdo.com:8080/firmwareFile/upload/69749f0f-bdf5-447c-be6a-d32f1394ed1e.dat) |

## Build and license

Run `./build.ps1` in PowerShell on Windows with .NET Framework 4.x. It builds `dist\Zero2FirmwareMapper.exe`.

Use at your own risk. Firmware writes can make a controller unusable. See the [EULA](EULA.md) and [third-party notices](THIRD-PARTY-LICENSE.txt). The firmware codec uses documentation and constants from [8CryptDo](https://github.com/aeromodes/8cryptdo).
