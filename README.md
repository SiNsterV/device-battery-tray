# Device Battery Tray

A Windows tray app that shows the battery levels of connected devices. It runs on 64-bit Windows 10 version 2004 or later and Windows 11.

1. Download and run the app. [DeviceBatteryTray.exe](https://github.com/SiNsterV/device-battery-tray/releases/latest/download/DeviceBatteryTray.exe)
2. Hover over the battery icon near the clock. If Windows has hidden the icon, open the tray overflow menu using **^**. Drag the icon onto the taskbar to keep it visible.
3. Right-click the icon to open the **Refresh** and **Exit** commands.

The panel refreshes every 30 seconds. Its animations follow the Windows accessibility setting. The app reads battery levels reported by Windows, the standard Bluetooth LE Battery Service, and compatible Logitech HID++ devices connected over USB. If a connected device provides no battery level, the panel shows **Unavailable**.

- **DualSense and DualSense Edge** report approximate levels over USB or in enhanced Bluetooth reports. To enable enhanced Bluetooth reports, right-click the tray icon and select **Read DualSense battery over Bluetooth…**. This mode lasts until the controller is turned off and may affect games that use DirectInput.
- **Niceboy Stellar** reports an approximate level through the headset control channel when Windows has no reading. The app reads it when you open the panel or select **Refresh** and reuses the result for up to one minute when you hover again.

## Build

Build with .NET SDK 10 or later. The resulting `dist\DeviceBatteryTray.exe` includes the .NET runtime.

```powershell
dotnet publish .\DeviceBatteryTray\DeviceBatteryTray.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o .\dist
```

Battery report references. [Linux DualSense driver](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-playstation.c), [SDL enhanced controller reports](https://wiki.libsdl.org/SDL3/SDL_HINT_JOYSTICK_ENHANCED_REPORTS), [Logitech HID++](https://github.com/torvalds/linux/blob/master/drivers/hid/hid-logitech-hidpp.c), [PipeWire headset battery reporting](https://github.com/PipeWire/pipewire/blob/master/spa/plugins/bluez5/backend-native.c)
