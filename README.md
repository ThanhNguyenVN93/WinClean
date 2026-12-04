# WinClean

A free, all-in-one Windows cleanup and optimization toolkit for Windows 10/11, built with C# and WinForms. WinClean bundles 50+ focused tools — registry cleaning, disk/battery/software health, privacy, uninstallers, file recovery and more — into a single fast, native desktop app with full English/Vietnamese bilingual support.

## Features

### Cleaning
- **1-Click Maintenance** — scan and repair common issues (registry, tracks, temp files) in one click, with a live Software Health score
- **Registry Cleaner** — scan and fix invalid registry entries (MUI Cache, App Paths, SharedDLLs, unused software), with automatic backup before any change
- **Tracks Eraser** — erase Windows, browser, and app activity history/cache across all profiles
- **Temporary Files Cleaner** — clean system/user temp folders and browser/app caches
- **Advanced Browser Cleanup** — clean cache, cookies, history, and autofill across all Chrome/Edge/Brave/Firefox profiles
- **Context Menu Cleaner** — remove leftover right-click context menu entries from uninstalled software
- **Duplicate File Finder** — find and remove byte-identical duplicate files
- **Large File Finder** — find large files eating up disk space
- **Empty Folders** — scan and delete empty folders (including nested)
- **File Shredder** — securely overwrite and delete files/folders beyond recovery

### System Health & Performance
- **Disk Space Analyzer** — TreeSize-style treemap of what's using your disk
- **Disk Health** — SMART temperature, SSD wear, power-on hours, and read/write errors
- **Check Disk** — scan for file system errors and bad sectors (like `chkdsk`)
- **Memory Optimizer** — free unused RAM working sets
- **RAM/Disk Benchmark** — view RAM usage, top RAM-hungry processes, quick disk read/write speed test
- **Battery Health** — battery wear %, charge cycle count, full-charge vs. design capacity
- **Boot Time Analyzer** — trend analysis of Windows boot time from the Event Log
- **Software Health Check** — single score combining Windows Update status, unsigned autostart items, and pending restarts
- **Defrag** — real HDD defragmentation (`Optimize-Volume`) and safe registry compaction scheduled for next boot

### Startup & Background Load
- **Startup Manager** — manage apps that launch with Windows, with impact rating
- **Service Optimizer** — review and disable unnecessary Windows Services, with built-in risk guidance
- **Task Scheduler** — manage and disable unnecessary scheduled tasks
- **Advanced Autoruns** — Run keys, Services, Scheduled Tasks, and Shell Extensions in one table with digital signature status (Sysinternals Autoruns-style)
- **Game/Performance Mode** — quickly switch between High Performance and Balanced power plans
- **Power Plan Manager** — compare and switch between Power Saver / Balanced / High Performance plans

### Apps & Files
- **Advanced Uninstaller** — uninstall apps, force-remove broken installs, and scan for leftovers
- **Software Update** — scan and update installed apps via `winget`
- **Shortcut Fixer** — find and remove broken shortcuts on Desktop/Start Menu
- **Font Manager** — list installed fonts and remove duplicates
- **File Lock Finder** — find which process is locking a file/folder you can't delete or open
- **File Encrypter** — password-based AES-256 file encryption/decryption with its own extension
- **File Splitter** — split a large file into parts and merge them back with a manifest
- **File Undelete** — recover deleted files via Recycle Bin, Previous Versions (VSS), or a deep sector scan on HDDs
- **Driver Backup** — scan, classify, and back up third-party drivers by OEM/Mainboard, Chipset, and Other groups

### Network
- **Network Optimizer** — flush DNS, reset Winsock/TCP-IP, quickly switch public DNS
- **Bandwidth Monitor** — real-time network speed per adapter
- **Hosts File & Firewall** — safely manage the hosts file (with backup/restore) and Windows Firewall rules

### Privacy & Security
- **Privacy Manager** — view and revoke per-app Camera, Microphone, Location, and Notification access
- **Browser Extensions** — list Chrome/Edge/Brave extensions with disk size to find and remove heavy ones
- **Process Manager** — view running processes, CPU/RAM usage, and end frozen/heavy ones
- **Wi-Fi Passwords** — view passwords of Wi-Fi networks saved on this PC
- **Windows Update** — pause updates, check now, and view/remove installed update history

### Productivity
- **Clipboard History** — review and re-paste recently copied text, pin frequently used items (global hotkey `Ctrl+Alt+H`)
- **Hotkey Manager** — best-effort listing of hotkeys assigned to shortcuts and PowerToys modules on this PC
- **Quick Search** — instant file/folder search across all drives (uses Everything if installed, otherwise a local index)
- **System Restore** — create restore points and launch Windows' own restore wizard
- **System Information** — CPU, RAM, mainboard, drives, display, network, and other hardware info

### App-level
- **Restore Center** — manage backups and restore registry changes made by WinClean
- **Ignore List** — items excluded from scans
- **Logs** — cleaning activity history
- **Settings** — theme, language (English/Vietnamese), backups, startup behavior

## Tech Stack

- **.NET 8.0** (`net8.0-windows`), WinForms
- [Guna.UI2.WinForms](https://github.com/jaytrairat/Guna.UI2-WinForms) 2.0.5.1 for modern UI controls
- `System.Management` (WMI) and `System.ServiceProcess.ServiceController`
- Native Win32 interop (P/Invoke) for global hotkeys and `wlanapi.dll` Wi-Fi profile access

## Requirements

- Windows 10 or Windows 11
- **Administrator privileges** — the app requests elevation on launch (`app.manifest`), since most cleanup/optimization operations require admin rights
- [.NET 8.0 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) if running a framework-dependent build (not needed for a self-contained publish)

## Building & Running

Clone the repository and build with the .NET SDK:

```powershell
git clone https://github.com/ThanhNguyenVN93/WinClean.git
cd WinClean/src/frm_cleanup
dotnet build -c Release
```

To publish a self-contained, single-file executable:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The published executable will be under `bin\Release\net8.0-windows\win-x64\publish\WinClean.exe`. Run it — Windows will prompt for Administrator elevation (UAC) on launch.

## License

Copyright © ThanhNguyenVN93 2026. All rights reserved.
