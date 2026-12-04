using System.Runtime.InteropServices;
using System.Threading;

namespace frm_cleanup;

internal static class Program
{
    /// <summary>True khi app được Windows tự khởi chạy ẩn (đăng ký bởi StartupManagerService.SetSelfAutoStart).</summary>
    public static bool StartMinimized { get; private set; }

    /// <summary>Thư mục được truyền vào từ menu chuột phải "Quét trùng lặp với WinClean" (--scan-folder "path").</summary>
    public static string? PendingScanFolder { get; private set; }

    private const string SingleInstanceMutexName = "Local\\frm_cleanup_WinClean_SingleInstance";

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_RESTORE = 9;

    [STAThread]
    static void Main(string[] args)
    {
        StartMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        // Kích hoạt bởi Task Scheduler (AutoCleanService) - dọn rác ẩn hoàn toàn rồi thoát, không hiện UI.
        if (args.Any(a => a.Equals("--autoclean", StringComparison.OrdinalIgnoreCase)))
        {
            Core.AutoCleanService.RunHeadlessCleanAsync().GetAwaiter().GetResult();
            return;
        }

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            // Đã có 1 cửa sổ WinClean đang chạy - đưa cửa sổ đó lên trước thay vì mở thêm bản mới.
            var current = System.Diagnostics.Process.GetCurrentProcess();
            var existing = System.Diagnostics.Process.GetProcessesByName(current.ProcessName)
                .FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero);
            if (existing is not null)
            {
                ShowWindow(existing.MainWindowHandle, SW_RESTORE);
                SetForegroundWindow(existing.MainWindowHandle);
            }
            return;
        }

        int scanFolderIdx = Array.IndexOf(args, "--scan-folder");
        if (scanFolderIdx >= 0 && scanFolderIdx + 1 < args.Length)
            PendingScanFolder = args[scanFolderIdx + 1];

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.ToString(), "Unhandled UI Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            MessageBox.Show(e.ExceptionObject?.ToString() ?? "Unknown error", "Unhandled Domain Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
