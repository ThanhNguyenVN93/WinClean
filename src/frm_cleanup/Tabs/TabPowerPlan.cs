using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabPowerPlan
{
    private static readonly (string Guid, string Icon, string ViName, string EnName, string ViDesc, string EnDesc)[] Known =
    {
        (PerformanceModeService.PowerSaverGuid, "🔋",
            "Tiết kiệm pin", "Power Saver",
            "Giảm hiệu năng CPU/màn hình để kéo dài thời lượng pin — hợp khi dùng laptop rời nguồn lâu.",
            "Lowers CPU/display performance to extend battery life — best for long unplugged laptop use."),
        ("381b4222-f694-41f0-9685-ff5bb260df2e", "⚖️",
            "Cân bằng", "Balanced",
            "Tự điều chỉnh hiệu năng theo nhu cầu thực tế — lựa chọn mặc định phù hợp cho hầu hết công việc hàng ngày.",
            "Automatically balances performance with power use — the right default for most everyday work."),
        ("8c5e7fce-e8bf-4a96-9799-21f47afe3af3", "🚀",
            "Hiệu năng cao", "High Performance",
            "Luôn chạy CPU ở xung tối đa — hợp khi chơi game, render, hoặc làm việc nặng cần hiệu năng tối đa.",
            "Keeps the CPU at maximum clock at all times — best for gaming, rendering, or heavy workloads."),
    };

    private const int CardWidth = 270;
    private const int CardHeight = 240;

    public static Panel Build(Action<string> navigate)
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = SectionLabel(Strings.T(
            "So sánh và chuyển nhanh giữa mọi Power Plan có trên máy. Plan đang bật được tô sáng.",
            "Compare and quickly switch between every power plan on this PC. The active plan is highlighted."));

        var cardsFlow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            WrapContents = true,
            FlowDirection = FlowDirection.LeftToRight,
        };

        Guna2Panel BuildBaseCard(string icon, string title, string desc, out Label badge, out Guna2Button btn)
        {
            var card = new Guna2Panel
            {
                Size = new Size(CardWidth, CardHeight),
                BorderThickness = 0,
                BorderRadius = 8,
                FillColor = Theme.CardBg,
                Padding = new Padding(16, 14, 16, 14),
                Margin = new Padding(0, 0, 12, 12),
            };

            var lblIcon = new Label { Dock = DockStyle.Top, Height = 34, Font = Theme.FontEmojiLarge, Text = icon, TextAlign = ContentAlignment.MiddleLeft };
            var lblTitle = new Label { Dock = DockStyle.Top, Height = 26, Font = Theme.FontCardTitle, ForeColor = Theme.TitleText, Text = title, AutoEllipsis = true };
            var lblDesc = new Label { Dock = DockStyle.Top, Height = 78, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = desc, AutoEllipsis = true };
            badge = new Label { Dock = DockStyle.Top, Height = 22, Font = Theme.FontSmall, ForeColor = Theme.Success, Text = "", TextAlign = ContentAlignment.MiddleLeft };
            btn = Button(Strings.T("Kích hoạt", "Activate"), ButtonKind.Primary);
            btn.Dock = DockStyle.Bottom;
            btn.Margin = new Padding(0, 8, 0, 0);

            card.Controls.Add(btn);
            card.Controls.Add(badge);
            card.Controls.Add(lblDesc);
            card.Controls.Add(lblTitle);
            card.Controls.Add(lblIcon);
            return card;
        }

        // ---- Thẻ liên kết sang Game/Performance Mode - cũng chuyển Power Plan nhưng tự động theo game ----
        var gameModeCard = BuildBaseCard(
            "🎮",
            Strings.T("Game / Hiệu năng", "Game / Performance Mode"),
            Strings.T("Tự chuyển sang Hiệu năng cao khi phát hiện game toàn màn hình, tự trả về Cân bằng khi thoát game. Bấm để mở tab riêng.",
                      "Auto-switches to High Performance when a fullscreen game is detected, and back to Balanced on exit. Click to open its own tab."),
            out var gameModeBadge, out var btnGameMode);
        btnGameMode.Text = Strings.T("Mở tab Game Mode", "Open Game Mode tab");
        btnGameMode.Click += (_, _) => navigate("gamemode");
        gameModeBadge.Text = "";

        bool isRefreshing = false;
        async void RefreshNow()
        {
            if (root.IsDisposed || isRefreshing) return;
            isRefreshing = true;
            try
            {
                var plans = await PerformanceModeService.GetAllPlansAsync();
                if (root.IsDisposed) return;

                var oldCards = cardsFlow.Controls.Cast<Control>().Where(c => c != gameModeCard).ToList();
                cardsFlow.Controls.Clear();
                foreach (var c in oldCards) c.Dispose();
                cardsFlow.Controls.Add(gameModeCard);

            foreach (var (guid, icon, viName, enName, viDesc, enDesc) in Known)
            {
                var match = plans.FirstOrDefault(p => p.Guid.Equals(guid, StringComparison.OrdinalIgnoreCase));
                bool isActive = match?.IsActive == true;
                var card = BuildBaseCard(icon, Strings.T(viName, enName), Strings.T(viDesc, enDesc), out var badge, out var btn);
                card.FillColor = isActive ? Theme.NavActiveBg : Theme.CardBg;
                badge.Text = isActive ? Strings.T("✅ Đang dùng", "✅ Currently active") : "";
                btn.Enabled = !isActive;
                btn.Text = isActive ? Strings.T("Đang dùng", "Active") : Strings.T("Kích hoạt", "Activate");
                string capturedGuid = guid;
                btn.Click += async (_, _) =>
                {
                    btn.Enabled = false;
                    bool ok = await PerformanceModeService.SetActiveSchemeAsync(capturedGuid);
                    if (root.IsDisposed) return;
                    if (ok)
                    {
                        AppDataService.WriteLog("PowerPlan", "Switch", capturedGuid);
                        RefreshNow();
                    }
                    else
                    {
                        MessageBox.Show(
                            Strings.T("Không thể chuyển Power Plan (có thể cần quyền Admin).", "Could not switch power plan (Administrator privileges may be required)."),
                            "Power Plan Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        btn.Enabled = true;
                    }
                };
                cardsFlow.Controls.Add(card);
            }

            // ---- Mọi plan khác (OEM) hiện ra dạng thẻ y hệt, không chỉ liệt kê text ----
            var others = plans.Where(p => !Known.Any(k => k.Guid.Equals(p.Guid, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var other in others)
            {
                var card = BuildBaseCard(
                    "🔧",
                    other.Name,
                    Strings.T("Power Plan riêng của nhà sản xuất máy (OEM) hoặc do phần mềm khác tạo ra.", "A manufacturer (OEM) or third-party power plan."),
                    out var badge, out var btn);
                card.FillColor = other.IsActive ? Theme.NavActiveBg : Theme.CardBg;
                badge.Text = other.IsActive ? Strings.T("✅ Đang dùng", "✅ Currently active") : "";
                btn.Enabled = !other.IsActive;
                btn.Text = other.IsActive ? Strings.T("Đang dùng", "Active") : Strings.T("Kích hoạt", "Activate");
                string capturedGuid = other.Guid;
                btn.Click += async (_, _) =>
                {
                    btn.Enabled = false;
                    bool ok = await PerformanceModeService.SetActiveSchemeAsync(capturedGuid);
                    if (root.IsDisposed) return;
                    if (ok)
                    {
                        AppDataService.WriteLog("PowerPlan", "Switch", capturedGuid);
                        RefreshNow();
                    }
                    else
                    {
                        MessageBox.Show(
                            Strings.T("Không thể chuyển Power Plan (có thể cần quyền Admin).", "Could not switch power plan (Administrator privileges may be required)."),
                            "Power Plan Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        btn.Enabled = true;
                    }
                };
                cardsFlow.Controls.Add(card);
            }
            }
            finally
            {
                isRefreshing = false;
            }
        }

        RefreshNow();
        root.VisibleChanged += (_, _) => { if (root.Visible) RefreshNow(); };

        root.Controls.Add(cardsFlow);
        root.Controls.Add(lblStatus);
        return root;
    }
}
