# frm_cleanup — Kế hoạch phát triển

## Tổng quan / Overview
Tool dọn dẹp Windows thay thế Glary Utilities (phần Cleaner + Optimizer).
C# WinForms, Guna.UI2, .NET 4.7.2 hoặc 4.8.
Author: ThanhCode93

---

## MODULE 1: Registry Cleaner

### Mô tả
Scan và dọn các mục registry rác, tương tự Glary Utilities Registry Cleaner.
User chọn từng mục muốn scan bằng checkbox (TreeView hoặc CheckedListBox).

### Các mục scan (sections)

| # | Tên mục | Mô tả kỹ thuật |
|---|---------|----------------|
| 1 | Registry Integrity | Kiểm tra key hỏng, giá trị rỗng, key trỏ đến path không tồn tại |
| 2 | Adware and Spyware | Các key liên quan adware thường gặp trong registry |
| 3 | Unused Software | Uninstall keys của phần mềm đã xóa nhưng còn entry |
| 4 | Custom Controls | OCX/ActiveX không còn file tương ứng |
| 5 | File Extensions | Extension không có ProgID hợp lệ |
| 6 | File Associations | ProgID trỏ đến app không tồn tại |
| 7 | Start Menu | Shortcut trong Start Menu trỏ đến file không tồn tại |
| 8 | Shared Programs | SharedDLLs count sai hoặc file không còn |
| 9 | Software Locations | App path trong registry nhưng exe không tồn tại |
| 10 | Add/Remove Programs | Uninstall entry còn nhưng phần mềm đã biến mất |
| 11 | Windows Fonts | Font được đăng ký nhưng file .ttf/.otf không còn |
| 12 | Help and Resources | Link Help (CHM, URL) không còn hợp lệ |
| 13 | Sounds and Appevents | Sound scheme trỏ đến file .wav không tồn tại |
| 14 | MRU and History Lists | Most Recently Used lists (Recent docs, Run history...) |
| 15 | Device Drivers | Driver entry trong registry nhưng không còn thiết bị/file |
| 16 | Windows Services | Service key còn nhưng binary path không tồn tại |
| 17 | Virtual Devices | Virtual device entry không hợp lệ |
| 18 | ARP Cache | Cache ARP trong registry (ít ảnh hưởng, xem xét bỏ) |
| 19 | MUI Cache | Cache tên hiển thị app đã bị xóa |
| 20 | Application Settings | Settings key của app không còn được cài |
| 21 | Firewall Settings | Rule firewall trỏ đến app không còn tồn tại |
| 22 | Invalid Shortcut | Shortcut (.lnk) đăng ký trong registry nhưng file không tồn tại |

### Registry paths chính cần scan

```
HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\
HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\
HKLM\SOFTWARE\Classes\
HKCU\SOFTWARE\Classes\
HKLM\SOFTWARE\Microsoft\Shared Tools\MSInfo
HKLM\SYSTEM\CurrentControlSet\Services\
HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts
HKCU\SOFTWARE\Microsoft\Windows\ShellNoRoam\MUICache
HKCU\SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Compatibility Assistant\Store
HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RecentDocs
HKLM\SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules
HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\
```

### Logic xử lý

1. **Scan** — Duyệt từng section được chọn, kiểm tra từng key/value
2. **Kết quả** — Hiển thị danh sách registry entry lỗi (path + lý do)
3. **Preview** — User xem trước danh sách trước khi xóa
4. **Backup** — Export file .reg backup tự động trước khi xóa (bắt buộc)
5. **Clean** — Xóa các entry đã chọn
6. **Undo** — Import lại file .reg backup nếu có vấn đề

### UI dự kiến
- Panel trái: CheckedListBox các section (có icon riêng từng mục, check all mặc định)
- Nút **[Scan]** → progress bar → hiển thị kết quả
- DataGridView kết quả: Path | Value | Lý do lỗi | Checkbox
- Nút **[Select All]** / **[Deselect All]**
- Nút **[Backup & Fix]** — luôn tạo .reg backup trước khi xóa
- Label hiển thị: "X issues found", "Backup saved to: ..."

