using System;

namespace frm_cleanup.UI;

/// <summary>Câu trích dẫn ngắn hiển thị ở status bar, đổi ngẫu nhiên mỗi lần refresh.</summary>
internal static class StatusQuotes
{
    private static int _lastIndex = -1;

    private static readonly (string Vi, string En, string Author)[] Quotes =
    {
        ("Việc đơn giản hóa là đỉnh cao của sự tinh tế.", "Simplicity is the ultimate sophistication.", "Leonardo da Vinci"),
        ("Cách tốt nhất để dự đoán tương lai là tạo ra nó.", "The best way to predict the future is to create it.", "Peter Drucker"),
        ("Một hệ thống gọn gàng là một tâm trí thảnh thơi.", "A clean system is a clear mind.", "WinClean"),
        ("Ít hơn, nhưng tốt hơn.", "Less, but better.", "Dieter Rams"),
        ("Hoàn hảo đạt được không phải khi không còn gì để thêm, mà khi không còn gì để bớt.", "Perfection is achieved when there is nothing left to take away.", "Antoine de Saint-Exupéry"),
        ("Chăm sóc máy tính của bạn, nó sẽ chăm sóc công việc của bạn.", "Take care of your machine, it takes care of your work.", "WinClean"),
        ("Thói quen nhỏ mỗi ngày tạo nên khác biệt lớn.", "Small daily habits make a big difference.", "James Clear"),
        ("Tốc độ là tính năng.", "Speed is a feature.", "WinClean"),
        ("Hãy làm cho mọi thứ đơn giản nhất có thể, nhưng không đơn giản hơn.", "Make everything as simple as possible, but not simpler.", "Albert Einstein"),
        ("Chất lượng không phải là một hành động, đó là một thói quen.", "Quality is not an act, it is a habit.", "Aristotle"),
        ("Sự tập trung là nói không với hàng trăm ý tưởng tốt khác.", "Focus is about saying no to a hundred other good ideas.", "Steve Jobs"),
        ("Đừng để sự hoàn hảo trở thành kẻ thù của cái tốt.", "Don't let perfect be the enemy of good.", "Voltaire"),
        ("Dọn dẹp không gian làm việc, dọn dẹp cả tâm trí.", "Clear your workspace, clear your mind.", "WinClean"),
        ("Phòng bệnh hơn chữa bệnh — với máy tính cũng vậy.", "Prevention is better than cure — for computers too.", "WinClean"),
        ("Mỗi file rác dọn đi là một chút tốc độ lấy lại.", "Every piece of junk removed is a bit of speed regained.", "WinClean"),
        ("Kỷ luật nhỏ hôm nay, tự do lớn ngày mai.", "Small discipline today, big freedom tomorrow.", "Jim Rohn"),
        ("Công nghệ tốt nhất là thứ bạn không nhận ra đang tồn tại.", "The best technology is the one you don't notice.", "Mark Weiser"),
        ("Hãy đo hai lần, dọn một lần.", "Measure twice, clean once.", "WinClean"),
        ("Một máy tính sạch là một ngày làm việc nhẹ nhõm.", "A clean computer makes for a lighter work day.", "WinClean"),
        ("Tối ưu không phải đích đến, mà là một thói quen.", "Optimization isn't a destination, it's a habit.", "WinClean"),
        ("Những điều nhỏ nhặt làm nên sự khác biệt lớn.", "Small things make a big difference.", "John Wooden"),
        ("Bạn không thể quản lý những gì bạn không đo lường được.", "You can't manage what you don't measure.", "Peter Drucker"),
        ("Sự rõ ràng đến từ hành động, không phải từ suy nghĩ.", "Clarity comes from engagement, not thought.", "Marie Forleo"),
        ("Hãy để công cụ làm việc nặng, bạn làm việc thông minh.", "Let the tool do the heavy lifting, you do the thinking.", "WinClean"),
    };

    public static string GetRandom(bool vietnamese)
    {
        int index;
        if (Quotes.Length <= 1)
        {
            index = 0;
        }
        else
        {
            do
            {
                index = RandomCompat.Shared.Next(Quotes.Length);
            } while (index == _lastIndex);
        }
        _lastIndex = index;

        var q = Quotes[index];
        string text = vietnamese ? q.Vi : q.En;
        return $"❝{text}❞ — {q.Author}";
    }

    public static string FormatUptime(TimeSpan uptime, bool vietnamese)
    {
        int h = (int)uptime.TotalHours;
        int m = uptime.Minutes;
        return vietnamese ? $"⏱ Máy chạy: {h}g{m:D2}p" : $"⏱ Uptime: {h}h{m:D2}m";
    }
}
