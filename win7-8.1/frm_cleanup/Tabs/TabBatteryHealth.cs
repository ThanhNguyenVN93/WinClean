using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabBatteryHealth
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnRefresh = Button(Strings.T("🔄 Quét lại", "🔄 Rescan"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRefresh);

        var lblStatus = SectionLabel(Strings.T(
            "Mức hao mòn pin = Dung lượng sạc đầy hiện tại / Dung lượng thiết kế gốc. Pin càng dùng lâu, dung lượng sạc đầy càng giảm.",
            "Battery wear = current full-charge capacity / original design capacity. The longer a battery is used, the lower its full-charge capacity gets."));

        var scoreCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 110,
            BorderThickness = 0,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            Padding = new Padding(20, 14, 20, 14),
            Margin = new Padding(0, 0, 0, 10),
        };
        var lblScoreNum = new Label { Dock = DockStyle.Left, Width = 130, Font = Theme.FontScoreNumber, ForeColor = Theme.Primary, Text = "--", TextAlign = ContentAlignment.MiddleCenter };
        var scoreInfoPanel = new Panel { Dock = DockStyle.Fill };
        var lblScoreTitle = new Label { Dock = DockStyle.Top, Height = 26, Font = Theme.FontCardTitle, ForeColor = Theme.TitleText, Text = Strings.T("Độ bền pin", "Battery Health") };
        var lblScoreDesc = new Label { Dock = DockStyle.Fill, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = Strings.T("Đang quét...", "Scanning...") };
        scoreInfoPanel.Controls.Add(lblScoreDesc);
        scoreInfoPanel.Controls.Add(lblScoreTitle);
        scoreCard.Controls.Add(scoreInfoPanel);
        scoreCard.Controls.Add(lblScoreNum);

        var statsRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 92, ColumnCount = 4, RowCount = 1, Padding = new Padding(0, 0, 0, 10) };
        for (int i = 0; i < 4; i++) statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        Guna2Panel MakeTile(out Label lblValue, string caption, bool lastTile)
        {
            var tile = new Guna2Panel
            {
                Dock = DockStyle.Fill,
                BorderThickness = 0,
                BorderRadius = 6,
                FillColor = Theme.MainBg,
                Padding = new Padding(10, 10, 10, 10),
                Margin = lastTile ? new Padding(0, 0, 0, 10) : new Padding(0, 0, 10, 10),
            };
            lblValue = new Label { Dock = DockStyle.Top, Height = 32, Font = new Font(Theme.FontCardTitle.FontFamily, 13f, FontStyle.Bold), ForeColor = Theme.TitleText, Text = "-", AutoEllipsis = true };
            var lblCaption = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = caption, AutoEllipsis = true };
            tile.Controls.Add(lblValue);
            tile.Controls.Add(lblCaption);
            return tile;
        }

        var tileDesign = MakeTile(out var lblDesignValue, Strings.T("Dung lượng thiết kế", "Design Capacity"), false);
        var tileFull = MakeTile(out var lblFullValue, Strings.T("Dung lượng sạc đầy", "Full-Charge Capacity"), false);
        var tileCycles = MakeTile(out var lblCyclesValue, Strings.T("Số chu kỳ sạc", "Cycle Count"), false);
        var tileCharge = MakeTile(out var lblChargeValue, Strings.T("Đang sạc còn", "Current Charge"), true);

        statsRow.Controls.Add(tileDesign, 0, 0);
        statsRow.Controls.Add(tileFull, 1, 0);
        statsRow.Controls.Add(tileCycles, 2, 0);
        statsRow.Controls.Add(tileCharge, 3, 0);

        Color ScoreColor(int score) => score >= 80 ? Theme.Success : score >= 50 ? Theme.Warning : Theme.Danger;

        async void RefreshNow()
        {
            if (root.IsDisposed) return;
            btnRefresh.Enabled = false;
            lblScoreDesc.Text = Strings.T("Đang đọc thông tin pin...", "Reading battery info...");

            var report = await BatteryHealthService.GetReportAsync();
            if (root.IsDisposed) return;

            if (!report.HasBattery)
            {
                lblScoreNum.Text = "—";
                lblScoreNum.ForeColor = Theme.MutedText;
                lblScoreDesc.Text = Strings.T("Máy này không có pin (máy bàn) hoặc driver pin không hỗ trợ đọc dữ liệu.", "This PC has no battery (desktop) or the battery driver doesn't support reading this data.");
                lblDesignValue.Text = lblFullValue.Text = lblCyclesValue.Text = lblChargeValue.Text = "-";
            }
            else if (report.DesignCapacityMwh == 0)
            {
                lblScoreNum.Text = "?";
                lblScoreNum.ForeColor = Theme.MutedText;
                lblScoreDesc.Text = Strings.T("Phát hiện pin nhưng driver không cho đọc dung lượng thiết kế/sạc đầy để tính độ hao mòn.", "Battery detected, but the driver doesn't expose design/full-charge capacity to compute wear.");
                lblDesignValue.Text = lblFullValue.Text = lblCyclesValue.Text = "-";
                lblChargeValue.Text = $"{report.ChargePercent}%";
            }
            else
            {
                lblScoreNum.Text = report.HealthPercent.ToString();
                lblScoreNum.ForeColor = ScoreColor(report.HealthPercent);
                lblScoreDesc.Text = report.HealthPercent >= 80
                    ? Strings.T("Pin còn tốt, hao mòn ở mức bình thường.", "Battery is in good shape, wear is normal.")
                    : report.HealthPercent >= 50
                        ? Strings.T("Pin đã hao mòn đáng kể, thời lượng dùng pin sẽ giảm rõ rệt.", "Battery has worn significantly, battery life will be noticeably shorter.")
                        : Strings.T("Pin hao mòn nặng, nên cân nhắc thay pin mới.", "Battery is heavily worn, consider replacing it.");

                lblDesignValue.Text = $"{report.DesignCapacityMwh / 1000.0:0.0} Wh";
                lblFullValue.Text = $"{report.FullChargeCapacityMwh / 1000.0:0.0} Wh";
                lblFullValue.ForeColor = ScoreColor(report.HealthPercent);
                lblCyclesValue.Text = report.CycleCount > 0 ? report.CycleCount.ToString() : Strings.T("Không rõ", "Unknown");
                lblChargeValue.Text = $"{report.ChargePercent}%";
            }

            AppDataService.WriteLog("BatteryHealth", "Scan", $"health={report.HealthPercent}");
            btnRefresh.Enabled = true;
        }

        btnRefresh.Click += (_, _) => RefreshNow();
        root.VisibleChanged += (_, _) => { if (root.Visible && lblScoreNum.Text == "--") RefreshNow(); };

        root.Controls.Add(statsRow);
        root.Controls.Add(scoreCard);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