### Thứ tự ưu tiên — MVP (an toàn, hiệu quả rõ)
- [ ] **Unused Software** — Uninstall keys của app đã xóa
- [ ] **MUI Cache** — An toàn tuyệt đối, chỉ cache tên hiển thị
- [ ] **File Extensions** — Extension không có ProgID hợp lệ
- [ ] **File Associations** — ProgID trỏ đến app không tồn tại
- [ ] **Invalid Shortcut / Start Menu** — Dễ kiểm tra, user thấy kết quả rõ
- [ ] **Software Locations / App Paths** — App path exe không tồn tại
- [ ] **Shared Programs** — SharedDLLs count

### Mục thận trọng — làm sau
- **Registry Integrity** — Dễ false positive, cần whitelist kỹ
- **Windows Services** — Nguy hiểm nếu xóa nhầm system service
- **Device Drivers** — Tương tự Services
- **Adware and Spyware** — Cần database tham chiếu (có thể dùng danh sách tĩnh)
- **Firewall Settings** — Cần parse rule format phức tạp

---

## MODULE 2: Tracks Eraser (Xóa dấu vết)

> **BleachBit không có module này theo kiểu có cấu trúc rõ ràng.**
> Đây là điểm khác biệt quan trọng của frm_cleanup.

### UI
TreeView với checkbox — parent node là nhóm, child node là từng mục.
Logic: Chọn mục → Scan (đếm items) → Preview → Xóa → Done.
Detect browser cài đặt: check path tồn tại trước khi show node — nếu không cài thì ẩn/disable.

---

### Windows (12 mục)

