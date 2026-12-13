# OpenStrip Controller

A lightweight, **100% offline**, open-source Windows controller for Artery AT32F4xx (`VID_2E3C&PID_5740`) USB-serial ambient LED light strips — built as a clean, privacy-respecting replacement for the proprietary `Ansnake` desktop app.

- **Default UI Language:** Traditional Chinese (`繁體中文`), with live in-app switching to `English`
- **Zero Network Code:** Does not reference `System.Net`, `System.Net.Http`, sockets, telemetry, ads, or auto-updaters
- **Zero Dependencies:** Compiles to a single ~95 KB standalone `.exe` using Windows' built-in `.NET Framework 4.8` compiler (`csc.exe`)

## Why Replace `Ansnake.exe`?

Static inspection of the original `Ansnake.exe` desktop software showed:
- An ad/tracking service (`Ansnake.AdApiService`) contacting `www.ansnake.com:8885`
- `AutoUpdater.NET.dll` downloading and running remote updates
- Bundled `WebView2`, a local TCP listener, and Windows Firewall rule code running alongside continuous screen capture

**OpenStrip Controller** talks directly to the stock USB-serial LED controller over COM port (`115200 8N1`) with zero internet access and zero background bloat.

## Features

- **Screen Ambient Tracking (螢幕追光):** High-DPI-aware edge color sync with live miniature screen + ambient glow preview, monitor selector, 2/3/4-side or bottom-only strip layouts, CW/CCW direction, LED count (1–180), start shift, capture depth %, target FPS, temporal smoothing, and automatic black-bar detection (letterbox & pillarbox).
- **Solid Color & Built-in Strip Effects (純色背光 / 內建燈效):** Custom color picker, 10 quick preset swatches, and all 11 hardware MCU animations (Rainbow, Ocean, Lightning, Breathing, Flame, Aurora, Particle, Christmas, Vagaries, Summer, Arctic).
- **Color Calibration (色彩校正):** Master brightness, gamma curve, vibrance, minimum brightness floor, dark cutoff, per-channel R/G/B white balance, and strip wire color order (`RGB`, `GBR`, `BRG`, `RBG`, `GRB`, `BGR`).
- **Modern Dark UI & Tray Integration:** Native Windows dark title bar, crisp 100%–200% DPI scaling with no scrollbars, live `繁體中文` / `English` toggle, minimize-to-tray, optional Start with Windows (`HKCU\...\Run`), and automatic lights-off on Windows Lock, Sleep, or App Exit.

## Download or Build From Source

- **Prebuilt binary:** Download `OpenStripController.exe` from the [Releases](../../releases) page.
- **Build yourself (no Visual Studio or SDK required):**

```powershell
.\build.ps1
```

This compiles `src\*.cs` directly using `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` into `OpenStripController.exe`.

## Switching From Ansnake

1. Exit `Ansnake` from the system tray (only one app can open the controller's COM port at a time).
2. Remove `Ansnake.lnk` from `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup` (or uninstall via `%APPDATA%\Ansnake\uninst.exe` — Windows' built-in USB Serial driver remains active).
3. Run `OpenStripController.exe` — it auto-detects `VID_2E3C&PID_5740` and connects automatically.
4. *(Optional)* Enable **開機自動啟動 / Start automatically with Windows** in **裝置與系統 / Device & System**.

## Reverse-Engineered Serial Protocol (`VID_2E3C&PID_5740`, 115200 8N1)

| Command | Bytes Sent | Description |
| --- | --- | --- |
| Handshake / Probe | `41 64 30` (`"Ad0"`) | Replies with 1 byte (`b & 0x80 == 0x80`): `0x80–0x83` Screen Chase Light, `0x84–0x87` ARGB Fan, `0x88–0x8B` Desk Light, `0x8C–0x8F` Pillar Light |
| Live RGB Frame | `41 64 61` (`"Ada"`) + 540 bytes | 180 × `(R, G, B)` bytes (unused LEDs zero-padded; all zeros turns strip off) |
| Solid Color Frame | `41 64 6C` (`"Adl"`) + 540 bytes | 180 × `(R, G, B)` bytes |
| Built-in MCU Effect | `41 64 <0x61 + mode>` | 3-byte command (`mode` = 2..10, 12..13), refreshed every 1 s |

## License

[MIT](LICENSE)
