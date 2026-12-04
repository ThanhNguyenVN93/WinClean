namespace frm_cleanup;

internal static class Program
{
    /// <summary>True khi app được Windows tự khởi chạy ẩn (đăng ký bởi StartupManagerService.SetSelfAutoStart).</summary>
    public static bool StartMinimized { get; private set; }

    /// <summary>Thư mục được truyền vào từ menu chuột phải "Quét trùng lặp với WinClean" (--scan-folder "path").</summary>
    public static string? PendingScanFolder { get; private set; }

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

        int scanFolderIdx = Array.IndexOf(args, "--scan-folder");
        if (scanFolderIdx >= 0 && scanFolderIdx + 1 < args.Length)
            PendingScanFolder = args[scanFolderIdx + 1];

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.ToString(), "Unhandled UI Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            MessageBox.Show(e.ExceptionObject?.ToString() ?? "Unknown error", "Unhandled Domain Exception", MessageBoxButtons.OK, MessageBoxIcon.Error);

        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
