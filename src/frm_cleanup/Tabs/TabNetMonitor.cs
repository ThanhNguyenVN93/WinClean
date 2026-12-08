using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabNetMonitor
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = SectionLabel(Strings.T(
            "Theo dõi tốc độ mạng theo thời gian thực cho từng adapter (giống tab Network của Task Manager).",
            "Monitor real-time network speed per adapter (similar to Task Manager's Network tab)."));

        Label StatNum(Color color) => new()
        {
            Text = "0 Mbps",
            Font = Theme.FontStatNumber,
            ForeColor = color,
            BackColor = Theme.CardBg,
            Dock = DockStyle.Top,
            Height = 32,
            TextAlign = ContentAlignment.MiddleCenter,
            AutoEllipsis = true,
        };

        Guna2Panel Card(Label num, string label, int rightMargin)
        {
            var c = new Guna2Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, rightMargin, 0),
                BorderThickness = 0,
                BorderRadius = 7,
                FillColor = Theme.CardBg,
            };
            var lbl = new Label { Text = label, Font = Theme.FontSmall, ForeColor = Theme.MutedText, BackColor = Theme.CardBg, Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.TopCenter };
            StackTop(c, num, lbl);
            return c;
        }

        var lblDown = StatNum(Theme.Primary);
        var lblUp = StatNum(Theme.Success);

        var statsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 68,
            ColumnCount = 2,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 4),
        };
        statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        statsRow.Controls.Add(Card(lblDown, Strings.T("↓ Tải xuống (tổng)", "↓ Download (total)"), 8), 0, 0);
        statsRow.Controls.Add(Card(lblUp, Strings.T("↑ Tải lên (tổng)", "↑ Upload (total)"), 0), 1, 0);

        var statsCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 78,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(2),
            Margin = new Padding(0, 0, 0, 10),
        };
        statsCard.Controls.Add(statsRow);

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 34,
            Font = Theme.FontSmall,
        };
        grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Adapter", "Adapter"), ReadOnly = true, FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tốc độ liên kết", "Link Speed"), ReadOnly = true, FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("↓ Hiện tại", "↓ Current"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("↑ Hiện tại", "↑ Current"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tổng đã dùng", "Total Used"), ReadOnly = true, FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(4),
        };
        gridCard.Controls.Add(grid);

        void RefreshNow()
        {
            if (root.IsDisposed) return;
            try
            {
                var samples = NetworkMonitorService.Sample();

                long totalDown = samples.Where(s => s.IsUp).Sum(s => s.DownloadBytesPerSec);
                long totalUp = samples.Where(s => s.IsUp).Sum(s => s.UploadBytesPerSec);
                lblDown.Text = NetworkMonitorService.FormatSpeed(totalDown);
                lblUp.Text = NetworkMonitorService.FormatSpeed(totalUp);

                string selectedName = grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is NetworkAdapterSample sel ? sel.Name : "";
                grid.Rows.Clear();
                foreach (var s in samples)
                {
                    string status = s.IsUp ? Strings.T("Đang hoạt động", "Active") : Strings.T("Không hoạt động", "Inactive");
                    string linkSpeed = s.SpeedBps > 0 ? NetworkMonitorService.FormatSpeed(s.SpeedBps / 8) : "-";
                    int idx = grid.Rows.Add(
                        s.Name,
                        status,
                        linkSpeed,
                        s.IsUp ? NetworkMonitorService.FormatSpeed(s.DownloadBytesPerSec) : "-",
                        s.IsUp ? NetworkMonitorService.FormatSpeed(s.UploadBytesPerSec) : "-",
                        $"↓{UiHelpers.FormatBytes(s.TotalBytesReceived)} / ↑{UiHelpers.FormatBytes(s.TotalBytesSent)}");
                    grid.Rows[idx].Tag = s;
                    grid.Rows[idx].Cells[1].Style.ForeColor = s.IsUp ? Theme.Success : Theme.MutedText;
                    if (s.Name == selectedName) grid.Rows[idx].Selected = true;
                }
            }
            catch { }
        }

        RefreshNow();

        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        timer.Tick += (_, _) => { if (root.Visible) RefreshNow(); };
        root.VisibleChanged += (_, _) => { if (root.Visible) RefreshNow(); };
        timer.Start();
        root.Disposed += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
        };

        root.Controls.Add(gridCard);
        root.Controls.Add(statsCard);
        root.Controls.Add(lblStatus);
        return root;
    }
}
