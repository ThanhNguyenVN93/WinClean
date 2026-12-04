using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabOptimizerOverview
{
    private static readonly (string Icon, string TabKey, string Title, string Desc)[] Items =
    {
        ("🚀", "startup", Strings.T("Khởi động cùng Win", "Startup Manager"), Strings.T("Quản lý ứng dụng tự chạy khi mở Windows, kèm mức ảnh hưởng", "Manage startup apps, with impact rating")),
        ("🖱️", "contextmenu", Strings.T("Menu chuột phải", "Context Menu Cleaner"), Strings.T("Dọn các mục rác trong menu chuột phải do phần mềm cũ để lại", "Clean up leftover right-click menu entries")),
        ("🎮", "gamemode", Strings.T("Game/Hiệu năng", "Game/Performance Mode"), Strings.T("Chuyển nhanh giữa Power Plan Hiệu năng cao và Cân bằng", "Switch between High Performance and Balanced power plans")),
        ("🧠", "memory", Strings.T("Tối ưu RAM", "Memory Optimizer"), Strings.T("Giải phóng bộ nhớ đệm RAM đang dư thừa", "Free unused RAM working sets")),
        ("🔗", "tools", Strings.T("Sửa Shortcut lỗi", "Shortcut Fixer"), Strings.T("Quét và xóa các shortcut bị hỏng trên Desktop / Start Menu", "Scan and remove broken shortcuts")),
        ("🌐", "network", Strings.T("Tối ưu Mạng", "Network Optimizer"), Strings.T("Làm mới DNS, reset Winsock/TCP-IP, đổi DNS nhanh", "Flush DNS, reset Winsock/TCP-IP, switch DNS")),
        ("🛠️", "services", Strings.T("Tối ưu Dịch vụ", "Service Optimizer"), Strings.T("Quản lý và tắt các Windows Service không cần thiết", "Manage and disable unnecessary Windows Services")),
        ("⏱️", "boottime", Strings.T("Phân tích khởi động", "Boot Time Analyzer"), Strings.T("Phân tích xu hướng thời gian khởi động Windows", "Analyze Windows boot time trends")),
        ("📅", "scheduledtasks", Strings.T("Lịch tác vụ", "Task Scheduler"), Strings.T("Quản lý và tắt các tác vụ lên lịch không cần thiết", "Manage and disable unnecessary scheduled tasks")),
    };

    public static Panel Build(Action<string> navigate)
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblInfo = SectionLabel(Strings.T(
            "Chọn một công cụ tối ưu bên dưới, hoặc dùng thanh điều hướng bên trái.",
            "Pick an optimization tool below, or use the sidebar."));

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Theme.MainBg,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        for (int i = 0; i < Items.Length; i++)
        {
            var item = Items[i];
            var card = BuildCard(item.Icon, item.Title, item.Desc, () => navigate(item.TabKey));
            grid.Controls.Add(card, i % 2, i / 2);
            if (i % 2 == 0) grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        UiHelpers.StackTop(root, lblInfo, grid);
        return root;
    }

    private static Guna2Panel BuildCard(string icon, string title, string desc, Action onClick)
    {
        var card = new Guna2Panel
        {
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            Margin = new Padding(0, 0, 12, 12),
            Padding = new Padding(16),
            Size = new Size(320, 86),
            Cursor = Cursors.Hand,
        };

        var lblIcon = new Label
        {
            Text = icon,
            Font = Theme.FontEmojiLarge,
            AutoSize = true,
            Location = new Point(16, 16),
            BackColor = Color.Transparent,
        };
        var lblTitle = new Label
        {
            Text = title,
            Font = Theme.FontCardTitle,
            ForeColor = Theme.TitleText,
            AutoSize = true,
            Location = new Point(54, 10),
            BackColor = Color.Transparent,
        };
        var lblDesc = new Label
        {
            Text = desc,
            Font = Theme.FontSmall,
            ForeColor = Theme.DescText,
            AutoSize = false,
            Size = new Size(250, 36),
            Location = new Point(54, 32),
            BackColor = Color.Transparent,
        };

        card.Controls.Add(lblIcon);
        card.Controls.Add(lblTitle);
        card.Controls.Add(lblDesc);

        void ClickHandler(object? _, EventArgs __) => onClick();
        card.Click += ClickHandler;
        lblIcon.Click += ClickHandler;
        lblTitle.Click += ClickHandler;
        lblDesc.Click += ClickHandler;

        void SetHover(bool hover)
        {
            card.FillColor = hover ? Theme.NavHoverBg : Theme.CardBg;
        }
        card.MouseEnter += (_, _) => SetHover(true);
        card.MouseLeave += (_, _) => SetHover(false);
        lblIcon.MouseEnter += (_, _) => SetHover(true);
        lblTitle.MouseEnter += (_, _) => SetHover(true);
        lblDesc.MouseEnter += (_, _) => SetHover(true);

        return card;
    }
}
