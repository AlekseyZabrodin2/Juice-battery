# Juice

A small Windows tray utility that shows the battery level of wireless devices.

Русская версия: [README.ru.md](README.ru.md)

## Features

- Logitech mice and keyboards through **Logi Bolt** and **Unifying** receivers (HID++ 2.0). Logi Options+ is not required.
- Bluetooth devices for which Windows reports a battery percentage (headphones, mice, keyboards).
- Square device tiles, up to three per row; the window resizes to the number of devices.
- Tray icon with a 3-second colored battery preview.
- Notifications when a connected device reaches the low or critical threshold.
- Settings: poll interval, thresholds, notifications, autostart, minimize and close to tray.
- Remembers the last known charge of devices that are off or out of range.
- One running instance. A second launch brings the window forward.

## Requirements

- Windows 10 22H2 or Windows 11
- .NET 10 Desktop Runtime (unless you use a self-contained build)
- A Logi Bolt or Unifying receiver for Logitech wireless devices

## Usage

Run `Juice.exe`. The window shows a card for each device with battery.

- The gear icon opens **Settings**: poll interval, warning and critical thresholds, notifications, startup.
- The refresh icon polls devices immediately.
- Hover the tray icon to see a one-line battery summary for 3 seconds.
- Double-click the tray icon to open the window. Exit from the tray menu.

Start hidden with:

```text
Juice.exe --tray
```

## Supported devices

| Source | What Juice reads |
| --- | --- |
| Logi Bolt / Unifying | Devices in receiver slots 1–6 that speak HID++ 2.0 |
| Bluetooth Classic (`BTHENUM`) | Devices with a Windows battery property |

Bluetooth LE devices without a Classic pairing, and devices for which Windows does not expose battery, are not shown.

## Data on disk

Everything stays on the PC. There is no account and no cloud.

| Path | Contents |
| --- | --- |
| `%LocalAppData%\Juice\settings.json` | App settings |
| `%LocalAppData%\Juice\devices.json` | Last known Logitech and Bluetooth battery |
| `%LocalAppData%\Juice\logs\juice.log` | Application log (daily, 7 files) |

Default poll interval is 60 seconds. Low battery is 20%, critical is 10%.

## Build from source

```powershell
dotnet build Juice.slnx
dotnet test Juice.Tests/Juice.Tests.csproj
```

## License

[MIT](LICENSE). Copyright (c) 2025 Aleksey Zabrodin.
