using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace frm_cleanup;

internal static class Program
{
    /// <summary>True khi app được Windows tự khởi chạy ẩn (đăng ký bởi StartupManagerService.SetSelfAutoStart).</summary>
    public static bool StartMinimized { get; private set; }

    /// <summary>Thư mục được truyền vào từ menu chuột phải "Quét trùng lặp với WinClean" (--scan-folder "path").</summary>
    public static string? PendingScanFolder { get; private set; }

    private const string SingleInstanceMutexName = "Local\\frm_cleanup_WinClean_SingleInstance";
    public static string SingleInstancePipeName { get; } = BuildSingleInstancePipeName();

    private static string BuildSingleInstancePipeName()
    {
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        return $"frm_cleanup_WinClean_SingleInstance_Pipe_{current.SessionId}";
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private const int SW_RESTORE = 9;
    private const int SW_SHOW = 5;

    [STAThread]
    static void Main(string[] args)
    {
        System.Net.ServicePointManager.SecurityProtocol =
            System.Net.SecurityProtocolType.Tls12 |
            System.Net.SecurityProtocolType.Tls11 |
            System.Net.SecurityProtocolType.Tls;

        StartMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        // Kích hoạt bởi Task Scheduler (AutoCleanService) - dọn rác ẩn hoàn toàn rồi thoát, không hiện UI.
        if (args.Any(a => a.Equals("--autoclean", StringComparison.OrdinalIgnoreCase)))
        {
            Core.AutoCleanService.RunHeadlessCleanAsync().GetAwaiter().GetResult();
            return;
        }

        int scanFolderIdx = Array.IndexOf(args, "--scan-folder");
        if (scanFolderIdx >= 0 && scanFolderIdx + 1 < args.Length)
            PendingScanFolder = args[scanFolderIdx + 1].Trim('"');

        using var singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            string msg = !string.IsNullOrWhiteSpace(PendingScanFolder) ? $"SCAN:{PendingScanFolder}" : "SHOW";
            bool sent = false;
            try
            {
                using var pipe = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out);
                pipe.Connect(1000);
                byte[] bytes = Encoding.UTF8.GetBytes(msg);
                pipe.Write(bytes, 0, bytes.Length);
                pipe.Flush();
                sent = true;
            }
            catch { }

            if (!sent)
            {
                using var current = System.Diagnostics.Process.GetCurrentProcess();
                var procs = System.Diagnostics.Process.GetProcessesByName(current.ProcessName);
                try
                {
                    var existing = procs.FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero);
                    if (existing is not null)
                    {
                        IntPtr hwnd = existing.MainWindowHandle;
                        ShowWindow(hwnd, IsIconic(hwnd) ? SW_RESTORE : SW_SHOW);
                        SetForegroundWindow(hwnd);
                    }
                }
                finally
                {
                    foreach (var p in procs) p.Dispose();
                }
            }
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowUnhandledException("Unhandled UI Exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowUnhandledException("Unhandled Domain Exception", e.ExceptionObject);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }

    private static int _showingExceptionDialog;

    private static void ShowUnhandledException(string title, object? exceptionObject)
    {
        if (System.Threading.Interlocked.CompareExchange(ref _showingExceptionDialog, 1, 0) != 0)
            return;

        try
        {
            string message;
            try
            {
                message = exceptionObject?.ToString() ?? "Unknown error";
            }
            catch
            {
                try
                {
                    message = exceptionObject is Exception ex
                        ? $"{ex.GetType().Name}: {ex.Message}"
                        : "Unknown error";
                }
                catch
                {
                    message = "An unexpected error occurred (insufficient memory to format details).";
                }
            }

            try
            {
                MessageBox.Show(message, title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            catch
            {
                // Không để hàm bắt lỗi ném tiếp ngoại lệ (tránh lỗi 1026 khi thiếu bộ nhớ).
            }
        }
        finally
        {
            System.Threading.Interlocked.Exchange(ref _showingExceptionDialog, 0);
        }
    }
}
