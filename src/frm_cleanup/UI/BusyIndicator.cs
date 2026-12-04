using System.Threading;

namespace frm_cleanup.UI;

/// <summary>Thanh tiến trình mỏng, dạng marquee (không xác định %), gắn cố định ngay dưới top bar của
/// MainForm. Bất kỳ tab nào chạy thao tác chạy ngầm (quét, dọn, gỡ...) chỉ cần gọi Show()/Hide() quanh
/// đoạn await, để người dùng luôn thấy app đang xử lý thay vì tưởng bị treo. Đếm số lượng Show() đang mở
/// (_activeCount) để nhiều thao tác overlap nhau vẫn ẩn đúng lúc tất cả đã xong, không ẩn sớm.</summary>
public static class BusyIndicator
{
    private static ProgressBar? _bar;
    private static int _activeCount;

    public static void Attach(ProgressBar bar)
    {
        _bar = bar;
        if (Volatile.Read(ref _activeCount) > 0 && !bar.IsDisposed)
            bar.Visible = true;
    }

    public static void Show()
    {
        if (Interlocked.Increment(ref _activeCount) == 1)
            SetVisible(true);
    }

    public static void Hide()
    {
        while (true)
        {
            int current = Volatile.Read(ref _activeCount);
            if (current <= 0) return;
            if (Interlocked.CompareExchange(ref _activeCount, current - 1, current) == current)
            {
                if (current - 1 == 0) SetVisible(false);
                return;
            }
        }
    }

    private static void SetVisible(bool visible)
    {
        var bar = _bar;
        if (bar == null || bar.IsDisposed) return;
        if (bar.InvokeRequired)
        {
            try { bar.BeginInvoke(new Action(() => { if (!bar.IsDisposed) bar.Visible = visible; })); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }
        else
        {
            bar.Visible = visible;
        }
    }
}
