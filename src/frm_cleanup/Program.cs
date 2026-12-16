using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace frm_cleanup;

internal static class Program
{
    /// <summary>True khi app được Windows tự khởi chạy ẩn (đăng ký bởi StartupManagerService.SetSelfAutoStart).</summary>
    public static bool StartMinimized { get; private set; }

    /// <summary>Hành động được truyền vào từ menu chuột phải (vd: --scan-folder, --shred-file, ...).</summary>
    public static string? PendingAction { get; private set; }

    /// <summary>Đường dẫn file/thư mục/ổ đĩa được truyền vào từ menu chuột phải.</summary>
    public static string? PendingTarget { get; private set; }

    private const string SingleInstanceMutexName = "Local\\frm_cleanup_WinClean_SingleInstance";
    public static string SingleInstancePipeName { get; } = BuildSingleInstancePipeName();
    private static Mutex? _singleInstanceMutex;

    public static void ReleaseSingleInstanceMutex()
    {
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
        try { _singleInstanceMutex?.Dispose(); _singleInstanceMutex = null; } catch { }
    }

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
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        StartMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        // Kích hoạt bởi Task Scheduler (AutoCleanService) - dọn rác ẩn hoàn toàn rồi thoát, không hiện UI.
        if (args.Any(a => a.Equals("--autoclean", StringComparison.OrdinalIgnoreCase)))
        {
            Core.AutoCleanService.RunHeadlessCleanAsync().GetAwaiter().GetResult();
            return;
        }

        string[] supportedActions =
        {
            "--scan-folder", "--analyze-folder", "--empty-folders", "--large-files",
            "--shred-file", "--encrypt-file", "--unlock-file", "--split-file",
            "--compress", "--extract", "--extract-smart",
            "--check-disk", "--defrag-drive", "--undelete-drive"
        };
        foreach (var act in supportedActions)
        {
            int idx = Array.IndexOf(args, act);
            if (idx >= 0 && idx + 1 < args.Length)
            {
                PendingAction = act;
                PendingTarget = args[idx + 1].Trim('"');
                break;
            }
        }

        CleanupOldUpdateFilesWithRetry();

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            string msg = !string.IsNullOrWhiteSpace(PendingAction) && !string.IsNullOrWhiteSpace(PendingTarget)
                ? $"ACTION:{PendingAction}|{PendingTarget}"
                : "SHOW";
            bool sent = false;
            try
            {
                using var pipe = new NamedPipeClientStream(".", SingleInstancePipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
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

        try
        {
            foreach (var dir in System.IO.Directory.GetDirectories(System.IO.Path.GetTempPath(), "WinClean_Update_*"))
            {
                try { System.IO.Directory.Delete(dir, recursive: true); } catch { }
            }
        }
        catch { }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ShowUnhandledException("Unhandled UI Exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ShowUnhandledException("Unhandled Domain Exception", e.ExceptionObject);

        ApplicationConfiguration.Initialize();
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

    private static void CleanupOldUpdateFilesWithRetry()
    {
        if (TryDeleteOldUpdateFiles()) return;

        // Tiến trình cũ vừa gọi tự cập nhật có thể vẫn đang đóng file handle trong vài trăm ms.
        _ = System.Threading.Tasks.Task.Run(async () =>
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                await System.Threading.Tasks.Task.Delay(500);
                if (TryDeleteOldUpdateFiles()) break;
            }
        });
    }

    private static bool TryDeleteOldUpdateFiles()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return true;

            bool allDeleted = true;
            string? dir = System.IO.Path.GetDirectoryName(exe);
            string exeName = System.IO.Path.GetFileName(exe);
            if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(exeName))
            {
                foreach (var oldFile in System.IO.Directory.GetFiles(dir, exeName + ".*.old"))
                {
                    try { System.IO.File.Delete(oldFile); }
                    catch { allDeleted = false; }
                }
            }

            string oldExe = exe + ".old";
            if (System.IO.File.Exists(oldExe))
            {
                try { System.IO.File.Delete(oldExe); }
                catch { allDeleted = false; }
            }
            return allDeleted;
        }
        catch
        {
            return true;
        }
    }
}
