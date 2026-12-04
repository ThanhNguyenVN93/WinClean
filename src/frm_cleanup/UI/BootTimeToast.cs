using frm_cleanup.Core;
using System;
using System.Windows.Forms;

namespace frm_cleanup.UI;

/// <summary>
/// Tooltip nhỏ gần khay hệ thống (system tray) báo tổng thời gian Windows vừa khởi động xong.
/// Chỉ hiện khi app được Windows tự chạy ẩn lúc khởi động (--minimized).
/// </summary>
internal static class BootTimeToast
{
    public static async void ShowIfStartup()
    {
        if (!Program.StartMinimized) return;

        double seconds;
        try
        {
            var (available, records, _) = await BootTimeAnalyzerService.GetBootHistoryAsync(1);
            seconds = available && records.Count > 0
                ? records[0].TotalBootSeconds
                : Environment.TickCount64 / 1000.0;
        }
        catch
        {
            seconds = Environment.TickCount64 / 1000.0;
        }

        Show(seconds);
    }

    private static void Show(double seconds)
    {
        var notify = new NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? System.Drawing.SystemIcons.Shield,
            Visible = true,
            BalloonTipIcon = ToolTipIcon.Info,
            BalloonTipTitle = Strings.T("Windows vừa khởi động xong", "Windows just finished booting"),
            BalloonTipText = Strings.T($"Tổng thời gian: {seconds:F1} giây", $"Total boot time: {seconds:F1}s"),
        };

        notify.ShowBalloonTip(6000);

        var hideTimer = new System.Windows.Forms.Timer { Interval = 7000 };
        hideTimer.Tick += (_, _) =>
        {
            hideTimer.Stop();
            hideTimer.Dispose();
            notify.Visible = false;
            notify.Dispose();
        };
        hideTimer.Start();
    }
}
