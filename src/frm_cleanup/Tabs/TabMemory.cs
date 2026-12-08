using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabMemory
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnOptimize = Button(Strings.T("🧠 Giải phóng RAM ngay", "🧠 Optimize RAM Now"), ButtonKind.Primary);
        btnOptimize.Size = new Size(190, 38);
        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 48,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.Add(btnOptimize);

        Label StatNum(Color color) => new()
        {
            Text = "0 MB",
            Font = Theme.FontStatNumber,
            ForeColor = color,
            BackColor = Theme.CardBg,
            Dock = DockStyle.Top,
            Height = 32,
            TextAlign = ContentAlignment.MiddleCenter
        };

        Guna2Panel Card(Label num, string label)
        {
            var c = new Guna2Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 8, 0),
                BorderColor = Theme.CardBorder,
                BorderThickness = 1,
                BorderRadius = 7,
                FillColor = Theme.CardBg,
            };
            var lbl = new Label { Text = label, Font = Theme.FontSmall, ForeColor = Theme.MutedText, BackColor = Theme.CardBg, Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.TopCenter };
            StackTop(c, num, lbl);
            return c;
        }

        var lblTotal = StatNum(Theme.Primary);
        var lblUsed = StatNum(Theme.Danger);
        var lblFree = StatNum(Theme.Success);

        var statsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 68,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 4)
        };
        for (int i = 0; i < 3; i++) statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        statsRow.Controls.Add(Card(lblTotal, Strings.T("Tổng RAM", "Total RAM")), 0, 0);
        statsRow.Controls.Add(Card(lblUsed, Strings.T("Đang sử dụng", "In Use")), 1, 0);
        statsRow.Controls.Add(Card(lblFree, Strings.T("Còn trống", "Available")), 2, 0);

        var progressCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 74,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 12, 16, 12),
            Margin = new Padding(0, 0, 0, 10)
        };
        var lblBarTitle = new Label
        {
            Text = Strings.T("Mức sử dụng RAM hiện tại", "Current Memory Load"),
            Font = Theme.FontSmall,
            ForeColor = Theme.TitleText,
            Dock = DockStyle.Top,
            Height = 20
        };
        var progress = new Guna2ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 16,
            BorderRadius = 6,
            FillColor = Theme.MainBg,
            ProgressColor = Theme.Primary,
            ProgressColor2 = Theme.AccentBlue,
            Maximum = 100
        };
        progressCard.Controls.Add(progress);
        progressCard.Controls.Add(lblBarTitle);

        var lblResult = SectionLabel(Strings.T("Bấm Giải phóng RAM ngay để thu hồi bộ nhớ đệm dư thừa.", "Click Optimize RAM Now to trim unused working sets."));

        void RefreshMemory()
        {
            if (root.IsDisposed) return;
            try
            {
                var snap = MemoryOptimizerService.GetMemorySnapshot();
                lblTotal.Text = $"{snap.TotalMb:N0} MB";
                lblUsed.Text = $"{snap.UsedMb:N0} MB ({snap.UsedPercent}%)";
                lblFree.Text = $"{snap.AvailableMb:N0} MB";
                progress.Value = (int)Math.Min(100, snap.UsedPercent);
                lblBarTitle.Text = Strings.T($"Mức sử dụng RAM hiện tại: {snap.UsedPercent}%", $"Current Memory Load: {snap.UsedPercent}%");
            }
            catch { }
        }

        RefreshMemory();

        var timer = new System.Windows.Forms.Timer { Interval = 2000 };
        timer.Tick += (_, _) => { if (root.Visible) RefreshMemory(); };
        root.VisibleChanged += (_, _) => { if (root.Visible) RefreshMemory(); };
        timer.Start();
        root.Disposed += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
        };

        btnOptimize.Click += async (_, _) =>
        {
            btnOptimize.Enabled = false;
            lblResult.Text = Strings.T("Đang tối ưu bộ nhớ RAM...", "Optimizing memory...");
            var (freedMb, trimmed) = await MemoryOptimizerService.OptimizeAsync();
            if (root.IsDisposed) return;
            RefreshMemory();
            AppDataService.WriteLog("Memory", "Optimize", $"Freed {freedMb} MB across {trimmed} processes");
            lblResult.Text = Strings.T(
                $"Đã giải phóng ~{freedMb} MB RAM (tối ưu {trimmed} tiến trình).",
                $"Freed ~{freedMb} MB RAM (trimmed {trimmed} processes).");
            btnOptimize.Enabled = true;
        };

        root.Controls.Add(lblResult);
        root.Controls.Add(progressCard);
        root.Controls.Add(statsRow);
        root.Controls.Add(toolbar);
        return root;
    }
}
