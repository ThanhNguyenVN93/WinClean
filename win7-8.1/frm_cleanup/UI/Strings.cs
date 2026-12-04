using frm_cleanup.Core;

namespace frm_cleanup.UI;

internal static class Strings
{
    public static bool IsEnglish => string.Equals(AppDataService.LoadSettings().Language, "en", StringComparison.OrdinalIgnoreCase);

    public static string T(string vi, string en) => IsEnglish ? en : vi;

    public static string Ready => T("Sẵn sàng", "Ready");
    public static string OpenApp => T("Mở WinClean", "Open WinClean");
    public static string QuickOneClick => T("⚡ 1-Click Bảo trì nhanh", "⚡ 1-Click Maintenance");
    public static string ExitApp => T("Thoát", "Exit");
    public static string MinimizedToTray => T("WinClean đang chạy ngầm ở khay hệ thống.", "WinClean is running in the system tray.");
}
