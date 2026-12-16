using frm_cleanup.Core;
using frm_cleanup.Tabs;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace frm_cleanup;

public partial class MainForm : Form
{
    private readonly record struct TabMeta(string Icon, string Title, string Desc);

    private Dictionary<string, TabMeta> BuildTabMeta() => new()
    {
        ["oneclick"] = new("⚡", Strings.T("Bảo trì 1-Click", "1-Click Maintenance"), Strings.T("Quét và sửa chữa hệ thống chỉ với một lần bấm", "Scan and repair your system in one click")),
        ["registry"] = new("🗂️", Strings.T("Dọn dẹp Registry", "Registry Cleaner"), Strings.T("Quét và sửa các khóa registry lỗi", "Scan and fix invalid registry entries")),
        ["regfinder"] = new("🔎", Strings.T("Tìm Registry", "Registry Finder"), Strings.T("Tìm kiếm, mở trong RegEdit và xóa khóa/giá trị Registry theo từ khóa", "Search, open in RegEdit, and delete Registry keys/values by keyword")),
        ["tracks"] = new("👁️", Strings.T("Xóa dấu vết", "Tracks Eraser"), Strings.T("Xóa lịch sử trình duyệt, Windows và ứng dụng", "Erase Windows, browser, and app activity tracks")),
        ["temp"] = new("🗑️", Strings.T("Dọn file tạm", "Temporary Files Cleaner"), Strings.T("Dọn file tạm, cache trình duyệt và ứng dụng", "Clean temporary files and caches")),
        ["duplicates"] = new("🧩", Strings.T("Tìm file trùng lặp", "Duplicate File Finder"), Strings.T("Tìm và xóa các file trùng lặp để giải phóng dung lượng", "Find and remove duplicate files to free up disk space")),
        ["largefiles"] = new("🪨", Strings.T("Tìm file dung lượng lớn", "Large File Finder"), Strings.T("Tìm các file nặng chiếm nhiều dung lượng ổ cứng", "Find large files taking up disk space")),
        ["browsercleaner"] = new("🧽", Strings.T("Dọn trình duyệt nâng cao", "Advanced Browser Cleanup"), Strings.T("Dọn Cache, Cookie, Lịch sử, Tự động điền trên mọi profile trình duyệt", "Clean Cache, Cookies, History, and Autofill across all browser profiles")),
        ["diskanalyzer"] = new("🧩", Strings.T("Phân tích dung lượng ổ đĩa", "Disk Space Analyzer"), Strings.T("Quét ổ đĩa, vẽ treemap theo dung lượng kiểu TreeSize để tìm chỗ chiếm đĩa", "Scan a drive and draw a TreeSize-style treemap to find what's taking up space")),
        ["optimizer"] = new("🧰", Strings.T("Tổng quan Tối ưu", "Optimizer Overview"), Strings.T("Danh sách các công cụ tối ưu hóa hệ thống", "A grid of all system optimization tools")),
        ["startup"] = new("🚀", Strings.T("Khởi động cùng Win", "Startup Manager"), Strings.T("Quản lý ứng dụng tự chạy khi mở Windows, kèm mức ảnh hưởng", "Manage apps that run on Windows startup, with impact rating")),
        ["contextmenu"] = new("🖱️", Strings.T("Dọn Menu chuột phải", "Context Menu Cleaner"), Strings.T("Dọn các mục rác trong menu chuột phải do phần mềm cũ để lại", "Clean up leftover right-click context menu entries from old software")),
        ["autoruns"] = new("🧬", Strings.T("Autoruns nâng cao", "Advanced Autoruns"), Strings.T("Gộp Run key, Dịch vụ, Lịch tác vụ, Menu chuột phải vào 1 bảng kèm trạng thái chữ ký số", "Combines Run keys, Services, Scheduled Tasks, and Shell Extensions into one table with signature status")),
        ["gamemode"] = new("🎮", Strings.T("Chế độ Game/Hiệu năng", "Game/Performance Mode"), Strings.T("Chuyển nhanh giữa Power Plan Hiệu năng cao và Cân bằng", "Quickly switch between High Performance and Balanced power plans")),
        ["memory"] = new("🧠", Strings.T("Tối ưu RAM", "Memory Optimizer"), Strings.T("Giải phóng bộ nhớ đệm RAM đang dư thừa", "Optimize and free unused RAM working sets")),
        ["tools"] = new("🔗", Strings.T("Sửa Shortcut lỗi", "Shortcut Fixer"), Strings.T("Quét và xóa các shortcut bị hỏng trên Desktop / Start Menu", "Scan and remove broken shortcuts on Desktop / Start Menu")),
        ["network"] = new("🌐", Strings.T("Tối ưu Mạng", "Network Optimizer"), Strings.T("Làm mới DNS, reset Winsock/TCP-IP, đổi DNS nhanh", "Flush DNS, reset Winsock/TCP-IP, quickly switch DNS")),
        ["services"] = new("🛠️", Strings.T("Tối ưu Dịch vụ", "Service Optimizer"), Strings.T("Quản lý và tắt các Windows Service không cần thiết", "Manage and disable unnecessary Windows Services")),
        ["boottime"] = new("⏱️", Strings.T("Phân tích khởi động", "Boot Time Analyzer"), Strings.T("Phân tích xu hướng thời gian khởi động Windows", "Analyze Windows boot time trends")),
        ["scheduledtasks"] = new("📅", Strings.T("Lịch tác vụ", "Task Scheduler"), Strings.T("Quản lý và tắt các tác vụ lên lịch không cần thiết", "Manage and disable unnecessary scheduled tasks")),
        ["uninstaller"] = new("💣", Strings.T("Gỡ cài đặt nâng cao", "Advanced Uninstaller"), Strings.T("Gỡ ứng dụng, cưỡng chế xóa và quét phần sót lại", "Uninstall apps, force remove, and scan for leftovers")),
        ["fontmanager"] = new("🔤", Strings.T("Quản lý Font", "Font Manager"), Strings.T("Liệt kê font đã cài và gỡ font trùng lặp", "List installed fonts and remove duplicates")),
        ["filelockfinder"] = new("🔓", Strings.T("Tìm file bị khóa", "File Lock Finder"), Strings.T("Tìm tiến trình đang giữ 1 file/thư mục không xóa/mở được, đóng nó để giải phóng", "Find which process is holding a file/folder you can't delete or open, and close it")),
        ["benchmark"] = new("⚡", Strings.T("Benchmark RAM/Ổ đĩa", "RAM/Disk Benchmark"), Strings.T("Xem RAM đang dùng, tiến trình ngốn RAM nhất và đo nhanh tốc độ đọc/ghi ổ đĩa", "View RAM usage, top RAM-hungry processes, and a quick disk read/write speed test")),
        ["windowsupdate"] = new("🪟", Strings.T("Windows Update", "Windows Update"), Strings.T("Tạm dừng cập nhật, kiểm tra ngay và xem lịch sử các bản cập nhật đã cài", "Pause updates, check for updates now, and view installed update history")),
        ["driverbackup"] = new("💽", Strings.T("Sao lưu Driver", "Driver Backup"), Strings.T("Quét, phân loại và sao lưu driver theo nhóm Hãng máy/Mainboard, Chipset, Khác", "Scan, classify, and back up drivers by OEM/Mainboard, Chipset, and Other groups")),
        ["sysinfo"] = new("🖥️", Strings.T("Thông tin hệ thống", "System Information"), Strings.T("Xem CPU, RAM, Mainboard, Ổ đĩa, Màn hình, Mạng và các thiết bị khác", "View CPU, RAM, Mainboard, Drives, Display, Network, and other devices")),
        ["checkdisk"] = new("💿", Strings.T("Kiểm tra ổ đĩa", "Check Disk"), Strings.T("Quét lỗi hệ thống file và bad sector của ổ đĩa, giống chkdsk", "Scan drives for file system errors and bad sectors, like chkdsk")),
        ["diskhealth"] = new("❤️‍🩹", Strings.T("Sức khỏe ổ đĩa", "Disk Health"), Strings.T("Xem nhiệt độ, độ hao mòn SSD, giờ hoạt động và lỗi đọc/ghi qua SMART", "View temperature, SSD wear, power-on hours, and read/write errors via SMART")),
        ["netmonitor"] = new("📶", Strings.T("Theo dõi băng thông", "Bandwidth Monitor"), Strings.T("Xem tốc độ mạng theo thời gian thực cho từng adapter", "View real-time network speed per adapter")),
        ["softwarehealth"] = new("🩺", Strings.T("Kiểm tra sức khỏe phần mềm", "Software Health Check"), Strings.T("Điểm số tổng quan Windows Update, tự khởi động và chờ khởi động lại", "Overview score for Windows Update, autostart entries, and pending restart")),
        ["powerplan"] = new("⚡", Strings.T("Quản lý Power Plan", "Power Plan Manager"), Strings.T("So sánh và chuyển nhanh giữa Tiết kiệm pin / Cân bằng / Hiệu năng cao", "Compare and switch between Power Saver / Balanced / High Performance")),
        ["clipboardhistory"] = new("📋", Strings.T("Lịch sử Clipboard", "Clipboard History"), Strings.T("Xem lại và dán lại văn bản đã copy gần đây, có thể ghim mục hay dùng (phím tắt Ctrl+Alt+H)", "Review and re-paste recently copied text, pin frequently used items (shortcut Ctrl+Alt+H)")),
        ["hotkeymanager"] = new("⌨️", Strings.T("Quản lý Hotkey", "Hotkey Manager"), Strings.T("Liệt kê hotkey trên shortcut và các module PowerToys trên máy (best-effort)", "Lists hotkeys from shortcuts and PowerToys modules on this PC (best-effort)")),
        ["batteryhealth"] = new("🔋", Strings.T("Độ bền pin", "Battery Health"), Strings.T("Xem mức hao mòn pin, số chu kỳ sạc và dung lượng sạc đầy", "View battery wear, charge cycle count, and full-charge capacity")),
        ["wifipasswords"] = new("📶", Strings.T("Mật khẩu Wi-Fi", "Wi-Fi Passwords"), Strings.T("Xem lại mật khẩu các mạng Wi-Fi đã lưu trên máy", "View passwords of Wi-Fi networks saved on this PC")),
        ["processmanager"] = new("⚙️", Strings.T("Quản lý tiến trình", "Process Manager"), Strings.T("Xem và kết thúc tiến trình đang chạy, theo dõi CPU/RAM", "View and end running processes, monitor CPU/RAM usage")),
        ["emptyfolders"] = new("📂", Strings.T("Thư mục rỗng", "Empty Folders"), Strings.T("Quét và xóa các thư mục rỗng không chứa file nào", "Scan and delete empty folders containing no files")),
        ["fileshredder"] = new("🔥", Strings.T("Xóa file vĩnh viễn", "File Shredder"), Strings.T("Ghi đè và xóa file/thư mục không thể khôi phục, giống File Shredder", "Overwrite and delete files/folders irrecoverably, like a file shredder")),
        ["quicksearch"] = new("🔎", Strings.T("Tìm nhanh", "Quick Search"), Strings.T("Tìm file/thư mục theo tên trên toàn bộ ổ đĩa", "Find files/folders by name across all drives")),
        ["fileencrypter"] = new("🔒", Strings.T("Mã hoá file", "File Encrypter"), Strings.T("Mã hoá/giải mã file bằng mật khẩu (AES-256), lưu đuôi riêng của WinClean", "Encrypt/decrypt files with a password (AES-256), saved with WinClean's own extension")),
        ["filesplitter"] = new("✂️", Strings.T("Chia/ghép file", "File Splitter"), Strings.T("Chia file lớn thành nhiều phần nhỏ, ghép lại bằng manifest riêng của WinClean", "Split a large file into smaller parts, merge back using WinClean's own manifest")),
        ["archive"] = new("🗜️", Strings.T("Nén & Giải nén (7-Zip)", "Compress & Extract (7-Zip)"), Strings.T("Nén và giải nén file/thư mục bằng nhân 7-Zip (7z, zip, tar)", "Compress and extract files/folders using 7-Zip engine (7z, zip, tar)")),
        ["fileundelete"] = new("🧲", Strings.T("Khôi phục file đã xóa", "File Undelete"), Strings.T("Khôi phục file đã xóa qua Recycle Bin, Previous Versions (VSS), hoặc dò sâu theo sector trên HDD", "Recover deleted files via Recycle Bin, Previous Versions (VSS), or deep sector scan on HDDs")),
        ["defrag"] = new("🧹", Strings.T("Chống phân mảnh", "Defrag"), Strings.T("Chống phân mảnh ổ đĩa (Optimize-Volume) và nén registry an toàn (lên lịch áp dụng lúc khởi động)", "Disk defrag (Optimize-Volume) and safe registry compaction (scheduled at next boot)")),
        ["systemrestore"] = new("↩️", Strings.T("Điểm khôi phục", "System Restore"), Strings.T("Tạo điểm khôi phục hệ thống, xem danh sách, mở trình khôi phục gốc của Windows", "Create a system restore point, view the list, open Windows' own restore wizard")),
        ["softwareupdate"] = new("🔄", Strings.T("Cập nhật phần mềm", "Software Update"), Strings.T("Quét và cập nhật phần mềm đã cài qua winget", "Scan and update installed apps via winget")),
        ["privacymanager"] = new("🛡️", Strings.T("Quản lý quyền riêng tư", "Privacy Manager"), Strings.T("Xem và tắt nhanh quyền Camera, Micro, Vị trí, Thông báo của từng ứng dụng", "View and quickly revoke Camera, Microphone, Location, and Notification access per app")),
        ["browserextensions"] = new("🧩", Strings.T("Extension trình duyệt", "Browser Extensions"), Strings.T("Liệt kê extension Chrome/Edge/Brave kèm dung lượng để tìm và gỡ extension nặng", "List Chrome/Edge/Brave extensions with size to find and remove heavy ones")),
        ["hostsmanager"] = new("🌍", Strings.T("Hosts File && Firewall", "Hosts File && Firewall"), Strings.T("Quản lý file hosts (sao lưu/khôi phục an toàn) và Windows Firewall (rule, chặn/cho phép chương trình)", "Manage the hosts file (safe backup/restore) and Windows Firewall (rules, block/allow programs)")),
        ["restore"] = new("🔄", Strings.T("Trung tâm khôi phục", "Restore Center"), Strings.T("Quản lý bản sao lưu và khôi phục Registry", "Manage backups and restore Registry")),
        ["ignore"] = new("🚫", Strings.T("Danh sách bỏ qua", "Ignore List"), Strings.T("Các mục được bỏ qua khi quét", "Items skipped during scans")),
        ["logs"] = new("📋", Strings.T("Nhật ký", "Logs"), Strings.T("Lịch sử hoạt động dọn dẹp", "Cleaning activity history")),
        ["settings"] = new("⚙️", Strings.T("Cài đặt", "Settings"), Strings.T("Tùy chỉnh giao diện, ngôn ngữ, sao lưu và người dùng", "Configure theme, language, backups, and users")),
    };

