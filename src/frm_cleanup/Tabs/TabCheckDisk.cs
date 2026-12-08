using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabCheckDisk
{
    public static Action<string>? RequestSelectDrive;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? cts = null;

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Kiểm tra lỗi hệ thống file và bad sector của ổ đĩa — giống chkdsk. Bỏ chọn \"Quét bad sector\" nếu là ổ SSD vì không cần thiết và khá chậm.",
                "Check drives for file system errors and bad sectors — like chkdsk. Leave \"Scan for bad sectors\" unchecked on SSDs since it's unnecessary and slow."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var chkFix = new CheckBox
        {
            Text = Strings.T("Tự động sửa lỗi hệ thống file (/f)", "Automatically fix file system errors (/f)"),
            AutoSize = true,
            Font = Theme.FontBase,
            Margin = new Padding(0, 4, 20, 4),
        };
        var chkBadSectors = new CheckBox
        {
            Text = Strings.T("Quét bad sector (/r, chậm — chủ yếu cho HDD)", "Scan for bad sectors (/r, slow — mainly for HDDs)"),
            AutoSize = true,
            Font = Theme.FontBase,
            Margin = new Padding(0, 4, 20, 4),
        };
        var optionsPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        optionsPanel.Controls.Add(chkFix);
        optionsPanel.Controls.Add(chkBadSectors);

        var btnStart = Button(Strings.T("▶️ Bắt đầu kiểm tra", "▶️ Start Check"), ButtonKind.Primary);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnStart);
        toolbar.Controls.Add(btnStop);

        var grid = new DataGridView
        {
            Dock = DockStyle.Top,
            Height = 150,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 8, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ổ đĩa", "Drive"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhãn", "Label"), ReadOnly = true, FillWeight = 24, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại ổ", "Type"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ổ khởi động", "Boot Drive"), ReadOnly = true, FillWeight = 18, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 158,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 0, 8),
        };
        gridCard.Controls.Add(grid);

        var txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderStyle = BorderStyle.None,
            Font = new System.Drawing.Font("Consolas", 9f),
        };

        var logCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        logCard.Controls.Add(txtLog);

        root.Controls.Add(logCard);
        root.Controls.Add(gridCard);
        root.Controls.Add(toolbar);
        root.Controls.Add(optionsPanel);
        root.Controls.Add(lblStatus);

        void PopulateGrid()
        {
            grid.Rows.Clear();
            foreach (var d in CheckDiskService.GetDrives())
            {
                string typeLabel = d.MediaType switch
                {
                    "SSD" => "SSD",
                    "HDD" => "HDD",
                    _ => Strings.T("Không rõ", "Unknown"),
                };
                int idx = grid.Rows.Add(false, $"{d.Letter}\\", d.Label, typeLabel, d.IsSystemDrive ? Strings.T("Có", "Yes") : Strings.T("Không", "No"), Strings.T("Sẵn sàng", "Ready"));
                grid.Rows[idx].Tag = d;
            }
        }
        PopulateGrid();

        RequestSelectDrive = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            string? driveRoot = System.IO.Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(driveRoot)) return;
            foreach (DataGridViewRow row in grid.Rows)
            {
                bool match = string.Equals(row.Cells[1].Value?.ToString(), driveRoot, StringComparison.OrdinalIgnoreCase);
                row.Cells[0].Value = match;
                if (match) row.Selected = true;
            }
        };

        void AppendLog(string line)
        {
            if (txtLog.IsDisposed) return;
            txtLog.AppendText(line + Environment.NewLine);
        }

        void SetRowStatus(DataGridViewRow row, string status)
        {
            if (grid.IsDisposed) return;
            row.Cells[5].Value = status;
        }

        btnStart.Click += async (_, _) =>
        {
            var rows = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[colCheck.Index].Value is true && r.Tag is CheckDiskDriveInfo)
                .ToList();
            if (rows.Count == 0)
            {
                MessageBox.Show(Strings.T("Vui lòng chọn ít nhất 1 ổ đĩa.", "Please select at least one drive."), "Check Disk", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (chkBadSectors.Checked && rows.Any(r => ((CheckDiskDriveInfo)r.Tag!).MediaType == "SSD"))
            {
                var confirmSsd = MessageBox.Show(
                    Strings.T("Có ổ SSD trong danh sách chọn. Quét bad sector (/r) không cần thiết cho SSD (ổ tự quản lý bad block ở firmware) và sẽ làm hao mòn ổ không cần thiết. Vẫn tiếp tục?",
                               "An SSD is among the selected drives. Scanning for bad sectors (/r) is unnecessary for SSDs (they manage bad blocks in firmware) and adds needless wear. Continue anyway?"),
                    "Check Disk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirmSsd != DialogResult.Yes) return;
            }

            if (chkFix.Checked && rows.Any(r => ((CheckDiskDriveInfo)r.Tag!).IsSystemDrive))
            {
                var confirm = MessageBox.Show(
                    Strings.T("Ổ hệ thống (chứa Windows) đang được dùng nên không thể sửa lỗi ngay — chkdsk sẽ lên lịch kiểm tra vào lần khởi động lại tiếp theo. Tiếp tục?",
                               "The system drive (with Windows) is in use so it can't be fixed right now — chkdsk will schedule a check for the next restart. Continue?"),
                    "Check Disk", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            txtLog.Clear();
            btnStart.Enabled = false;
            btnStop.Enabled = true;
            cts = new CancellationTokenSource();

            foreach (var row in rows)
            {
                if (cts.IsCancellationRequested) break;
                var d = (CheckDiskDriveInfo)row.Tag!;
                SetRowStatus(row, Strings.T("Đang kiểm tra...", "Checking..."));
                AppendLog($"=== chkdsk {d.Letter}\\ ===");

                int exitCode = await Task.Run(() => CheckDiskService.RunCheckDisk(
                    $"{d.Letter}:", chkFix.Checked, chkBadSectors.Checked,
                    line => { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); },
                    cts.Token));

                if (root.IsDisposed) return;

                string resultStatus = exitCode switch
                {
                    0 => Strings.T("Không có lỗi", "No errors"),
                    1 => Strings.T("Đã sửa lỗi", "Errors fixed"),
                    2 => Strings.T("Đã lên lịch kiểm tra lúc khởi động lại", "Scheduled for next restart"),
                    _ => Strings.T($"Có lỗi (mã {exitCode})", $"Error (code {exitCode})"),
                };
                SetRowStatus(row, resultStatus);
                AppendLog($"--- {Strings.T("Kết quả", "Result")}: {resultStatus} ---{Environment.NewLine}");
                AppDataService.WriteLog("CheckDisk", "RunCheckDisk", $"{d.Letter}: fix={chkFix.Checked} badSectors={chkBadSectors.Checked} exitCode={exitCode}");
            }

            if (!root.IsDisposed)
            {
                btnStart.Enabled = true;
                btnStop.Enabled = false;
            }
        };

        btnStop.Click += (_, _) => cts?.Cancel();

        return root;
    }
}