| Mục | Path / API |
|-----|-----------|
| Windows Recent Documents | `%APPDATA%\Microsoft\Windows\Recent\` |
| Quick Access / Jump List | `%APPDATA%\Microsoft\Windows\Recent\AutomaticDestinations\` + `CustomDestinations\` |
| Windows Start Menu Run | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\RunMRU` |
| Microsoft Common Dialog - File/Folder Lists | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32\` |
| Start Menu Search | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\WordWheelQuery` |
| Windows Clipboard | Win32 API: `OpenClipboard` / `EmptyClipboard` |
| Windows Temporary Files | `%TEMP%`, `%TMP%`, `%WINDIR%\Temp\` |
| Windows Recycle Bin | Shell API: `SHEmptyRecycleBin` |
| Start Menu Click History | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\` |
| My Network Places | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ComputerDescriptions` |
| Windows Event Logs | `wevtutil cl` hoặc `EventLog` service |
| Game Explorer | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\GameUX\` |

---

### Browsers

**Sub-items của mỗi browser (nếu có):**
- History
- Cookies
- Internet Cache
- Saved Form Information
- Download History
- Session
- *(IE thêm: Index.dat files, Auto Complete Passwords)*

**Chromium-based — SQLite files:**
| Item | File |
|------|------|
| History | `History` (tables: visits, urls) |
| Cookies | `Network\Cookies` |
| Internet Cache | folder `Cache\` |
| Saved Form Information | `Web Data` (table: autofill) |
| Download History | `History` (table: downloads) |
| Session | folder `Sessions\` |

**Firefox-based — SQLite files:**
| Item | File |
|------|------|
| History | `places.sqlite` (moz_historyvisits) |
| Cookies | `cookies.sqlite` |
| Internet Cache | folder `cache2\` |
| Saved Form Information | `formhistory.sqlite` |
| Download History | `places.sqlite` (moz_annos) |
| Session | `sessionstore.jsonlz4` |

**Danh sách browsers và profile path:**

| Browser | Loại | Profile Path |
|---------|------|-------------|
| Internet Explorer | IE | `%LOCALAPPDATA%\Microsoft\Windows\INetCache\` + `INetCookies\` |
| Mozilla Firefox | Firefox | `%APPDATA%\Mozilla\Firefox\Profiles\` |
| Google Chrome | Chromium | `%LOCALAPPDATA%\Google\Chrome\User Data\Default\` |
| Google Chrome Dev | Chromium | `%LOCALAPPDATA%\Google\Chrome Dev\User Data\Default\` |
| Opera | Chromium | `%APPDATA%\Opera Software\Opera Stable\` |
| Opera developer | Chromium | `%APPDATA%\Opera Software\Opera Developer\` |
| Yandex Browser | Chromium | `%LOCALAPPDATA%\Yandex\YandexBrowser\User Data\Default\` |
| Microsoft Edge | Chromium | `%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\` |
| Microsoft Edge Dev | Chromium | `%LOCALAPPDATA%\Microsoft\Edge Dev\User Data\Default\` |
| Vivaldi | Chromium | `%LOCALAPPDATA%\Vivaldi\User Data\Default\` |
| Brave | Chromium | `%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\Default\` |
| Salamweb | Chromium | `%LOCALAPPDATA%\Salamweb\User Data\Default\` |
| Chromium | Chromium | `%LOCALAPPDATA%\Chromium\User Data\Default\` |
| Maxthon Nitro | Chromium | `%APPDATA%\Maxthon5\` |
| Coc Coc ★ | Chromium | `%LOCALAPPDATA%\CocCoc\Browser\User Data\Default\` |
| Waterfox | Firefox | `%APPDATA%\Waterfox\Profiles\` |
| Comodo Dragon | Chromium | `%LOCALAPPDATA%\Comodo\Dragon\User Data\Default\` |
| Dissenter | Chromium | `%LOCALAPPDATA%\Dissenter\User Data\Default\` |
| Avast Secure Browser | Chromium | `%LOCALAPPDATA%\AVAST Software\Browser\User Data\Default\` |
| Mypal | Firefox | `%APPDATA%\Mypal\Profiles\` |
| AOL Shield Pro | Chromium | `%LOCALAPPDATA%\AOL Shield Pro\User Data\Default\` |
| Cent Browser | Chromium | `%LOCALAPPDATA%\CentBrowser\User Data\Default\` |
| Epic Privacy Browser | Chromium | `%LOCALAPPDATA%\Epic Privacy Browser\User Data\Default\` |
| Slimjet | Chromium | `%LOCALAPPDATA%\Slimjet\User Data\Default\` |
| Iridium | Chromium | `%LOCALAPPDATA%\Iridium\User Data\Default\` |
| Comodo IceDragon | Firefox | `%APPDATA%\Comodo\IceDragon\Profiles\` |
| UR Browser | Chromium | `%LOCALAPPDATA%\UR\User Data\Default\` |
| BlackHawk Web Browser | Chromium | `%LOCALAPPDATA%\BlackHawk\User Data\Default\` |
| Floorp Browser | Firefox | `%APPDATA%\Floorp\Profiles\` |

> ★ Coc Coc quan trọng với người dùng Việt Nam

**SQLite library:** `System.Data.SQLite` hoặc `Microsoft.Data.Sqlite`
**Backup trước khi xóa:** copy `.sqlite` → `.sqlite.bak` (hỗ trợ Undo)

---

### Plug-ins (MRU của từng ứng dụng)

Xóa danh sách file gần đây (Most Recently Used) qua Registry hoặc config file.

| App | Registry / File Path |
|-----|---------------------|
| MS Management Console | `HKCU\SOFTWARE\Microsoft\MMC\Recent File List` |
| Remote Desktop | `HKCU\SOFTWARE\Microsoft\Terminal Server Client\Default` |
| WinRAR | `HKCU\SOFTWARE\WinRAR\ArcHistory` |
| 7-Zip | `HKCU\SOFTWARE\7-Zip\FM` |
| RegEdit | `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Applets\Regedit` |
| Paint.NET | `HKCU\SOFTWARE\dotPDN LLC\Paint.NET\Recent File List` |
| TeamViewer | `HKCU\SOFTWARE\TeamViewer\MRU` |
| Steam | `HKCU\SOFTWARE\Valve\Steam` (recent_games) |
| VLC Media Player | `%APPDATA%\vlc\vlc-qt-interface.ini` → `[RecentsMRL]` |
| Format Factory | `%APPDATA%\FreeTime\FormatFactory\history.xml` |
| ABBYY FineReader | `HKCU\SOFTWARE\ABBYY\FineReader\...\RecentFiles` |
| Foxit Phantom PDF | `HKCU\SOFTWARE\Foxit Software\Foxit PhantomPDF\...\MRUFileList` |
| Internet Download Manager | `HKCU\SOFTWARE\DownloadManager\MRU` |
| PowerISO | `HKCU\SOFTWARE\PowerISO\Recent File List` |
| McAfee AntiVirus | `HKCU\SOFTWARE\McAfee\...\Quarantine` |
| Office 2016 | `HKCU\SOFTWARE\Microsoft\Office\16.0\Common\OpenFind\...` |
| qBittorrent | `%APPDATA%\qBittorrent\qBittorrent.ini` → recent torrents |
| SumatraPDF | `%APPDATA%\SumatraPDF\SumatraPDF.dat` → `recentlyOpenedFiles` |

---

## MODULE 3: Temporary Files Cleaner (Dọn file rác)

> **BleachBit không có cấu trúc rõ ràng theo nhóm Windows / Browsers / Applications như này.**
> Đây là điểm mạnh thứ hai của frm_cleanup.

### UI
TreeView + checkbox (giống Tracks Eraser).
Detect app cài đặt: check path tồn tại trước khi show node.

---

### Windows (15 mục)

| Mục | Path |
|-----|------|
| System temporary | `%WINDIR%\Temp\` |
| User temporary | `%TEMP%`, `%TMP%` |
| Thumbnail Cache | `%LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache_*.db` |
| Memory Dump Files | `%WINDIR%\Minidump\`, `%WINDIR%\memory.dmp` |
| Error Report Files | `%LOCALAPPDATA%\Microsoft\Windows\WER\` + `%ALLUSERSPROFILE%\Microsoft\Windows\WER\` |
| System Log Files | `%WINDIR%\Logs\` |
| Remote Desktop Cache | `%LOCALAPPDATA%\Microsoft\Terminal Server Client\Cache\` |
| Recycle Bin | Shell API: `SHEmptyRecycleBin` |
| Startmenu Invalid Shortcuts | `%APPDATA%\Microsoft\Windows\Start Menu\` — scan shortcut trỏ file không tồn tại |
| Desktop Invalid Shortcuts | `%USERPROFILE%\Desktop\` — shortcut .lnk trỏ file không tồn tại |
| IIS Log Files | `%SYSTEMDRIVE%\inetpub\logs\LogFiles\` |
| Old Prefetch Data | `%WINDIR%\Prefetch\` |
| Font Cache | `%WINDIR%\ServiceProfiles\LocalService\AppData\Local\FontCache\` + `FNTCACHE.DAT` |
| Downloaded Programs | `%WINDIR%\Downloaded Program Files\` |
| Windows Updates | `%WINDIR%\SoftwareDistribution\Download\` |
| Windows Installer temporary | `%WINDIR%\Installer\$PatchCache$\` |

---

### Browsers (Cache only)

| Browser | Cache Path |
|---------|-----------|
| Internet Explorer | `%LOCALAPPDATA%\Microsoft\Windows\INetCache\` |
| Microsoft Edge Cache | `%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\Cache\` |
| Thunderbird Cache | `%APPDATA%\Thunderbird\Profiles\*.default\cache2\` |
| Brave Cache | `%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\Default\Cache\` |
| Chromium Cache | `%LOCALAPPDATA%\Chromium\User Data\Default\Cache\` |
| Google Chrome Cache | `%LOCALAPPDATA%\Google\Chrome\User Data\Default\Cache\` |

*(Các browser khác: Firefox, Edge Dev, Opera, Yandex, Vivaldi, Coc Coc... tương tự — cùng pattern `\Cache\`)*

---

### Applications (Cache / Temp của từng app)

| App | Path |
|-----|------|
| Google Earth Cache | `%LOCALAPPDATA%\Google\GoogleEarth\Cache\` |
| ACDSee Cache | `%APPDATA%\ACD Systems\ACDSee\...\Cache\` |
| SumatraPDF | `%APPDATA%\SumatraPDF\` (temp files) |
| qBittorrent | `%LOCALAPPDATA%\qBittorrent\` (temp download data) |
| MS OneDrive | `%LOCALAPPDATA%\Microsoft\OneDrive\logs\` + `\setup\logs\` |
| ABBYY FineReader | `%LOCALAPPDATA%\ABBYY\FineReader\...\Cache\` |
| Remote Desktop | `%LOCALAPPDATA%\Microsoft\Terminal Server Client\Cache\` |
| Format Factory | `%APPDATA%\FreeTime\FormatFactory\Temp\` |
| TeamViewer | `%APPDATA%\TeamViewer\Temp\` + `%LOCALAPPDATA%\TeamViewer\Temp\` |
| VLC Media Player | `%APPDATA%\vlc\` (temp + art cache) |
| Internet Download Manager | `%APPDATA%\IDMan\` (temp files) |
| Windows Media Player | `%LOCALAPPDATA%\Microsoft\Media Player\` |
| Steam | `%LOCALAPPDATA%\Steam\htmlcache\` + `%TEMP%\*.tmp` (Steam installer temps) |

---

### Lưu ý implementation
- **Không xóa file đang bị lock** — dùng `FileStream` try/catch hoặc check `File.Exists` + handle IOException
- **Recycle Bin**: dùng `SHEmptyRecycleBin` với flag `SHERB_NOCONFIRMATION`
- **Windows Update cache**: chỉ xóa khi Windows Update service đang stop, hoặc báo user restart
- **Prefetch**: chỉ xóa file `.pf` cũ (> 30 ngày) để tránh làm chậm boot lần đầu
- **Invalid Shortcuts**: resolve `.lnk` target bằng `Shell32.ShellLinkObject`, xóa nếu target không tồn tại

---

## MODULE 4: Settings (Cài đặt chương trình)

### Ignore List (Danh sách bỏ qua)

> Glary có Ignore List nhưng **không có Export/Import** — frm_cleanup sẽ có.
> Danh sách của Glary rất dài vì tự thêm false positive sau mỗi lần scan.

**Cấu trúc:**
- Settings → Ignore List → Registry Cleaner (tab riêng cho mỗi module)
- Lưu tại: `%APPDATA%\frm_cleanup\ignore_registry.json`
- Mỗi entry: `{ "key": "HKCU\\Software\\...", "addedDate": "2026-12-02", "reason": "user" }`

**UI:**
- CheckedListBox hoặc DataGridView hiển thị danh sách
- Nút [Add manually] — user tự gõ registry path
- Nút [Delete] — xóa entry khỏi ignore list
- Nút **[Export]** → lưu ra file `.json` (Glary thiếu cái này!)
- Nút **[Import]** → load từ file `.json`

**Built-in whitelist (hardcode, không hiển thị, không xóa được):**
```
HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\
HKLM\SYSTEM\CurrentControlSet\Control\
HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run  (các entry hợp lệ)
HKEY_CLASSES_ROOT\.eml, .gitattributes, .gitignore  (Glary hay false positive)
HKEY_CLASSES_ROOT\Applications\OpenWith.exe
HKEY_CLASSES_ROOT\Applications\taskmgr.exe
HKLM\Software\Classes\Applications\OpenWith.exe
HKLM\Software\Classes\Applications\taskmgr.exe
```

**Workflow "Add to Ignore" từ scan results:**
Khi scan xong → user right-click entry → [Add to Ignore List] → entry biến mất khỏi kết quả, được lưu vào ignore list JSON.

---

### Logs

- Format file: `frm_cleanup_Log_YYYY-MM-DD_(HH_mm_ss).log`
- Lưu tại: `%APPDATA%\frm_cleanup\Logs\`
- **Max files**: spinner (default: 5) — tự xóa log cũ nhất khi vượt giới hạn
- Checkbox: **Create logs when there is any change to the computer**
- Nút: [Open Log Folder] | [View Log] | [Delete] | [Clear All]
- Nội dung log: timestamp + module + action + registry path / file path

---

### Users

- Radio: **Current user only** / **All users** / **Selected users**
- Khi "All users" hoặc "Selected users": enumerate local accounts bằng `System.DirectoryServices.AccountManagement`
- Scan sẽ chạy trên profile của từng user được chọn (cần quyền Admin)
- Default: **Current user only** (an toàn, không cần elevation)

---

### Context Menu (tùy chọn — scope nhỏ)

> Glary tích hợp vào Explorer context menu (Shred, Encrypt, Decrypt, Split...).
> frm_cleanup **không làm Shred/Encrypt/Split** (ngoài phạm vi).
> Chỉ làm 1 mục có thể hữu ích:
- [ ] "Scan with frm_cleanup" → right-click file/folder → scan temp/junk trong folder đó

---


> BleachBit không có các tính năng này theo cách có cấu trúc rõ ràng.

### Privacy Tracks
- [ ] Checkbox: **Erase privacy tracks on Windows logoff/shutdown**
  - Khi tick → đăng ký sự kiện `SystemEvents.SessionEnding` hoặc tạo Task Scheduler task chạy khi logoff
  - User chọn tracks nào muốn xóa (mở dialog chọn từ danh sách Tracks Eraser)

### Automatic 1-Click Maintenance
- [ ] Checkbox: **Execute 1-Click Maintenance at a scheduled time**
- [ ] Schedule picker (ngày/giờ hoặc hàng ngày/tuần)
- [ ] **[Options]** — chọn module nào chạy trong 1-Click
- [ ] **[Change Schedule]** — mở Windows Task Scheduler hoặc tự quản lý schedule

### Automatic Update
- Radio buttons:
  - Disable Automatic Updates
  - Check for updates when program starts *(default)*
  - Execute Web Update at a scheduled time
- Schedule picker nếu chọn option 3

---

## MODULE 5: Restore Center (Trung tâm khôi phục)

> **BleachBit không có Restore Center.**
> Đây là tính năng quan trọng nhất phân biệt frm_cleanup với BleachBit — user an tâm vì có thể Undo.

### Restore Center Protection
Chọn module nào được bảo vệ (tự động tạo backup trước khi clean):
- [x] Registry Cleaner
- [x] Tracks Eraser
- [x] Temporary Files Cleaner
- [ ] (mở rộng sau: Shortcuts Fixer, Startup Manager...)

### Backup Options
- **Delete backups automatically**: dropdown — Never / After one day / After one week / After one month
- **Limit the number of backups**: spinner (default: 5)

### Implementation
- Backup folder: `%APPDATA%\frm_cleanup\Backups\`
- Mỗi backup: subfolder theo timestamp `2026-12-02_153000\`
  - Registry backup → `registry_backup.reg`
  - File backup → copy file gốc vào subfolder
- Backup list hiển thị trong tab Restore Center: Date | Module | Size | [Restore] [Delete]
- **[Restore]**: import .reg + copy file trở lại vị trí cũ
- Tự xóa backup cũ theo policy (after one week / limit count)

---

## MODULE 6: Optimizer
*(Chưa triển khai — bổ sung sau)*

Dự kiến:
- Startup Manager (registry + Task Scheduler)
- Memory Optimizer (EmptyWorkingSet API)
- Invalid Shortcuts trên Desktop

---

*Cập nhật: 2026-12-02*
