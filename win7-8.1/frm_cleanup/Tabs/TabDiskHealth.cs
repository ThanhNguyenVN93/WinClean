using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabDiskHealth
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Xem tình trạng sức khỏe ổ đĩa (nhiệt độ, độ hao mòn SSD, số giờ hoạt động, lỗi đọc/ghi) qua Windows Storage Management. Một số ổ NVMe chạy sau Intel VMD/RST (RAID) có thể không đọc được đầy đủ dữ liệu — hãy thử tùy chọn nâng cao bên dưới.",
                "View disk health (temperature, SSD wear, power-on hours, read/write errors) via Windows Storage Management. Some NVMe drives behind Intel VMD/RST (RAID) may not report full data — try the advanced option below."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 50,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var chkAdvanced = new CheckBox
        {
            Text = Strings.T("Nâng cao: thử đọc trực tiếp NVMe Health Log khi WMI thiếu dữ liệu (có thể không bypass được Intel VMD/RST)",
                              "Advanced: try reading the NVMe Health Log directly when WMI data is missing (may not bypass Intel VMD/RST)"),
            AutoSize = true,
            Font = Theme.FontBase,
            Margin = new Padding(0, 4, 20, 8),
        };
        var advancedPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        advancedPanel.Controls.Add(chkAdvanced);

        var btnRefresh = Button(Strings.T("↻ Quét lại", "↻ Rescan"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRefresh);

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
            ReadOnly = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 40,
            Font = Theme.FontSmall,
        };
        grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
        grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ổ đĩa", "Drive"), FillWeight = 46, MinimumWidth = 180, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Kết nối", "Bus"), FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tình trạng", "Health"), FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhiệt độ", "Temp"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Hao mòn", "Wear"), FillWeight = 10, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Giờ hoạt động", "Power-On"), FillWeight = 16, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Lỗi đọc/ghi", "R/W Errors"), FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nguồn dữ liệu", "Source"), FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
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

        // --- Panel chi tiết ổ đĩa đang chọn (tách riêng khỏi bảng, hiện bên dưới) ---
        var detailPanel = new Guna2Panel
        {
            Dock = DockStyle.Bottom,
            Height = 220,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16),
            Margin = new Padding(0, 10, 0, 0),
        };

        var lblDetailPlaceholder = new Label
        {
            Dock = DockStyle.Fill,
            Text = Strings.T("Chọn một ổ đĩa ở bảng trên để xem chi tiết.", "Select a drive in the table above to see details."),
            Font = Theme.FontBase,
            ForeColor = Theme.MutedText,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        detailPanel.Controls.Add(lblDetailPlaceholder);

        var lblDetailTitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 26,
            Font = Theme.FontCardTitle,
            ForeColor = Theme.TitleText,
            AutoEllipsis = true,
        };
        var lblDetailSubtitle = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Padding = new Padding(0, 0, 0, 10),
            AutoEllipsis = true,
        };

        // TableLayoutPanel với 5 cột tỉ lệ % bằng nhau - co giãn theo chiều rộng thay vì FlowLayoutPanel
        // chiều rộng cố định (vốn gây đè/cắt chữ khi thu nhỏ cửa sổ).
        var statsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            CellBorderStyle = TableLayoutPanelCellBorderStyle.None,
        };
        for (int i = 0; i < 5; i++) statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        Guna2Panel MakeStatTile(out Label lblValue, out Label lblCaption, string caption)
        {
            var tile = new Guna2Panel
            {
                Dock = DockStyle.Fill,
                BorderThickness = 0,
                BorderRadius = 6,
                FillColor = Theme.MainBg,
                Padding = new Padding(10, 10, 10, 10),
                Margin = new Padding(0, 0, 10, 10),
            };
            lblValue = new Label { Dock = DockStyle.Top, Height = 36, Font = new Font(Theme.FontCardTitle.FontFamily, 16f, System.Drawing.FontStyle.Bold), ForeColor = Theme.TitleText, Text = "-", AutoEllipsis = true };
            lblCaption = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Text = caption, AutoEllipsis = true };
            tile.Controls.Add(lblValue);
            tile.Controls.Add(lblCaption);
            return tile;
        }

        var tileHealth = MakeStatTile(out var lblHealthValue, out _, Strings.T("Tình trạng", "Health"));
        var tileTemp = MakeStatTile(out var lblTempValue, out _, Strings.T("Nhiệt độ", "Temperature"));
        var tileWear = MakeStatTile(out var lblWearValue, out _, Strings.T("Độ hao mòn", "Wear"));
        var tilePoh = MakeStatTile(out var lblPohValue, out _, Strings.T("Giờ hoạt động", "Power-On Hours"));
        var tileErrors = MakeStatTile(out var lblErrorsValue, out _, Strings.T("Lỗi đọc/ghi", "R/W Errors"));
        tileErrors.Margin = new Padding(0, 0, 0, 10);

        var wearBar = ProgressBar(Theme.Primary, 0);
        wearBar.Height = 5;
        wearBar.Dock = DockStyle.Bottom;
        tileWear.Controls.Add(wearBar);

        statsRow.Controls.Add(tileHealth, 0, 0);
        statsRow.Controls.Add(tileTemp, 1, 0);
        statsRow.Controls.Add(tileWear, 2, 0);
        statsRow.Controls.Add(tilePoh, 3, 0);
        statsRow.Controls.Add(tileErrors, 4, 0);

        var detailBody = new Panel { Dock = DockStyle.Fill, Visible = false };
        detailBody.Controls.Add(statsRow);
        detailBody.Controls.Add(lblDetailSubtitle);
        detailBody.Controls.Add(lblDetailTitle);
        detailPanel.Controls.Add(detailBody);

        void ShowDiskDetail(DiskHealthItem? d)
        {
            if (d == null)
            {
                detailBody.Visible = false;
                lblDetailPlaceholder.Visible = true;
                return;
            }

            lblDetailPlaceholder.Visible = false;
            detailBody.Visible = true;

            lblDetailTitle.Text = string.IsNullOrWhiteSpace(d.FriendlyName) ? $"Disk {d.Index}" : d.FriendlyName;
            lblDetailSubtitle.Text = $"{d.MediaType} · {d.BusType} · {UiHelpers.FormatBytes(d.SizeBytes)}" +
                (string.IsNullOrWhiteSpace(d.SerialNumber) ? "" : $" · S/N {d.SerialNumber}");

            lblHealthValue.Text = d.Status switch
            {
                DiskHealthStatus.Healthy => Strings.T("Tốt", "Healthy"),
                DiskHealthStatus.Warning => Strings.T("Cảnh báo", "Warning"),
                DiskHealthStatus.Unhealthy => Strings.T("Nguy hiểm", "Unhealthy"),
                _ => Strings.T("Không rõ", "Unknown"),
            };
            lblHealthValue.ForeColor = d.Status switch
            {
                DiskHealthStatus.Healthy => Color.LimeGreen,
                DiskHealthStatus.Warning => Color.Orange,
                DiskHealthStatus.Unhealthy => Color.OrangeRed,
                _ => Theme.MutedText,
            };

            lblTempValue.Text = d.TemperatureC is { } t ? $"{t}°C" : "-";
            lblTempValue.ForeColor = d.TemperatureC is { } tc && tc >= 65 ? Color.OrangeRed : Theme.TitleText;

            lblWearValue.Text = d.WearPercentUsed is { } w ? $"{w}%" : "-";
            wearBar.Value = d.WearPercentUsed is { } wv ? MathCompat.Clamp((int)wv, 0, 100) : 0;
            wearBar.ProgressColor = d.WearPercentUsed is { } wv2 && wv2 >= 80 ? Color.OrangeRed : Theme.Primary;
            wearBar.ProgressColor2 = wearBar.ProgressColor;

            lblPohValue.Text = d.PowerOnHours is { } p ? p.ToString("N0") : "-";
            lblErrorsValue.Text = (d.ReadErrorsUncorrected is { } re && d.WriteErrorsUncorrected is { } we) ? $"{re} / {we}" : "-";
        }

        grid.SelectionChanged += (_, _) =>
        {
            var row = grid.SelectedRows.Cast<DataGridViewRow>().FirstOrDefault();
            ShowDiskDetail(row?.Tag as DiskHealthItem);
        };

        root.Controls.Add(gridCard);
        root.Controls.Add(detailPanel);
        root.Controls.Add(toolbar);
        root.Controls.Add(advancedPanel);
        root.Controls.Add(lblStatus);

        async void RefreshList()
        {
            BusyIndicator.Show();
            btnRefresh.Enabled = false;
            chkAdvanced.Enabled = false;
            try
            {
                grid.Rows.Clear();
                ShowDiskDetail(null);
                var disks = await DiskHealthService.GetDisksAsync(chkAdvanced.Checked);
                if (root.IsDisposed) return;

                if (disks.Count == 0)
                {
                    grid.Rows.Add(Strings.T("(Không đọc được dữ liệu ổ đĩa)", "(Could not read disk data)"), "", "", "", "", "", "", "", "");
                }

                foreach (var d in disks)
                {
                    string healthText = d.Status switch
                    {
                        DiskHealthStatus.Healthy => Strings.T("Tốt", "Healthy"),
                        DiskHealthStatus.Warning => Strings.T("Cảnh báo", "Warning"),
                        DiskHealthStatus.Unhealthy => Strings.T("Nguy hiểm", "Unhealthy"),
                        _ => Strings.T("Không rõ", "Unknown"),
                    };
                    string tempText = d.TemperatureC is { } t ? $"{t}°C" : "-";
                    string wearText = d.WearPercentUsed is { } w ? $"{w}%" : "-";
                    string pohText = d.PowerOnHours is { } p ? p.ToString("N0") : "-";
                    string errText = (d.ReadErrorsUncorrected is { } re && d.WriteErrorsUncorrected is { } we)
                        ? $"{re}/{we}" : "-";

                    string driveName = string.IsNullOrWhiteSpace(d.FriendlyName) ? $"Disk {d.Index}" : d.FriendlyName;
                    int idx = grid.Rows.Add(
                        driveName,
                        d.MediaType, d.BusType, UiHelpers.FormatBytes(d.SizeBytes),
                        healthText, tempText, wearText, pohText, errText,
                        string.IsNullOrWhiteSpace(d.Source) ? "-" : d.Source);

                    var row = grid.Rows[idx];
                    row.Tag = d;
                    row.Cells[0].ToolTipText = driveName;
                    row.Cells[4].Style.ForeColor = d.Status switch
                    {
                        DiskHealthStatus.Healthy => System.Drawing.Color.LimeGreen,
                        DiskHealthStatus.Warning => System.Drawing.Color.Orange,
                        DiskHealthStatus.Unhealthy => System.Drawing.Color.OrangeRed,
                        _ => Theme.MutedText,
                    };
                }

                AppDataService.WriteLog("DiskHealth", "Scan", $"Đã quét {disks.Count} ổ đĩa, advanced={chkAdvanced.Checked}");
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnRefresh.Enabled = true;
                    chkAdvanced.Enabled = true;
                }
                BusyIndicator.Hide();
            }
        }

        btnRefresh.Click += (_, _) => RefreshList();
        chkAdvanced.CheckedChanged += (_, _) => RefreshList();

        RefreshList();

        return root;
    }
}
