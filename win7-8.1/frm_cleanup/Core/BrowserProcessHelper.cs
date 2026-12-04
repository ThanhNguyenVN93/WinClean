using frm_cleanup.UI;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;

namespace frm_cleanup.Core;

internal static class BrowserProcessHelper
{
    private static readonly (string ProcessName, string DisplayName)[] KnownBrowsers =
    {
        ("chrome", "Google Chrome"),
        ("msedge", "Microsoft Edge"),
        ("brave", "Brave"),
        ("browser", "Cốc Cốc / Yandex"),
        ("opera", "Opera"),
        ("vivaldi", "Vivaldi"),
        ("firefox", "Mozilla Firefox"),
    };

    public static List<(string ProcessName, string DisplayName)> GetRunningBrowsers()
    {
        var running = new List<(string, string)>();
        foreach (var (procName, display) in KnownBrowsers)
        {
            try
            {
                var procs = Process.GetProcessesByName(procName);
                bool any = procs.Length > 0;
                foreach (var p in procs) p.Dispose();
                if (any) running.Add((procName, display));
            }
            catch { }
        }
        return running;
    }

    public static bool PromptAndCloseIfRunning(IWin32Window? owner)
    {
        var running = GetRunningBrowsers();
        if (running.Count == 0) return true;

        string names = string.Join(", ", running.Select(r => r.DisplayName));
        string msg = Strings.T(
            $"Các trình duyệt sau đang chạy: {names}.\n\nĐóng trình duyệt để dọn sạch hoàn toàn dữ liệu đang bị khóa?\n• Yes: Đóng trình duyệt và dọn\n• No: Bỏ qua file đang khóa và tiếp tục\n• Cancel: Hủy dọn dẹp",
            $"The following browsers are running: {names}.\n\nClose them to clean locked files completely?\n• Yes: Close browsers and clean\n• No: Skip locked files and continue\n• Cancel: Cancel cleaning");

        string title = Strings.T("Phát hiện trình duyệt đang chạy", "Running Browsers Detected");
        var res = MessageBox.Show(owner, msg, title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

        if (res == DialogResult.Cancel) return false;
        if (res == DialogResult.No) return true;

        foreach (var (procName, _) in running)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(procName))
                {
                    try
                    {
                        if (p.MainWindowHandle != IntPtr.Zero)
                            p.CloseMainWindow();
                        if (!p.WaitForExit(1500))
                            p.Kill(entireProcessTree: true);
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
        }

        return true;
    }
}