    private Dictionary<string, TabMeta> _tabMeta = new();
    private readonly Dictionary<string, Panel> _tabPanels = new();
    private readonly List<NavItem> _navItems = new();
    private readonly List<(Panel? Separator, Panel Group, Label? GroupLabel, NavItem[] Items)> _navGroups = new();

    private Panel _contentHost = null!;
    private Label _topIcon = null!;
    private Label _topTitle = null!;
    private Label _topDesc = null!;
    private Label _statusText = null!;
    private Label _statusExtra = null!;
    private Guna2Panel _statusDot = null!;
    private NavItem? _registryNav;
    private NotifyIcon _trayIcon = null!;
    private bool _forceExit;
    private bool _diskScanInProgress;
    private string _currentTab = "oneclick";
    private System.Windows.Forms.Timer _healthAlertTimer = null!;
    private readonly Dictionary<string, DateTime> _lastHealthAlertAt = new();
    private CancellationTokenSource? _pipeCts;
    private static void OpenExternalUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch { }
    }

    private bool _checkingForUpdate;

    private static void EnsureWizTreeBackground()
    {
        try
        {
            using var stream = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("wiztree_portable.zip");
            if (stream == null) return;

            string baseDir = AppContext.BaseDirectory;
            string toolsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinClean",
                "Tools");
            if (File.Exists(Path.Combine(baseDir, "wiztree64.exe")) ||
                File.Exists(Path.Combine(baseDir, "wiztree.exe")) ||
                File.Exists(Path.Combine(toolsDir, "wiztree64.exe")) ||
                File.Exists(Path.Combine(toolsDir, "wiztree.exe")))
                return;

            Directory.CreateDirectory(toolsDir);

            using var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (entry.Name.Equals("wiztree64.exe", StringComparison.OrdinalIgnoreCase) ||
                    entry.Name.Equals("wiztree.exe", StringComparison.OrdinalIgnoreCase))
                {
                    string dest = Path.Combine(toolsDir, entry.Name);
                    using var src = entry.Open();
                    using var dst = File.Create(dest);
                    src.CopyTo(dst);
                }
            }
        }
        catch { }
    }

    public MainForm()
    {
        Theme.ApplyTheme(AppDataService.LoadSettings().IsDarkMode);
        BackupLocationService.EnsureCreated();
        Task.Run(QuickSearchService.StartBackgroundInit); // chạy hẳn ngầm, không chờ gì lúc load form
        Task.Run(EnsureWizTreeBackground);
        _tabMeta = BuildTabMeta();

        Text = $"WinClean v{Core.UpdateService.CurrentVersion}";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Shield;
        Font = Theme.FontBase;
        ClientSize = new Size(1000, 640);
        MinimumSize = new Size(1040, 650);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.MainBg;

        InitTrayIcon();
        Shown += async (_, _) => await CheckForUpdatesSilentAsync();
        RebuildLayout();

        TabRegistry.IssueCountChanged += OnRegistryIssueCountChanged;
        TabSettings.SettingsApplied += OnSettingsApplied;
        TabDiskAnalyzer.ScanningChanged += OnDiskScanningChanged;
        FormClosing += OnMainFormClosing;
        HandleCreated += (_, _) => RegisterClipboardHotkey();
        FormClosed += (_, _) =>
        {
            TabRegistry.IssueCountChanged -= OnRegistryIssueCountChanged;
            TabSettings.SettingsApplied -= OnSettingsApplied;
            TabDiskAnalyzer.ScanningChanged -= OnDiskScanningChanged;
            UnregisterHotKey(Handle, HotkeyId);
            _healthAlertTimer.Stop();
            _healthAlertTimer.Dispose();
            _pipeCts?.Cancel();
            _pipeCts?.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        };

        StartHealthAlertTimer();
        StartSingleInstancePipeListener();

        if (!string.IsNullOrWhiteSpace(Program.PendingAction) && !string.IsNullOrWhiteSpace(Program.PendingTarget))
        {
            HandleContextMenuAction(Program.PendingAction, Program.PendingTarget);
        }
        else
        {
            SwitchTab("oneclick");
        }

        if (Program.StartMinimized)
        {
            WindowState = FormWindowState.Minimized;
            ShowInTaskbar = false;
            Shown += (_, _) => Hide();
            BootTimeToast.ShowIfStartup();
        }
    }

    private void InitTrayIcon()
    {
        var trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add(Strings.OpenApp, null, (_, _) => RestoreFromTray());
        trayMenu.Items.Add(Strings.QuickOneClick, null, (_, _) => { RestoreFromTray(); SwitchTab("oneclick"); });

        var quickOpenMenu = new ToolStripMenuItem(Strings.T("Mở nhanh", "Quick Open"));
        quickOpenMenu.DropDownItems.Add(_tabMeta["softwarehealth"].Icon + " " + _tabMeta["softwarehealth"].Title, null, (_, _) => { RestoreFromTray(); SwitchTab("softwarehealth"); });
        quickOpenMenu.DropDownItems.Add(_tabMeta["powerplan"].Icon + " " + _tabMeta["powerplan"].Title, null, (_, _) => { RestoreFromTray(); SwitchTab("powerplan"); });
        quickOpenMenu.DropDownItems.Add(_tabMeta["memory"].Icon + " " + _tabMeta["memory"].Title, null, (_, _) => { RestoreFromTray(); SwitchTab("memory"); });
        quickOpenMenu.DropDownItems.Add(_tabMeta["clipboardhistory"].Icon + " " + _tabMeta["clipboardhistory"].Title, null, (_, _) => { RestoreFromTray(); SwitchTab("clipboardhistory"); });
        quickOpenMenu.DropDownItems.Add(_tabMeta["quicksearch"].Icon + " " + _tabMeta["quicksearch"].Title, null, (_, _) => { RestoreFromTray(); SwitchTab("quicksearch"); });
        trayMenu.Items.Add(quickOpenMenu);

        trayMenu.Items.Add(Strings.T("🔄 Kiểm tra cập nhật", "🔄 Check for Updates"), null, async (_, _) =>
        {
            RestoreFromTray();
            await CheckForUpdatesInteractiveAsync();
        });

        trayMenu.Items.Add(new ToolStripSeparator());

        trayMenu.Items.Add(Strings.T("🧠 Giải phóng RAM ngay", "🧠 Optimize RAM Now"), null, async (_, _) =>
        {
            var (freedMb, trimmed) = await Core.MemoryOptimizerService.OptimizeAsync();
            Core.AppDataService.WriteLog("Memory", "OptimizeFromTray", $"Freed {freedMb} MB across {trimmed} processes");
            _trayIcon.ShowBalloonTip(3000, "WinClean",
                Strings.T($"Đã giải phóng ~{freedMb} MB RAM (tối ưu {trimmed} tiến trình).", $"Freed ~{freedMb} MB RAM (trimmed {trimmed} processes)."),
                ToolTipIcon.Info);
        });

        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add(Strings.ExitApp, null, (_, _) => { _forceExit = true; Close(); });

        _trayIcon = new NotifyIcon
        {
            Text = $"WinClean v{Core.UpdateService.CurrentVersion}",
            Icon = Icon ?? SystemIcons.Shield,
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
    }

    private void StartSingleInstancePipeListener()
    {
        _pipeCts = new CancellationTokenSource();
        var token = _pipeCts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(
                        Program.SingleInstancePipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new System.IO.StreamReader(server, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 1024, leaveOpen: true);
                    var buf = new char[4096];
                    int totalRead = 0;
                    while (totalRead < buf.Length)
                    {
                        int n = await reader.ReadAsync(buf.AsMemory(totalRead, buf.Length - totalRead), token);
                        if (n == 0) break;
                        totalRead += n;
                    }
                    string msg = new string(buf, 0, totalRead);
                    if (IsDisposed || token.IsCancellationRequested) break;
                    if (!IsHandleCreated) continue;

                    try
                    {
                        BeginInvoke(() =>
                        {
                            if (IsDisposed) return;
                            RestoreFromTray();
                            if (msg.StartsWith("ACTION:", StringComparison.Ordinal))
                            {
                                var payload = msg[7..];
                                int sep = payload.IndexOf('|');
                                if (sep > 0)
                                {
                                    HandleContextMenuAction(payload[..sep], payload[(sep + 1)..]);
                                }
                            }
                        });
                    }
                    catch (ObjectDisposedException) { break; }
                    catch (InvalidOperationException) { }
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch
                {
                    if (token.IsCancellationRequested) break;
                    try { await Task.Delay(200, token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    catch (ObjectDisposedException) { break; }
                }
            }
        }, token);
    }

    private void HandleContextMenuAction(string action, string target)
    {
        switch (action.ToLowerInvariant())
        {
            case "--scan-folder":
                SwitchTab("duplicates");
                if (System.IO.Directory.Exists(target))
                    Tabs.TabDuplicateFiles.RequestScan?.Invoke(target);
                break;
            case "--analyze-folder":
                SwitchTab("diskanalyzer");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabDiskAnalyzer.RequestScan?.Invoke(target);
                break;
            case "--empty-folders":
                SwitchTab("emptyfolders");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabEmptyFolderFinder.RequestScan?.Invoke(target);
                break;
            case "--large-files":
                SwitchTab("largefiles");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabLargeFiles.RequestScan?.Invoke(target);
                break;
            case "--shred-file":
                SwitchTab("fileshredder");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabFileShredder.RequestAddTarget?.Invoke(target);
                break;
            case "--encrypt-file":
                SwitchTab("fileencrypter");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabFileEncrypter.RequestAddTarget?.Invoke(target);
                break;
            case "--unlock-file":
                SwitchTab("filelockfinder");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabFileLockFinder.RequestCheckTarget?.Invoke(target);
                break;
            case "--split-file":
                SwitchTab("filesplitter");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabFileSplitter.RequestTarget?.Invoke(target);
                break;
            case "--compress":
                SwitchTab("archive");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabArchive.RequestAction?.Invoke(target, false);
                break;
            case "--extract":
                SwitchTab("archive");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabArchive.RequestAction?.Invoke(target, true);
                break;
            case "--extract-smart":
                SwitchTab("archive");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabArchive.RequestSmartExtract?.Invoke(target);
                break;
            case "--check-disk":
                SwitchTab("checkdisk");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabCheckDisk.RequestSelectDrive?.Invoke(target);
                break;
            case "--defrag-drive":
                SwitchTab("defrag");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabDefrag.RequestSelectDrive?.Invoke(target);
                break;
            case "--undelete-drive":
                SwitchTab("fileundelete");
                if (!string.IsNullOrWhiteSpace(target))
                    Tabs.TabFileUndelete.RequestSelectDrive?.Invoke(target);
                break;
            default:
                SwitchTab("oneclick");
                break;
        }
    }

    private async Task CheckForUpdatesSilentAsync()
    {
        try
        {
            await Task.Delay(5000);
            while (!IsDisposed)
            {
                try
                {
                    var release = await Core.UpdateService.CheckForUpdateAsync();
                    if (release != null && !IsDisposed)
                    {
                        await CheckForUpdatesInteractiveAsync();
                        break;
                    }
                }
                catch { }

                await Task.Delay(TimeSpan.FromMinutes(30));
            }
        }
        catch { }
    }

    private async Task CheckForUpdatesInteractiveAsync()
    {
        if (_checkingForUpdate) return;
        _checkingForUpdate = true;
        try
        {
            ReleaseInfo? release;
            BusyIndicator.Show();
            try { release = await Core.UpdateService.CheckForUpdateAsync(); }
            finally { BusyIndicator.Hide(); }
            if (IsDisposed) return;

            if (release == null)
            {
                MessageBox.Show(
                    Strings.T($"Bạn đang dùng bản mới nhất (v{Core.UpdateService.CurrentVersion}).", $"You are using the latest version (v{Core.UpdateService.CurrentVersion})."),
                    Strings.T("Kiểm tra cập nhật", "Check for Updates"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (!ShowWhatsNewDialog(release)) return;

            string stagedExe;
            BusyIndicator.Show();
            try { stagedExe = await Core.UpdateService.DownloadAndStageUpdateAsync(release); }
            finally { BusyIndicator.Hide(); }
            if (IsDisposed) return;

            Core.UpdateService.ApplyStagedUpdateAndRestart(stagedExe);
            _pipeCts?.Cancel();
            _forceExit = true;
            Close();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                MessageBox.Show(
                    Strings.T($"Không thể kiểm tra/cập nhật: {ex.Message}", $"Could not check/apply update: {ex.Message}"),
                    Strings.T("Kiểm tra cập nhật", "Check for Updates"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _checkingForUpdate = false;
        }
    }

    private bool ShowWhatsNewDialog(Core.ReleaseInfo release)
    {
        using var dlg = new Form
        {
            Text = Strings.T($"Có bản cập nhật mới — {release.TagName}", $"Update Available — {release.TagName}"),
            Size = new Size(600, 460),
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Segoe UI", 9.5f)
        };

        var pnlHeader = new Panel
        {
            Dock = DockStyle.Top,
            Height = 72,
            BackColor = Theme.CardBg,
            Padding = new Padding(16, 12, 16, 10)
        };

        var lblHeader = new Label
        {
            Text = Strings.T(
                $"WinClean {release.TagName} đã sẵn sàng!",
                $"WinClean {release.TagName} is available!"),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            ForeColor = Theme.AccentBlue,
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 26
        };

        string sizeText = release.ZipSizeBytes > 0
            ? $"{release.ZipSizeBytes / (1024.0 * 1024.0):F1} MB"
            : Strings.T("Không rõ", "Unknown");
        string dateText = release.PublishedAt.HasValue
            ? release.PublishedAt.Value.ToString("yyyy-MM-dd HH:mm")
            : "-";
        var lblMeta = new Label
        {
            Text = Strings.T(
                $"Phiên bản: v{Core.UpdateService.CurrentVersion}  →  {release.TagName}   |   Dung lượng: {sizeText}   |   Phát hành: {dateText}   |   SHA-256",
                $"Version: v{Core.UpdateService.CurrentVersion}  →  {release.TagName}   |   Size: {sizeText}   |   Published: {dateText}   |   SHA-256"),
            ForeColor = Color.Silver,
            Font = new Font("Segoe UI", 8.5f),
            AutoSize = false,
            Dock = DockStyle.Fill
        };

        pnlHeader.Controls.Add(lblMeta);
        pnlHeader.Controls.Add(lblHeader);

        var lblSub = new Label
        {
            Text = Strings.T("Có gì mới trong phiên bản này (What's New):", "What's new in this version:"),
            ForeColor = Theme.TitleText,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            AutoSize = false,
            Dock = DockStyle.Top,
            Height = 30,
            Padding = new Padding(16, 10, 16, 0)
        };

        string notes = FormatReleaseNotes(release);

        var txtNotes = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Segoe UI", 9.5f),
            Text = notes,
            Dock = DockStyle.Fill
        };

        var pnlNotes = new Panel { Dock = DockStyle.Fill, Padding = new Padding(16, 6, 16, 10) };
        pnlNotes.Controls.Add(txtNotes);

        var pnlBottom = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 56,
            Padding = new Padding(16, 10, 16, 12)
        };

        var lnkGitHub = new LinkLabel
        {
            Text = Strings.T("Xem trên GitHub", "View on GitHub"),
            AutoSize = true,
            LinkColor = Theme.AccentBlue,
            ActiveLinkColor = Color.White,
            Location = new Point(16, 19),
            Visible = !string.IsNullOrWhiteSpace(release.HtmlUrl)
        };
        lnkGitHub.LinkClicked += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(release.HtmlUrl) { UseShellExecute = true });
            }
            catch { }
        };

        var pnlButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            FlowDirection = FlowDirection.RightToLeft,
            Margin = new Padding(0),
            Padding = new Padding(0)
        };

        var btnLater = UiHelpers.Button(Strings.T("Để sau", "Later"));
        btnLater.DialogResult = DialogResult.Cancel;
        btnLater.Width = 136;
        btnLater.Height = 34;
        btnLater.Margin = new Padding(8, 0, 0, 0);

        var btnUpdate = UiHelpers.Button(Strings.T("Cập nhật ngay", "Update Now"), ButtonKind.Primary);
        btnUpdate.DialogResult = DialogResult.OK;
        btnUpdate.Width = 136;
        btnUpdate.Height = 34;
        btnUpdate.Margin = new Padding(0);

        pnlButtons.Controls.Add(btnLater);
        pnlButtons.Controls.Add(btnUpdate);
        pnlBottom.Controls.Add(lnkGitHub);
        pnlBottom.Controls.Add(pnlButtons);

        dlg.Controls.Add(pnlNotes);
        dlg.Controls.Add(lblSub);
        dlg.Controls.Add(pnlHeader);
        dlg.Controls.Add(pnlBottom);
        dlg.AcceptButton = btnUpdate;
        dlg.CancelButton = btnLater;

        return dlg.ShowDialog(this) == DialogResult.OK;
    }

    private static string FormatReleaseNotes(Core.ReleaseInfo release)
    {
        if (string.IsNullOrWhiteSpace(release.ReleaseNotes))
        {
            return Strings.T(
                $"• Phiên bản mới {release.TagName} đã sẵn sàng.{Environment.NewLine}• Tải về trực tiếp từ GitHub Releases và kiểm tra toàn vẹn SHA-256 trước khi cập nhật.",
                $"• New version {release.TagName} is ready.{Environment.NewLine}• Downloads directly from GitHub Releases and verifies SHA-256 integrity before updating.");
        }

        var formatted = new System.Collections.Generic.List<string>();
        foreach (var raw in release.ReleaseNotes.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line))
            {
                if (formatted.Count > 0 && formatted[^1] != "")
                    formatted.Add("");
                continue;
            }
            if (line.StartsWith("## "))
                line = line[3..].Trim();
            else if (line.StartsWith("### "))
                line = line[4..].Trim();
            else if (line.StartsWith("- ") || line.StartsWith("* "))
                line = "• " + line[2..].Trim();

            line = line.Replace("**", "");
            formatted.Add(line);
        }

        return string.Join(Environment.NewLine, formatted).Trim();
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    // Global hotkey Ctrl+Alt+H mở nhanh Clipboard History, hoạt động cả khi app đang minimize/ở tray.
    // Lưu ý: tránh Ctrl+Shift+V vì trùng với SmartClipVault (cùng tác giả) và nhiều app clipboard khác.
    private const int HotkeyId = 0xC11B;
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_ALT = 0x0001;
    private const uint VK_H = 0x48;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private bool _hotkeyRegistered;

    private void RegisterClipboardHotkey()
    {
        if (_hotkeyRegistered || !IsHandleCreated) return;
        _hotkeyRegistered = RegisterHotKey(Handle, HotkeyId, MOD_CONTROL | MOD_ALT, VK_H);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
        {
            RestoreFromTray();
            SwitchTab("clipboardhistory");
        }
        base.WndProc(ref m);
    }

    // Toast định kỳ qua tray balloon, báo RAM/Disk Health/Software Health khi vượt ngưỡng. Mỗi hạng mục có
    // cooldown riêng để không làm phiền người dùng (theo yêu cầu "đừng làm nhiều tính năng quá").
    private const int HealthAlertCooldownHours = 6;

    private void StartHealthAlertTimer()
    {
        _healthAlertTimer = new System.Windows.Forms.Timer { Interval = 30 * 60 * 1000 };
        _healthAlertTimer.Tick += async (_, _) => await CheckHealthAlertsAsync();
        _healthAlertTimer.Start();
    }

    private bool ShouldAlert(string key)
    {
        if (_lastHealthAlertAt.TryGetValue(key, out var last) && (DateTime.Now - last).TotalHours < HealthAlertCooldownHours)
            return false;
        _lastHealthAlertAt[key] = DateTime.Now;
        return true;
    }

    private async Task CheckHealthAlertsAsync()
    {
        try
        {
            var mem = Core.MemoryOptimizerService.GetMemorySnapshot();
            if (mem.UsedPercent >= 85 && ShouldAlert("ram"))
            {
                _trayIcon.ShowBalloonTip(5000, "WinClean",
                    Strings.T($"RAM đang dùng {mem.UsedPercent}% — mở tab Tối ưu RAM để giải phóng.", $"RAM usage is at {mem.UsedPercent}% — open Memory Optimizer to free it up."),
                    ToolTipIcon.Warning);
            }

            var disks = await Core.DiskHealthService.GetDisksAsync(false);
            var unhealthy = disks.FirstOrDefault(d => d.Status is Core.DiskHealthStatus.Unhealthy or Core.DiskHealthStatus.Warning);
            if (unhealthy != null && ShouldAlert("diskhealth"))
            {
                _trayIcon.ShowBalloonTip(5000, "WinClean",
                    Strings.T($"Ổ đĩa {unhealthy.FriendlyName} có dấu hiệu bất thường — kiểm tra ở tab Sức khỏe ổ đĩa.", $"Drive {unhealthy.FriendlyName} shows signs of trouble — check the Disk Health tab."),
                    ToolTipIcon.Warning);
            }

            var software = await Core.SoftwareHealthService.ComputeAsync();
            if (software.Score < 50 && ShouldAlert("softwarehealth"))
            {
                _trayIcon.ShowBalloonTip(5000, "WinClean",
                    Strings.T($"Điểm sức khỏe phần mềm chỉ {software.Score}/100 — xem gợi ý ở tab Kiểm tra sức khỏe phần mềm.", $"Software health score is only {software.Score}/100 — see suggestions in the Software Health Check tab."),
                    ToolTipIcon.Warning);
            }
        }
        catch { /* không để lỗi ở vòng kiểm tra ngầm làm crash app */ }
    }

    private void OnDiskScanningChanged(bool scanning) => _diskScanInProgress = scanning;

    private void OnMainFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_forceExit && _diskScanInProgress && e.CloseReason == CloseReason.UserClosing)
        {
            var confirm = MessageBox.Show(
                Strings.T("Đang quét ổ đĩa. Thoát bây giờ sẽ hủy việc quét. Vẫn thoát?", "A disk scan is in progress. Exiting now will cancel it. Exit anyway?"),
                "WinClean", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        if (!_forceExit && e.CloseReason == CloseReason.UserClosing && AppDataService.LoadSettings().MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            _trayIcon.ShowBalloonTip(2000, "WinClean", Strings.MinimizedToTray, ToolTipIcon.Info);
        }
    }

    private void OnSettingsApplied()
    {
        Theme.ApplyTheme(AppDataService.LoadSettings().IsDarkMode);
        _tabMeta = BuildTabMeta();
        BackColor = Theme.MainBg;
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        InitTrayIcon();
        Shown += async (_, _) => await CheckForUpdatesSilentAsync();
        RebuildLayout();
        SwitchTab(_currentTab);
    }

    private void RebuildLayout()
    {
        var oldControls = Controls.Cast<Control>().ToList();
        Controls.Clear();
        _navItems.Clear();
        _navGroups.Clear();
        foreach (var p in _tabPanels.Values) p.Dispose();
        _tabPanels.Clear();
        foreach (var c in oldControls) c.Dispose();

        var sidebar = BuildSidebar();
        var main = BuildMainArea();

        Controls.Add(main);
        Controls.Add(sidebar);

        BuildTabPanels();
        foreach (var panel in _tabPanels.Values)
            ApplyControlTheme(panel);
    }

    private static void ApplyControlTheme(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is CheckBox or RadioButton or TreeView or CheckedListBox or ListBox or TextBox)
            {
                c.ForeColor = Theme.TitleText;
                if (c is TreeView or CheckedListBox or ListBox or TextBox)
                    c.BackColor = Theme.CardBg;
            }
            else if (c is DataGridView dgv)
            {
                dgv.BackgroundColor = Theme.CardBg;
                dgv.GridColor = Theme.CardBorder;
                dgv.EnableHeadersVisualStyles = false;
                dgv.DefaultCellStyle.BackColor = Theme.CardBg;
                dgv.DefaultCellStyle.ForeColor = Theme.TitleText;
                dgv.ColumnHeadersDefaultCellStyle.BackColor = Theme.TopbarBg;
                dgv.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TitleText;
            }
            else if (c is ComboBox or NumericUpDown)
            {
                c.BackColor = Theme.CardBg;
                c.ForeColor = Theme.TitleText;
            }

            if (c.HasChildren) ApplyControlTheme(c);
        }
    }

    private void OnRegistryIssueCountChanged(int count)
    {
        if (IsDisposed || _registryNav is null) return;

        void UpdateBadge()
        {
            if (IsDisposed) return;
            _registryNav.SetBadge(count > 0 ? count.ToString() : null);
        }

        if (InvokeRequired)
            BeginInvoke(UpdateBadge);
        else
            UpdateBadge();
    }

    // ---------------------------------------------------------------- Sidebar

    private Panel BuildSidebar()
    {
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 210, BackColor = Theme.SidebarBg };

        var footerSep = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.SidebarSeparator };
        var settingsItem = MakeNav("settings", "⚙️", Strings.T("Cài đặt", "Settings"));
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            BackColor = Theme.SidebarBg,
            Padding = new Padding(0, 4, 0, 4),
            Height = settingsItem.Height + footerSep.Height + 8,
        };
        footer.Controls.Add(settingsItem);
        footer.Controls.Add(footerSep);

        var navScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.SidebarBg };
        var navSearch = BuildNavSearchBox();

        var (oneClickGroup, oneClickLabel, oneClickItems) = BuildNavGroup(null, new[] { ("oneclick", "⚡", Strings.T("Bảo trì 1-Click", "1-Click Maintenance"), (string?)null) });
        var sep1 = BuildSeparator();
        var (cleanerGroup, cleanerLabel, cleanerItems) = BuildNavGroup(Strings.T("Dọn dẹp", "Cleaner"), new[]
        {
            ("registry", "🗂️", Strings.T("Dọn dẹp Registry", "Registry Cleaner"), (string?)null),
            ("regfinder", "🔎", Strings.T("Tìm Registry", "Registry Finder"), (string?)null),
            ("tracks", "👁️", Strings.T("Xóa dấu vết", "Tracks Eraser"), (string?)null),
            ("temp", "🗑️", Strings.T("Dọn file tạm", "Temp Files"), (string?)null),
            ("duplicates", "🧩", Strings.T("File trùng lặp", "Duplicate Files"), (string?)null),
            ("largefiles", "🪨", Strings.T("File dung lượng lớn", "Large Files"), (string?)null),
            ("browsercleaner", "🧽", Strings.T("Dọn trình duyệt", "Browser Cleanup"), (string?)null),
            ("diskanalyzer", "🧩", Strings.T("Phân tích ổ đĩa", "Disk Analyzer"), (string?)null),
            ("emptyfolders", "📂", Strings.T("Thư mục rỗng", "Empty Folders"), (string?)null),
            ("fileshredder", "🔥", Strings.T("Xóa file vĩnh viễn", "File Shredder"), (string?)null),
            ("quicksearch", "🔎", Strings.T("Tìm nhanh", "Quick Search"), (string?)null),
            ("fileencrypter", "🔒", Strings.T("Mã hoá file", "File Encrypter"), (string?)null),
            ("filesplitter", "✂️", Strings.T("Chia/ghép file", "File Splitter"), (string?)null),
            ("archive", "🗜️", Strings.T("Nén & Giải nén", "Compress & Extract"), (string?)null),
            ("fileundelete", "🧲", Strings.T("Khôi phục file đã xóa", "File Undelete"), (string?)null),
            ("defrag", "🧹", Strings.T("Chống phân mảnh", "Defrag"), (string?)null),
        });
        _registryNav = _navItems.FirstOrDefault(n => n.TabKey == "registry");
        var sep2 = BuildSeparator();
        var (optimizerGroup, optimizerLabel, optimizerItems) = BuildNavGroup(Strings.T("Tối ưu", "Optimizer"), new[]
        {
            ("optimizer", "🧰", Strings.T("Tổng quan", "Overview"), (string?)null),
            ("startup", "🚀", Strings.T("Khởi động", "Startup Manager"), (string?)null),
            ("contextmenu", "🖱️", Strings.T("Menu chuột phải", "Context Menu"), (string?)null),
            ("autoruns", "🧬", Strings.T("Autoruns nâng cao", "Advanced Autoruns"), (string?)null),
            ("gamemode", "🎮", Strings.T("Game/Hiệu năng", "Game/Performance"), (string?)null),
            ("memory", "🧠", Strings.T("Tối ưu RAM", "Memory Optimizer"), (string?)null),
            ("tools", "🔗", Strings.T("Sửa Shortcut", "Shortcut Fixer"), (string?)null),
            ("network", "🌐", Strings.T("Tối ưu Mạng", "Network Optimizer"), (string?)null),
            ("services", "🛠️", Strings.T("Tối ưu Dịch vụ", "Service Optimizer"), (string?)null),
            ("boottime", "⏱️", Strings.T("Phân tích khởi động", "Boot Time Analyzer"), (string?)null),
            ("scheduledtasks", "📅", Strings.T("Lịch tác vụ", "Task Scheduler"), (string?)null),
            ("benchmark", "⚡", Strings.T("Benchmark RAM/Ổ đĩa", "RAM/Disk Benchmark"), (string?)null),
            ("windowsupdate", "🪟", Strings.T("Windows Update", "Windows Update"), (string?)null),
            ("softwareupdate", "🔄", Strings.T("Cập nhật phần mềm", "Software Update"), (string?)null),
            ("driverbackup", "💽", Strings.T("Sao lưu Driver", "Driver Backup"), (string?)null),
        });
        var sep3 = BuildSeparator();
        var (managementGroup, managementLabel, managementItems) = BuildNavGroup(Strings.T("Quản lý", "Management"), new[]
        {
            ("sysinfo", "🖥️", Strings.T("Thông tin hệ thống", "System Information"), (string?)null),
            ("checkdisk", "💿", Strings.T("Kiểm tra ổ đĩa", "Check Disk"), (string?)null),
            ("diskhealth", "❤️‍🩹", Strings.T("Sức khỏe ổ đĩa", "Disk Health"), (string?)null),
            ("netmonitor", "📶", Strings.T("Theo dõi băng thông", "Bandwidth Monitor"), (string?)null),
            ("softwarehealth", "🩺", Strings.T("Kiểm tra sức khỏe phần mềm", "Software Health Check"), (string?)null),
            ("powerplan", "⚡", Strings.T("Quản lý Power Plan", "Power Plan Manager"), (string?)null),
            ("clipboardhistory", "📋", Strings.T("Lịch sử Clipboard", "Clipboard History"), (string?)null),
            ("hotkeymanager", "⌨️", Strings.T("Quản lý Hotkey", "Hotkey Manager"), (string?)null),
            ("batteryhealth", "🔋", Strings.T("Độ bền pin", "Battery Health"), (string?)null),
            ("wifipasswords", "📶", Strings.T("Mật khẩu Wi-Fi", "Wi-Fi Passwords"), (string?)null),
            ("processmanager", "⚙️", Strings.T("Quản lý tiến trình", "Process Manager"), (string?)null),
            ("uninstaller", "💣", Strings.T("Gỡ cài đặt", "Uninstaller"), (string?)null),
            ("fontmanager", "🔤", Strings.T("Quản lý Font", "Font Manager"), (string?)null),
            ("filelockfinder", "🔓", Strings.T("Tìm file bị khóa", "File Lock Finder"), (string?)null),
            ("privacymanager", "🛡️", Strings.T("Quyền riêng tư", "Privacy Manager"), (string?)null),
            ("browserextensions", "🧩", Strings.T("Extension trình duyệt", "Browser Extensions"), (string?)null),
            ("hostsmanager", "🌍", Strings.T("Hosts File && Firewall", "Hosts File && Firewall"), (string?)null),
            ("restore", "🔄", Strings.T("Khôi phục", "Restore Center"), (string?)null),
            ("systemrestore", "↩️", Strings.T("Điểm khôi phục", "System Restore"), (string?)null),
            ("ignore", "🚫", Strings.T("Bỏ qua", "Ignore List"), (string?)null),
            ("logs", "📋", Strings.T("Nhật ký", "Logs"), (string?)null),
        });

        UiHelpers.StackTop(navScroll, oneClickGroup, sep1, cleanerGroup, sep2, optimizerGroup, sep3, managementGroup);

        _navGroups.Add((null, oneClickGroup, oneClickLabel, oneClickItems));
        _navGroups.Add((sep1, cleanerGroup, cleanerLabel, cleanerItems));
        _navGroups.Add((sep2, optimizerGroup, optimizerLabel, optimizerItems));
        _navGroups.Add((sep3, managementGroup, managementLabel, managementItems));

        var header = BuildSidebarHeader();

        sidebar.Controls.Add(navScroll);
        sidebar.Controls.Add(navSearch);
        sidebar.Controls.Add(footer);
        sidebar.Controls.Add(header);
        return sidebar;
    }

    private static Panel BuildSidebarHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 54,
            BackColor = Theme.SidebarHeaderBg,
            Padding = new Padding(16, 12, 12, 10),
        };

        var logo = new Guna2Panel
        {
            Size = new Size(26, 26),
            BackColor = Color.Transparent,
            FillColor = Theme.Primary,
            BorderRadius = 6,
            Location = new Point(14, 13),
        };
        var logoLabel = new Label
        {
            Text = "🧹",
            Font = Theme.FontEmoji,
            ForeColor = Color.White,
            BackColor = Color.Transparent,
            AutoSize = false,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        logo.Controls.Add(logoLabel);

        var title = new Label
        {
            Text = "WinClean",
            Font = Theme.FontCardTitle,
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(48, 10),
        };
        var ver = new Label
        {
            Text = $"v{Core.UpdateService.CurrentVersion}",
            Font = Theme.FontSmall,
            ForeColor = Color.FromArgb(0x3d, 0x6a, 0x8a),
            AutoSize = true,
            Location = new Point(48, 28),
        };

        header.Controls.Add(logo);
        header.Controls.Add(title);
        header.Controls.Add(ver);
        return header;
    }

    private (Panel Group, Label? GroupLabel, NavItem[] Items) BuildNavGroup(string? label, (string key, string icon, string text, string? badge)[] items)
    {
        var group = new Panel
        {
            Dock = DockStyle.Top,
            BackColor = Theme.SidebarBg,
            Height = items.Length * 34 + (label is null ? 8 : 28),
        };

        var stack = new List<Control>();
        Label? groupLabel = null;
        if (label is not null)
        {
            groupLabel = new Label
            {
                Dock = DockStyle.Top,
                Text = label.ToUpperInvariant(),
                Font = Theme.FontBadge,
                ForeColor = Theme.NavLabel,
                Height = 20,
                Padding = new Padding(16, 6, 0, 0),
            };
            stack.Add(groupLabel);
        }

        var navItems = new List<NavItem>();
        foreach (var (key, icon, text, badge) in items)
        {
            var nav = MakeNav(key, icon, text, badge);
            navItems.Add(nav);
            stack.Add(nav);
        }

        UiHelpers.StackTop(group, stack.ToArray());
        return (group, groupLabel, navItems.ToArray());
    }

    // ------------------------------------------------------------ Nav search

    private TextBox? _navSearchBox;
    private Action? _clearNavSearch;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.Shift | Keys.F))
        {
            SwitchTab("quicksearch");
            return true;
        }
        if (keyData == (Keys.Control | Keys.K) || keyData == (Keys.Control | Keys.F))
        {
            if (_navSearchBox is { IsDisposed: false })
            {
                _navSearchBox.Focus();
                _navSearchBox.SelectAll();
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private Panel BuildNavSearchBox()
    {
        var wrap = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.SidebarBg, Padding = new Padding(10, 4, 10, 6) };
        var inner = new Panel { Dock = DockStyle.Fill, BackColor = Theme.NavHoverBg, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(4, 3, 2, 2) };

        var box = new TextBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.NavHoverBg,
            ForeColor = Color.White,
            Font = Theme.FontSmall,
            PlaceholderText = Strings.T("🔎 Tìm chức năng... (Ctrl+K)", "🔎 Find a feature... (Ctrl+K)"),
        };
        _navSearchBox = box;

        var btnClear = new Label
        {
            Dock = DockStyle.Right,
            Width = 22,
            Text = "✕",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Theme.MutedText,
            BackColor = Theme.NavHoverBg,
            Cursor = Cursors.Hand,
            Visible = false,
        };

        var filterTimer = new System.Windows.Forms.Timer { Interval = 150 };
        filterTimer.Tick += (_, _) => { filterTimer.Stop(); FilterNav(box.Text); };
        box.TextChanged += (_, _) =>
        {
            btnClear.Visible = box.TextLength > 0;
            filterTimer.Stop();
            filterTimer.Start();
        };
        box.Disposed += (_, _) => filterTimer.Dispose();

        void ClearSearch(bool refocus = false)
        {
            filterTimer.Stop();
            if (box.TextLength > 0) box.Clear();
            btnClear.Visible = false;
            FilterNav("");
            if (refocus) box.Focus();
        }
        _clearNavSearch = () => ClearSearch(false);

        btnClear.Click += (_, _) => ClearSearch(true);
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && box.TextLength > 0)
            {
                e.SuppressKeyPress = true;
                ClearSearch(false);
                return;
            }
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            var firstMatch = _navGroups.SelectMany(g => g.Items).FirstOrDefault(n => n.Visible);
            if (firstMatch is null) return;
            SwitchTab(firstMatch.TabKey);
        };

        inner.Controls.Add(box);
        inner.Controls.Add(btnClear);
        wrap.Controls.Add(inner);
        return wrap;
    }

    private void FilterNav(string query)
    {
        query = query.Trim();
        bool hasQuery = query.Length > 0;

        for (int i = 0; i < _navGroups.Count; i++)
        {
            var (separator, group, groupLabel, items) = _navGroups[i];
            int visibleCount = 0;
            foreach (var item in items)
            {
                bool match = !hasQuery || item.MatchesSearch(query);
                item.Visible = match;
                if (match) visibleCount++;
            }

            if (groupLabel is not null) groupLabel.Visible = !hasQuery || visibleCount > 0;
            group.Visible = visibleCount > 0;
            group.Height = visibleCount * 34 + (groupLabel is null ? 8 : (groupLabel.Visible ? 28 : 0));
            if (separator is not null) separator.Visible = group.Visible;
        }
    }

    private static Panel BuildSeparator()
    {
        var wrap = new Panel { Dock = DockStyle.Top, Height = 7, BackColor = Theme.SidebarBg, Padding = new Padding(10, 3, 10, 3) };
        var line = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.SidebarSeparator };
        wrap.Controls.Add(line);
        return wrap;
    }

    private NavItem MakeNav(string key, string icon, string text, string? badge = null)
    {
        var item = new NavItem(key, icon, text, badge);
        item.Click += (_, _) => SwitchTab(item.TabKey);
        _navItems.Add(item);
        return item;
    }

    // ------------------------------------------------------------- Main area

    private Panel BuildMainArea()
    {
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };

        var topBar = BuildTopBar();
        var statusBar = BuildStatusBar();

        _contentHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Padding = new Padding(20, 16, 20, 16), AutoScroll = true };

        var busyBar = new ProgressBar { Dock = DockStyle.Top, Height = 3, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30, Visible = false };
        BusyIndicator.Attach(busyBar);

        main.Controls.Add(_contentHost);
        main.Controls.Add(statusBar);
        main.Controls.Add(busyBar);
        main.Controls.Add(topBar);
        return main;
    }

    private Panel BuildTopBar()
    {
        var bar = new Panel { Dock = DockStyle.Top, Height = 62, BackColor = Theme.TopbarBg, Padding = new Padding(20, 10, 20, 9) };
        var border = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Theme.TopbarBorder };

        _topIcon = new Label { Font = Theme.FontEmojiLarge, AutoSize = true, Location = new Point(18, 16) };
        _topTitle = new Label { Font = Theme.FontTitle, ForeColor = Theme.TitleText, AutoSize = true, Location = new Point(52, 8) };
        _topDesc = new Label { Font = Theme.FontSmall, ForeColor = Theme.DescText, AutoSize = true, Location = new Point(52, 34) };

        var author = new Label
        {
            Text = Strings.T("☰ Menu ▾", "☰ Menu ▾"),
            Font = Theme.FontSmall,
            ForeColor = Theme.LightMutedText,
            TextAlign = ContentAlignment.MiddleRight,
            AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Cursor = Cursors.Hand,
        };
        bar.Resize += (_, _) => author.Location = new Point(bar.Width - author.PreferredWidth - 20, 20);
        author.Location = new Point(bar.Width - author.PreferredWidth - 20, 20);

        var appMenu = UiHelpers.ThemedMenuStrip();

        var itemRestoreCenter = new ToolStripMenuItem(Strings.T("🔄 Trung tâm khôi phục", "🔄 Restore Center")) { ForeColor = Theme.TitleText };
        itemRestoreCenter.Click += (_, _) => SwitchTab("restore");

        var itemSettings = new ToolStripMenuItem(Strings.T("⚙️ Cài đặt", "⚙️ Settings")) { ForeColor = Theme.TitleText };
        itemSettings.Click += (_, _) => SwitchTab("settings");

        var itemOpenLogs = new ToolStripMenuItem(Strings.T("📋 Mở thư mục Logs", "📋 Open Logs Folder")) { ForeColor = Theme.TitleText };
        itemOpenLogs.Click += (_, _) => UiHelpers.OpenFolderInExplorer(AppDataService.LogsDir);

        var itemOpenBackups = new ToolStripMenuItem(Strings.T("📦 Mở thư mục Backups", "📦 Open Backups Folder")) { ForeColor = Theme.TitleText };
        itemOpenBackups.Click += (_, _) => UiHelpers.OpenFolderInExplorer(RegistryCleanerService.BackupDirectory);

        var itemAbout = new ToolStripMenuItem(Strings.T("ℹ️ Giới thiệu", "ℹ️ About")) { ForeColor = Theme.TitleText };
        itemAbout.Click += (_, _) => MessageBox.Show(
            Strings.T($"WinClean v{Core.UpdateService.CurrentVersion}\nTác giả: ThanhCode93\n\nCông cụ dọn dẹp và tối ưu hóa Windows.", $"WinClean v{Core.UpdateService.CurrentVersion}\nAuthor: ThanhCode93\n\nA Windows cleanup and optimization tool."),
            Strings.T("Giới thiệu", "About"), MessageBoxButtons.OK, MessageBoxIcon.Information);

        var itemCheckUpdate = new ToolStripMenuItem(Strings.T("🔄 Kiểm tra cập nhật", "🔄 Check for Updates")) { ForeColor = Theme.TitleText };
        itemCheckUpdate.Click += async (_, _) => await CheckForUpdatesInteractiveAsync();

        var itemReportIssue = new ToolStripMenuItem(Strings.T("🐛 Báo lỗi (GitHub Issues)", "🐛 Report Issue (GitHub)")) { ForeColor = Theme.TitleText };
        itemReportIssue.Click += (_, _) => OpenExternalUrl("https://github.com/ThanhNguyenVN93/WinClean/issues");

        var itemDonate = new ToolStripMenuItem(Strings.T("❤️ Ủng hộ tác giả", "❤️ Donate")) { ForeColor = Theme.TitleText };
        itemDonate.Click += (_, _) => OpenExternalUrl("http://nguyenthanhdev.com/donate");

        appMenu.Items.Add(itemRestoreCenter);
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add(itemOpenLogs);
        appMenu.Items.Add(itemOpenBackups);
        appMenu.Items.Add(itemSettings);
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add(itemAbout);
        appMenu.Items.Add(itemCheckUpdate);
        appMenu.Items.Add(new ToolStripSeparator());
        appMenu.Items.Add(itemReportIssue);
        appMenu.Items.Add(itemDonate);

        author.Click += (_, _) => appMenu.Show(author, new Point(0, author.Height));

        bar.Controls.Add(_topIcon);
        bar.Controls.Add(_topTitle);
        bar.Controls.Add(_topDesc);
        bar.Controls.Add(author);
        bar.Controls.Add(border);
        return bar;
    }

    private Panel BuildStatusBar()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 38, BackColor = Theme.StatusBarBg, Padding = new Padding(16, 5, 16, 5) };

        _statusDot = new Guna2Panel { Size = new Size(8, 8), BackColor = Color.Transparent, FillColor = Theme.Success, BorderRadius = 4, Location = new Point(16, 15) };

        bool isAdmin = false;
        try
        {
            using var id = System.Security.Principal.WindowsIdentity.GetCurrent();
            isAdmin = new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { }

        string adminSuffix = isAdmin
            ? Strings.T("🛡 Admin", "🛡 Admin")
            : Strings.T("👤 User thường (Bấm để chạy Admin)", "👤 Standard User (Click to Run as Admin)");

        _statusText = new Label
        {
            Text = $"{Strings.Ready} / {adminSuffix}",
            Font = Theme.FontSmall,
            ForeColor = Theme.StatusBarText,
            AutoSize = true,
            Location = new Point(32, 12),
            Cursor = isAdmin ? Cursors.Default : Cursors.Hand
        };
        _statusExtra = new Label { Visible = false };
        if (!isAdmin)
        {
            _statusText.Click += (_, _) =>
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath)
                    {
                        UseShellExecute = true,
                        Verb = "runas"
                    });
                    _forceExit = true;
                    Close();
                }
                catch { }
            };
        }

        bool isViRight = !Strings.IsEnglish;
        string bootTimeSuffix = "";
        string baseUptimeText = StatusQuotes.FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64), isViRight);

        var right = new Label
        {
            Text = $"{baseUptimeText}\r\n{StatusQuotes.GetRandom(isViRight)}",
            Font = Theme.FontSmall,
            ForeColor = Theme.StatusBarText,
            TextAlign = ContentAlignment.MiddleRight,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Cursor = Cursors.Hand,
        };
        void PositionRight() => right.Location = new Point(bar.Width - right.PreferredWidth - 16, (bar.Height - right.PreferredHeight) / 2);
        bar.Resize += (_, _) => PositionRight();
        PositionRight();

        void RefreshQuote()
        {
            if (right.IsDisposed) return;
            baseUptimeText = StatusQuotes.FormatUptime(TimeSpan.FromMilliseconds(Environment.TickCount64), isViRight);
            right.Text = $"{baseUptimeText}{bootTimeSuffix}\r\n{StatusQuotes.GetRandom(isViRight)}";
            PositionRight();
        }

        right.Click += (_, _) => RefreshQuote();

        var quoteTimer = new System.Windows.Forms.Timer { Interval = 30000 };
        quoteTimer.Tick += (_, _) => RefreshQuote();
        quoteTimer.Start();
        bar.Disposed += (_, _) => { quoteTimer.Stop(); quoteTimer.Dispose(); };

        _ = Task.Run(async () =>
        {
            try
            {
                var (available, records, _) = await BootTimeAnalyzerService.GetBootHistoryAsync(1);
                if (right.IsDisposed) return;
                double seconds = available && records.Count > 0
                    ? records[0].TotalBootSeconds
                    : Environment.TickCount64 / 1000.0;
                bootTimeSuffix = isViRight ? $"  ·  🚀 Khởi động: {seconds:F1}s" : $"  ·  🚀 Boot: {seconds:F1}s";
                if (right.IsDisposed) return;
                right.BeginInvoke(() =>
                {
                    if (right.IsDisposed) return;
                    string currentQuoteLine = right.Text.Contains('\n') ? right.Text[(right.Text.IndexOf('\n') + 1)..] : "";
                    right.Text = $"{baseUptimeText}{bootTimeSuffix}\r\n{currentQuoteLine}";
                    PositionRight();
                });
            }
            catch { }
        });

        bar.Controls.Add(_statusDot);
        bar.Controls.Add(_statusText);
        bar.Controls.Add(right);
        return bar;
    }

    private void SetStatus(string text, string extra = "", Color? color = null)
    {
        _statusText.Text = text;
        _statusExtra.Text = extra;
        _statusDot.FillColor = color ?? Theme.Success;
    }

    // -------------------------------------------------------------- Switching

    private void SwitchTab(string key)
    {
        _currentTab = key;
        _clearNavSearch?.Invoke();
        NavItem? activeNav = null;
        foreach (var item in _navItems)
        {
            bool active = item.TabKey == key;
            item.IsActive = active;
            if (active) activeNav = item;
        }
        if (activeNav != null)
        {
            Control? p = activeNav.Parent;
            while (p != null)
            {
                if (p is ScrollableControl sc && sc.AutoScroll)
                {
                    sc.ScrollControlIntoView(activeNav);
                    break;
                }
                p = p.Parent;
            }
        }
        foreach (var (k, panel) in _tabPanels) panel.Visible = k == key;

        if (!_tabMeta.TryGetValue(key, out var meta)) return;
        _topIcon.Text = meta.Icon;
        _topTitle.Text = meta.Title;
        _topDesc.Text = meta.Desc;
    }

    private void BuildTabPanels()
    {
        AddTab("oneclick", TabOneClick.Build);
        AddTab("registry", TabRegistry.Build);
        AddTab("regfinder", TabRegistryFinder.Build);
        AddTab("tracks", TabTracks.Build);
        AddTab("temp", TabTemp.Build);
        AddTab("duplicates", TabDuplicateFiles.Build);
        AddTab("largefiles", TabLargeFiles.Build);
        AddTab("browsercleaner", TabBrowserCleaner.Build);
        AddTab("diskanalyzer", TabDiskAnalyzer.Build);
        AddTab("optimizer", () => TabOptimizerOverview.Build(SwitchTab));
        AddTab("startup", TabStartup.Build);
        AddTab("contextmenu", TabContextMenu.Build);
        AddTab("autoruns", TabAutoruns.Build);
        AddTab("gamemode", TabGameMode.Build);
        AddTab("network", TabNetwork.Build);
        AddTab("memory", TabMemory.Build);
        AddTab("tools", TabTools.Build);
        AddTab("services", TabServices.Build);
        AddTab("boottime", TabBootTime.Build);
        AddTab("scheduledtasks", TabScheduledTasks.Build);
        AddTab("uninstaller", TabUninstaller.Build);
        AddTab("fontmanager", TabFontManager.Build);
        AddTab("filelockfinder", TabFileLockFinder.Build);
        AddTab("archive", () => new Tabs.TabArchive());
        AddTab("benchmark", TabBenchmark.Build);
        AddTab("windowsupdate", TabWindowsUpdate.Build);
        AddTab("driverbackup", TabDriverBackup.Build);
        AddTab("sysinfo", TabSystemInfo.Build);
        AddTab("checkdisk", TabCheckDisk.Build);
        AddTab("diskhealth", TabDiskHealth.Build);
        AddTab("netmonitor", TabNetMonitor.Build);
        AddTab("softwarehealth", TabSoftwareHealth.Build);
        AddTab("powerplan", () => TabPowerPlan.Build(SwitchTab));
        AddTab("clipboardhistory", TabClipboardHistory.Build);
        AddTab("hotkeymanager", TabHotkeyManager.Build);
        AddTab("batteryhealth", TabBatteryHealth.Build);
        AddTab("wifipasswords", TabWifiPasswords.Build);
        AddTab("processmanager", TabProcessManager.Build);
        AddTab("emptyfolders", TabEmptyFolderFinder.Build);
        AddTab("fileshredder", TabFileShredder.Build);
        AddTab("quicksearch", TabQuickSearch.Build);
        AddTab("fileencrypter", TabFileEncrypter.Build);
        AddTab("filesplitter", TabFileSplitter.Build);
        AddTab("fileundelete", TabFileUndelete.Build);
        AddTab("defrag", TabDefrag.Build);
        AddTab("softwareupdate", TabSoftwareUpdate.Build);
        AddTab("privacymanager", TabPrivacyManager.Build);
        AddTab("browserextensions", TabBrowserExtensions.Build);
        AddTab("hostsmanager", TabHostsManager.Build);
        AddTab("restore", TabRestore.Build);
        AddTab("systemrestore", TabSystemRestore.Build);
        AddTab("ignore", TabIgnore.Build);
        AddTab("logs", TabLogs.Build);
        AddTab("settings", TabSettings.Build);
    }

    private void AddTab(string key, Func<Panel> factory)
    {
        Panel panel;
        try
        {
            panel = factory();
        }
        catch (Exception ex)
        {
            panel = new Panel();
            panel.Controls.Add(new Label
            {
                Dock = DockStyle.Top,
                Height = 60,
                Text = Strings.T($"Không thể tải tab '{key}': {ex.Message}", $"Could not load tab '{key}': {ex.Message}"),
                ForeColor = Theme.Danger,
            });
        }

        panel.Dock = DockStyle.Fill;
        panel.Visible = false;
        _tabPanels[key] = panel;
        _contentHost.Controls.Add(panel);
    }
}
