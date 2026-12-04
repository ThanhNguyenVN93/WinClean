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

        int scanFolderIdx = Array.IndexOf(args, "--scan-folder");
        if (scanFolderIdx >= 0 && scanFolderIdx + 1 < args.Length)
            PendingScanFolder = args[scanFolderIdx + 1].Trim('"');

        try
        {
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                string? dir = System.IO.Path.GetDirectoryName(exe);
                string exeName = System.IO.Path.GetFileName(exe);
                if (!string.IsNullOrEmpty(dir) && !string.IsNullOrEmpty(exeName))
                {
                    foreach (var oldFile in System.IO.Directory.GetFiles(dir, exeName + ".*.old"))
                    {
                        try { System.IO.File.Delete(oldFile); } catch { }
                    }
                }
                string oldExe = exe + ".old";
                if (System.IO.File.Exists(oldExe)) System.IO.File.Delete(oldExe);
            }
        }
        catch { /* old process may still be exiting */ }

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            string msg = !string.IsNullOrWhiteSpace(PendingScanFolder) ? $"SCAN:{PendingScanFolder}" : "SHOW";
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
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.ToString(), "Unhandled UI Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            MessageBox.Show(e.ExceptionObject?.ToString() ?? "Unknown error", "Unhandled Domain Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);

        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
    }
}
