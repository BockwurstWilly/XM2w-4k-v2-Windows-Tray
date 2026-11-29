# XM2w 4k v2 Windows Tray – battery monitor & settings

An **unofficial**, lightweight Windows tray app for the **Endgame Gear XM2w 4k v2** wireless mouse.

- Shows the **battery level in the system tray** (number + level bar), all the time
- **Starts with Windows**, no window, no background service
- A **settings window** with the options the official configuration tool sends to the mouse
- Small, open source, no network access, no telemetry

> Not affiliated with or endorsed by Endgame Gear. "Endgame Gear" and "XM2w" are trademarks of their owner.
> Use at your own risk.

## Download

Get the latest build from the [Releases](../../releases) page:

| File | Notes |
|---|---|
| `XM2wBatteryTray-<version>-win-x64.zip` | Self-contained, runs on any 64-bit Windows 10/11 |
| `XM2wBatteryTray-<version>-win-x64-small.zip` | Smaller, needs the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) |

Unzip anywhere (for example `%LOCALAPPDATA%\Programs\XM2wBattery`) and run `XM2wBattery.exe`.
The first start enables autostart; you can turn it off in the tray menu.

## Tray icon

| Icon | Meaning |
|---|---|
| Number, green / yellow / red | Battery percent over the wireless dongle |
| Blue lightning bolt | Mouse is connected with the cable (charging or full) |
| `?` | Mouse or dongle not found, or the mouse is asleep |

- Hover: tooltip with the status and the time of the last update
- Left click: balloon with the status
- **Double click: opens the settings window**
- Right click: menu (Mouse settings, Refresh now, Polling interval, Start with Windows, Exit)
- Warnings at 20 % and 10 %

While charging over the cable the mouse does not report a usable percentage, so the tray shows the last
wireless reading instead.

## Settings window

| Tab | Settings |
|---|---|
| **Basic** | Number of CPI levels, active level, CPI 1–4 (X/Y separately if you want), lift-off distance, angle snapping, ripple control, LED off on lift-off |
| **Advanced** | Polling rate (4000 / 2000 / 1000 / 125 Hz), motion sync, slamclick filter, glass mode, force max sensor FPS, sensor angle, multiclick filter per button, SPDT left/right (GX Speed / GX Safe) |
| **Buttons** | Right, middle, forward, back, wheel up/down: mouse buttons, scrolling, CPI cycle, media keys, browser, explorer, disabled |
| **Power** | Power saving and deep sleep, each with a timeout of 1–120 minutes |

- **Apply** writes only the settings that changed, then reads them back from the mouse to check them.
- Before every write and before a factory reset the previous settings are saved to
  `%LOCALAPPDATA%\XM2wBattery\Backups`. **Restore …** writes such a backup back to the mouse.
- On cable the polling rate is fixed at 1000 Hz by the firmware, so the field is locked there.

### Not included

- Keyboard-key and fixed-CPI button assignments (existing ones are kept and shown as "unchanged")
- Remapping the left button and the CPI button (not possible in the official tool either)
- Left-handed mode
- Motion jitter filter, surface calibration and sensor power mode: in the official tool v1.02 these buttons
  don't send anything to the mouse

The units of the multiclick filter and the sensor angle are not documented.

## Tested

- Battery reading over the dongle and over the cable
- Reading and writing settings over the dongle (write identical values, toggle a setting and back, verified by
  read-back)
- **Not tested yet:** writing settings over the cable, factory reset and restore. Reports are welcome.

If something goes wrong, the mouse can be reset in hardware: hold left, right and middle button for 3 seconds
(per the official tool).

## How it works

The app talks to the mouse the same way the official tool does: 64-byte HID feature reports (report ID `0xA1`)
on the vendor collection (usage page `0xFF01`, usage `0x02`) of VID `0x3367`, PID `0x1970` (4K dongle) or
`0x1982` (cable). The protocol was worked out by static analysis of the official configuration tool; the
official tool is not included here.

| Command | Purpose |
|---|---|
| `0xB4` | Battery percent (reply byte 16) |
| `0x12` | Read the 1024-byte settings block (reply in report `0xA0`) |
| `0x14` / `0x15` / `0x16` | Write basic / advanced / button settings |
| `0x13` | Factory reset |
| `0x0F` | Wireless connection check |

See [`Hid.cs`](Hid.cs) and [`MouseConfig.cs`](MouseConfig.cs) for the details and the byte layout of the
settings block.

## Building

Requires the .NET 8 SDK.

```powershell
dotnet publish XM2wBattery.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true
```

Diagnostic command-line switches: `--probe`, `--probe-all`, `--dump-config`, `--settings`.

## Uninstall

Untick **Start with Windows** in the tray menu (or delete the `XM2wBattery` value under
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`), exit the app and delete its folder.
Settings are stored in `HKCU\Software\XM2wBattery`, backups in `%LOCALAPPDATA%\XM2wBattery`.

## License

MIT, see [LICENSE](LICENSE).
