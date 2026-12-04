namespace frm_cleanup.UI;

/// <summary>Thanh tiến trình mỏng, dạng marquee (không xác định %), gắn cố định ngay dưới top bar của
/// MainForm. Bất kỳ tab nào chạy thao tác chạy ngầm (quét, dọn, gỡ...) chỉ cần gọi Show()/Hide() quanh
/// đoạn await, để người dùng luôn thấy app đang xử lý thay vì tưởng bị treo. Đếm số lượng Show() đang mở
/// (_activeCount) để nhiều thao tác overlap nhau vẫn ẩn đúng lúc tất cả đã xong, không ẩn sớm.</summary>
public static class BusyIndicator
{
    private static ProgressBar? _bar;
    private static int _activeCount;

    public static void Attach(ProgressBar bar) => _bar = bar;

    public static void Show()
    {
        _activeCount++;
        SetVisible(true);
    }

    public static void Hide()
    {
        _activeCount = Math.Max(0, _activeCount - 1);
        if (_activeCount == 0) SetVisible(false);
    }

    private static void SetVisible(bool visible)
    {
        var bar = _bar;
        if (bar == null || bar.IsDisposed) return;
        if (bar.InvokeRequired) bar.BeginInvoke(new Action(() => bar.Visible = visible));
        else bar.Visible = visible;
    }
}
