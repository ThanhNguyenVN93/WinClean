using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabBootTime
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var records = new List<BootRecord>();

        var btnRefresh = Button(Strings.T("↻ Làm mới", "↻ Refresh"), ButtonKind.Primary);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.Add(btnRefresh);

        var lblStatus = SectionLabel(Strings.T(
            "Phân tích xu hướng thời gian khởi động Windows từ Event Log.",
            "Analyze Windows boot time trends from the Event Log."));

        Label StatNum(Color color) => new()
        {
            Text = "--",
            Font = Theme.FontStatNumber,
            ForeColor = color,
            BackColor = Theme.CardBg,
            Dock = DockStyle.Top,
            Height = 32,
            TextAlign = ContentAlignment.MiddleCenter
        };

        Guna2Panel StatCard(Label num, string label)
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

        var lblAvg = StatNum(Theme.Primary);
        var lblBest = StatNum(Theme.Success);
        var lblWorst = StatNum(Theme.Danger);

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
        statsRow.Controls.Add(StatCard(lblAvg, Strings.T("Trung bình", "Average")), 0, 0);
        statsRow.Controls.Add(StatCard(lblBest, Strings.T("Nhanh nhất", "Fastest")), 1, 0);
        statsRow.Controls.Add(StatCard(lblWorst, Strings.T("Chậm nhất", "Slowest")), 2, 0);

        var chartCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 180,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(12),
            Margin = new Padding(0, 0, 0, 10),
        };
        var chartTitle = new Label
        {
            Text = Strings.T("Xu hướng thời gian boot (giây) — cũ → mới", "Boot time trend (seconds) — old → new"),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Dock = DockStyle.Top,
            Height = 18,
        };
        var chartPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.CardBg };
        chartPanel.Paint += (_, e) => DrawChart(e.Graphics, chartPanel.ClientRectangle, records);
        StackTop(chartCard, chartTitle, chartPanel);

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Thời điểm boot", "Boot Time"), ReadOnly = true, FillWeight = 30 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tổng thời gian", "Total"), ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Main Path", "Main Path"), ReadOnly = true, FillWeight = 25 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Post-boot", "Post-boot"), ReadOnly = true, FillWeight = 25 });

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6)
        };
        gridCard.Controls.Add(grid);

        async void RefreshData()
        {
            btnRefresh.Enabled = false;
            lblStatus.Text = Strings.T("Đang đọc Event Log...", "Reading Event Log...");

            try
            {
                var (available, data, error) = await BootTimeAnalyzerService.GetBootHistoryAsync();
                if (root.IsDisposed) return;

                if (!available)
                {
                    lblStatus.Text = error;
                    return;
                }

                records = data;
                records.Reverse(); // oldest -> newest for chart
                chartPanel.Invalidate();

                grid.Rows.Clear();
                foreach (var r in Enumerable.Reverse(records)) // newest first in table
                {
                    grid.Rows.Add(
                        r.BootTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                        $"{r.TotalBootSeconds:F1}s",
                        $"{r.MainPathSeconds:F1}s",
                        $"{r.BootPostBootSeconds:F1}s");
                }

                var (avg, best, worst) = BootTimeAnalyzerService.Summarize(records);
                lblAvg.Text = $"{avg:F1}s";
                lblBest.Text = $"{best:F1}s";
                lblWorst.Text = $"{worst:F1}s";

                lblStatus.Text = records.Count > 0
                    ? Strings.T($"Tìm thấy {records.Count} lần khởi động gần nhất.", $"Found {records.Count} recent boot records.")
                    : Strings.T("Chưa có dữ liệu boot nào được ghi lại.", "No boot records found yet.");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi đọc Event Log: {ex.Message}", $"Event Log error: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) btnRefresh.Enabled = true;
            }
        }

        btnRefresh.Click += (_, _) => RefreshData();
        RefreshData();

        root.Controls.Add(gridCard);
        root.Controls.Add(chartCard);
        root.Controls.Add(statsRow);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }

    private static void DrawChart(Graphics g, Rectangle bounds, List<BootRecord> records)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (records.Count == 0)
        {
            using var mutedBrush = new SolidBrush(Theme.MutedText);
            var text = Strings.T("Chưa có dữ liệu để vẽ biểu đồ.", "No data to chart yet.");
            var size = g.MeasureString(text, Theme.FontSmall);
            g.DrawString(text, Theme.FontSmall, mutedBrush, bounds.Width / 2f - size.Width / 2f, bounds.Height / 2f - size.Height / 2f);
            return;
        }

        const int padding = 8;
        var plot = new RectangleF(padding, padding, bounds.Width - padding * 2, bounds.Height - padding * 2);
        if (plot.Width <= 0 || plot.Height <= 0) return;

        float max = Math.Max(5f, records.Max(r => (float)r.TotalBootSeconds)) * 1.15f;

        float slotWidth = plot.Width / records.Count;
        float barWidth = Math.Min(28f, slotWidth * 0.6f);

        using var barBrush = new SolidBrush(Theme.Primary);
        using var labelBrush = new SolidBrush(Theme.MutedText);
        using var pen = new Pen(Theme.CardBorder);

        g.DrawLine(pen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);

        for (int i = 0; i < records.Count; i++)
        {
            float value = (float)records[i].TotalBootSeconds;
            float barHeight = plot.Height * (value / max);
            float x = plot.Left + i * slotWidth + (slotWidth - barWidth) / 2f;
            float y = plot.Bottom - barHeight;

            var color = value > max / 1.15f * 0.75f ? Theme.Danger : value > max / 1.15f * 0.45f ? Theme.Warning : Theme.Success;
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, x, y, barWidth, barHeight);

            string label = $"{value:F0}s";
            var labelSize = g.MeasureString(label, Theme.FontSmall);
            g.DrawString(label, Theme.FontSmall, labelBrush, x + barWidth / 2f - labelSize.Width / 2f, y - labelSize.Height - 2);
        }
    }
}
