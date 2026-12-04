using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabSoftwareHealth
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnRefresh = Button(Strings.T("🔄 Quét lại", "🔄 Rescan"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRefresh);

        var lblStatus = SectionLabel(Strings.T(
            "Tổng hợp tình trạng Windows Update, mục tự khởi động chưa ký số và việc chờ khởi động lại thành một điểm số duy nhất.",
            "Rolls up Windows Update, unsigned autostart entries, and pending-restart status into a single score."));

        // ---- Thẻ điểm tổng (to, nổi bật, không viền - chỉ dùng màu nền để phân tách) ----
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
        var lblScoreTitle = new Label { Dock = DockStyle.Top, Height = 26, Font = Theme.FontCardTitle, ForeColor = Theme.TitleText, Text = Strings.T("Điểm sức khỏe phần mềm", "Software Health Score") };
        var lblScoreDesc = new Label { Dock = DockStyle.Fill, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = Strings.T("Đang quét...", "Scanning...") };
        scoreInfoPanel.Controls.Add(lblScoreDesc);
        scoreInfoPanel.Controls.Add(lblScoreTitle);
        scoreCard.Controls.Add(scoreInfoPanel);
        scoreCard.Controls.Add(lblScoreNum);

        // ---- 3 ô thống kê theo từng hạng mục, chia đều 3 cột co giãn được, không bị tràn/chồng khi thu nhỏ ----
        var statsRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 92, ColumnCount = 3, RowCount = 1, Padding = new Padding(0, 0, 0, 10) };
        for (int i = 0; i < 3; i++) statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        Guna2Panel MakeTile(out Label lblValue, out Label lblCaption, string caption, bool lastTile)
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
            var valueFont = new Font(Theme.FontCardTitle.FontFamily, 14f, FontStyle.Bold);
            root.Disposed += (_, _) => valueFont.Dispose();
            lblValue = new Label { Dock = DockStyle.Top, Height = 32, Font = valueFont, ForeColor = Theme.TitleText, Text = "-", AutoEllipsis = true };
            lblCaption = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = caption, AutoEllipsis = true };
            tile.Controls.Add(lblValue);
            tile.Controls.Add(lblCaption);
            return tile;
        }

        var tileUpdate = MakeTile(out var lblUpdateValue, out _, Strings.T("Windows Update", "Windows Update"), false);
        var tileAutoruns = MakeTile(out var lblAutorunsValue, out _, Strings.T("Tự khởi động chưa ký số", "Unsigned Autostart"), false);
        var tileReboot = MakeTile(out var lblRebootValue, out _, Strings.T("Chờ khởi động lại", "Pending Restart"), true);

        statsRow.Controls.Add(tileUpdate, 0, 0);
        statsRow.Controls.Add(tileAutoruns, 1, 0);
        statsRow.Controls.Add(tileReboot, 2, 0);

        // ---- Biểu đồ xu hướng điểm số theo ngày (tối đa 30 ngày gần nhất) ----
        var lblTrendTitle = SectionLabel(Strings.T("Xu hướng điểm số (30 ngày)", "Score Trend (30 days)"));
        var trendCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 100,
            BorderThickness = 0,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(12, 8, 12, 8),
            Margin = new Padding(0, 0, 0, 10),
        };
        var trendChart = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        trendCard.Controls.Add(trendChart);

        var cachedHistory = SoftwareHealthService.LoadHistory().TakeLast(30).ToList();

        trendChart.Paint += (_, e) =>
        {
            var history = cachedHistory;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int w = trendChart.Width, h = trendChart.Height;
            if (history.Count < 2 || w <= 0 || h <= 0)
            {
                using var b = new SolidBrush(Theme.MutedText);
                g.DrawString(Strings.T("Chưa đủ dữ liệu — quay lại sau vài ngày để xem xu hướng.", "Not enough data yet — check back in a few days to see the trend."), Theme.FontSmall, b, 4, h / 2f - 8);
                return;
            }

            var points = new PointF[history.Count];
            for (int i = 0; i < history.Count; i++)
            {
                float x = history.Count == 1 ? 0 : i * (w - 8f) / (history.Count - 1) + 4;
                float y = h - 4 - (history[i].Score / 100f) * (h - 8);
                points[i] = new PointF(x, y);
            }

            using var pen = new Pen(Theme.Primary, 2f);
            g.DrawLines(pen, points);
            using var dotBrush = new SolidBrush(Theme.Primary);
            foreach (var p in points) g.FillEllipse(dotBrush, p.X - 2.5f, p.Y - 2.5f, 5, 5);
        };

        // ---- Danh sách gợi ý cải thiện ----
        var lblTipsTitle = SectionLabel(Strings.T("Gợi ý cải thiện", "Suggestions"));
        var tipsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
        };
        var tipsCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(10),
        };
        tipsCard.Controls.Add(tipsPanel);

        Color ScoreColor(int score) => score >= 80 ? Theme.Success : score >= 50 ? Theme.Warning : Theme.Danger;

        void RenderTips(System.Collections.Generic.List<string> tips)
        {
            var oldTips = tipsPanel.Controls.Cast<Control>().ToList();
            tipsPanel.Controls.Clear();
            foreach (var c in oldTips) c.Dispose();
            foreach (var tip in tips)
            {
                tipsPanel.Controls.Add(new Label
                {
                    Text = "• " + tip,
                    Font = Theme.FontBase,
                    ForeColor = Theme.TitleText,
                    AutoSize = true,
                    MaximumSize = new Size(tipsPanel.Width > 40 ? tipsPanel.Width - 24 : 500, 0),
                    Margin = new Padding(0, 0, 0, 8),
                });
            }
        }

        bool isRefreshing = false;
        async void RefreshNow()
        {
            if (root.IsDisposed || isRefreshing) return;
            isRefreshing = true;
            btnRefresh.Enabled = false;
            lblScoreDesc.Text = Strings.T("Đang quét Windows Update, Autoruns...", "Scanning Windows Update, Autoruns...");

            try
            {
                var report = await SoftwareHealthService.ComputeAsync();
                if (root.IsDisposed) return;

                lblScoreNum.Text = report.Score.ToString();
                lblScoreNum.ForeColor = ScoreColor(report.Score);
                lblScoreDesc.Text = report.Score >= 80
                    ? Strings.T("Phần mềm hệ thống đang ở trạng thái tốt.", "Your system software is in good shape.")
                    : report.Score >= 50
                        ? Strings.T("Có vài điểm cần lưu ý, xem gợi ý bên dưới.", "A few things need attention — see suggestions below.")
                        : Strings.T("Cần xử lý sớm, xem gợi ý bên dưới.", "Needs attention soon — see suggestions below.");

                lblUpdateValue.Text = report.DaysSinceLastUpdate < 0 ? Strings.T("Không rõ", "Unknown") : Strings.T($"{report.DaysSinceLastUpdate} ngày trước", $"{report.DaysSinceLastUpdate}d ago");
                lblUpdateValue.ForeColor = ScoreColor(report.UpdateScore);

                lblAutorunsValue.Text = $"{report.UnsignedAutorunsCount}/{report.TotalAutorunsCount}";
                lblAutorunsValue.ForeColor = ScoreColor(report.AutorunsScore);

                lblRebootValue.Text = report.PendingReboot ? Strings.T("Có", "Yes") : Strings.T("Không", "No");
                lblRebootValue.ForeColor = ScoreColor(report.RebootScore);

                RenderTips(report.Tips);
                AppDataService.WriteLog("SoftwareHealth", "Scan", $"score={report.Score}");
                cachedHistory = SoftwareHealthService.LoadHistory().TakeLast(30).ToList();
                trendChart.Invalidate();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblScoreDesc.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}");
            }
            finally
            {
                isRefreshing = false;
                if (!root.IsDisposed) btnRefresh.Enabled = true;
            }
        }

        btnRefresh.Click += (_, _) => RefreshNow();
        root.VisibleChanged += (_, _) => { if (root.Visible && lblScoreNum.Text == "--") RefreshNow(); };

        root.Controls.Add(tipsCard);
        root.Controls.Add(lblTipsTitle);
        root.Controls.Add(trendCard);
        root.Controls.Add(lblTrendTitle);
        root.Controls.Add(statsRow);
        root.Controls.Add(scoreCard);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
