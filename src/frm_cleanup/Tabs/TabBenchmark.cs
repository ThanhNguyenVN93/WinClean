using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabBenchmark
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        // ---- Hàng trên: RAM hiện tại + top tiến trình ngốn RAM ----
        var lblRamTitle = new Label
        {
            Text = Strings.T("RAM đang dùng", "RAM in use"),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Dock = DockStyle.Top,
            Height = 20,
        };
        var progressRam = new Guna2ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 16,
            BorderRadius = 6,
            FillColor = Theme.MainBg,
            ProgressColor = Theme.Primary,
            ProgressColor2 = Theme.AccentBlue,
            Maximum = 100,
        };
        var ramCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 64,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(16, 10, 16, 10),
            Margin = new Padding(0, 0, 0, 10),
        };
        ramCard.Controls.Add(progressRam);
        ramCard.Controls.Add(lblRamTitle);

        var lblTopRam = new Label
        {
            Text = Strings.T("🏆 Tiến trình đang chiếm nhiều RAM nhất", "🏆 Top RAM-hungry processes"),
            Font = Theme.FontSmall,
            ForeColor = Theme.TitleText,
            Dock = DockStyle.Top,
            Height = 22,
        };

        var gridRam = new DataGridView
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
            Font = Theme.FontSmall,
            Height = 220,
        };
        gridRam.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tiến trình", "Process"), ReadOnly = true, FillWeight = 50 });
        gridRam.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "RAM", ReadOnly = true, FillWeight = 20 });
        gridRam.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "", ReadOnly = true, FillWeight = 30 }); // ghi chú "được bảo vệ"
        gridRam.DataError += (_, e) => e.ThrowException = false;

        var btnCloseProcess = Button(Strings.T("⛔ Đóng tiến trình đã chọn", "⛔ Close Selected"), ButtonKind.Danger, enabled: false);
        var btnRefreshRam = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        var ramToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, AutoSize = false, Padding = new Padding(0, 0, 0, 6) };
        ramToolbar.Controls.AddRange(new Control[] { btnRefreshRam, btnCloseProcess });

        var ramGridCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
            Margin = new Padding(0, 0, 0, 14),
        };
        ramGridCard.Controls.Add(gridRam);

        var ramPanel = new Panel { Dock = DockStyle.Top, Height = 330 };
        ramPanel.Controls.Add(ramGridCard);
        ramPanel.Controls.Add(ramToolbar);
        ramPanel.Controls.Add(lblTopRam);
        ramPanel.Controls.Add(ramCard);

        static string FormatMb(long mb) => mb >= 1024 ? $"{mb / 1024.0:F2} GB" : $"{mb} MB";

        bool refreshingRam = false;

        async void RefreshRam()
        {
            if (root.IsDisposed || refreshingRam) return;
            refreshingRam = true;
            try
            {
                var snap = MemoryOptimizerService.GetMemorySnapshot();
                progressRam.Value = (int)Math.Min(100, snap.UsedPercent);
                lblRamTitle.Text = Strings.T(
                    $"RAM đang dùng: {snap.UsedPercent}%  ({FormatMb((long)snap.UsedMb)} / {FormatMb((long)snap.TotalMb)})",
                    $"RAM in use: {snap.UsedPercent}%  ({FormatMb((long)snap.UsedMb)} / {FormatMb((long)snap.TotalMb)})");

                var top = await System.Threading.Tasks.Task.Run(() => MemoryOptimizerService.GetTopProcessesByMemory(10));
                if (root.IsDisposed) return;

                gridRam.Rows.Clear();
                foreach (var p in top)
                {
                    string note = p.IsProtected ? Strings.T("🔒 Tiến trình hệ thống", "🔒 System process") : "";
                    int idx = gridRam.Rows.Add(p.ProcessName, FormatMb(p.WorkingSetMb), note);
                    gridRam.Rows[idx].Tag = p;
                }
            }
            catch
            {
                // Tránh timer/UI crash nếu truy vấn bộ nhớ tạm thời lỗi (vd: OutOfMemoryException)
            }
            finally
            {
                refreshingRam = false;
            }
        }

        RefreshRam();
        btnRefreshRam.Click += (_, _) => RefreshRam();

        gridRam.SelectionChanged += (_, _) =>
        {
            btnCloseProcess.Enabled = gridRam.SelectedRows.Count > 0
                && gridRam.SelectedRows[0].Tag is ProcessMemoryInfo info
                && !info.IsProtected;
        };

        btnCloseProcess.Click += (_, _) =>
        {
            if (gridRam.SelectedRows.Count == 0 || gridRam.SelectedRows[0].Tag is not ProcessMemoryInfo info || info.IsProtected) return;

            var confirm = MessageBox.Show(
                Strings.T($"Đóng tiến trình \"{info.ProcessName}\"? Dữ liệu chưa lưu trong ứng dụng này sẽ mất.", $"Close \"{info.ProcessName}\"? Unsaved data in this app will be lost."),
                "Benchmark", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            if (FileLockService.TryCloseProcess(info.Pid))
            {
                AppDataService.WriteLog("Benchmark", "CloseProcess", info.ProcessName);
                RefreshRam();
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể đóng tiến trình này.", "Could not close this process."), "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        // ---- Hàng dưới: đo tốc độ đọc/ghi ổ đĩa ----
        var lblDiskTitle = new Label
        {
            Text = Strings.T("⚡ Đo tốc độ ổ đĩa (ước lượng)", "⚡ Disk speed test (estimate)"),
            Font = Theme.FontSmall,
            ForeColor = Theme.TitleText,
            Dock = DockStyle.Top,
            Height = 22,
        };

        var cmbDrive = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 110,
            Height = 32,
            Margin = new Padding(0, 0, 8, 8),
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbDrive.ItemsAppearance.BackColor = Theme.CardBg;
        cmbDrive.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbDrive.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            cmbDrive.Items.Add(drive.Name);
        if (cmbDrive.Items.Count > 0) cmbDrive.SelectedIndex = 0;

        var btnRunBenchmark = Button(Strings.T("▶ Bắt đầu đo", "▶ Run Test"), ButtonKind.Primary);

        var diskToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        diskToolbar.Controls.AddRange(new Control[] { cmbDrive, btnRunBenchmark });

        Label StatNum(Color color) => new()
        {
            Text = "— MB/s",
            Font = Theme.FontStatNumber,
            ForeColor = color,
            BackColor = Theme.CardBg,
            Dock = DockStyle.Top,
            Height = 32,
            TextAlign = ContentAlignment.MiddleCenter,
        };
        Guna2Panel StatCard(Label num, string label)
        {
            var c = new Guna2Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0), BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg };
            var lbl = new Label { Text = label, Font = Theme.FontSmall, ForeColor = Theme.MutedText, BackColor = Theme.CardBg, Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.TopCenter };
            StackTop(c, num, lbl);
            return c;
        }

        var lblWrite = StatNum(Theme.Danger);
        var lblRead = StatNum(Theme.Success);
        var benchRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 68, ColumnCount = 2, RowCount = 1 };
        benchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        benchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        benchRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        benchRow.Controls.Add(StatCard(lblWrite, Strings.T("Tốc độ ghi", "Write Speed")), 0, 0);
        benchRow.Controls.Add(StatCard(lblRead, Strings.T("Tốc độ đọc", "Read Speed")), 1, 0);

        var lblDiskNote = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Ghi/đọc thử 1 file 256MB để ước lượng tốc độ — không phải benchmark chuyên sâu như CrystalDiskMark, chỉ để so sánh tương đối giữa các ổ.",
                "Writes/reads a 256MB test file to estimate speed — not an in-depth benchmark like CrystalDiskMark, just for relative comparison between drives."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 6, 0, 0),
        };

        var diskPanel = new Panel { Dock = DockStyle.Fill };
        diskPanel.Controls.Add(lblDiskNote);
        diskPanel.Controls.Add(benchRow);
        diskPanel.Controls.Add(diskToolbar);
        diskPanel.Controls.Add(lblDiskTitle);

        btnRunBenchmark.Click += async (_, _) =>
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            btnRunBenchmark.Enabled = false;
            lblWrite.Text = "...";
            lblRead.Text = "...";
            try
            {
                var result = await DiskBenchmarkService.RunAsync(drive);
                if (root.IsDisposed) return;
                lblWrite.Text = $"{result.WriteMbPerSec:F0} MB/s";
                lblRead.Text = $"{result.ReadMbPerSec:F0} MB/s";
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi đo tốc độ: {ex.Message}", $"Benchmark error: {ex.Message}"), "Benchmark", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed) btnRunBenchmark.Enabled = true;
            }
        };

        var timer = new System.Windows.Forms.Timer { Interval = 3000 };
        timer.Tick += (_, _) =>
        {
            if (root.Visible) RefreshRam();
        };
        root.VisibleChanged += (_, _) =>
        {
            if (root.Visible) RefreshRam();
        };
        timer.Start();
        root.Disposed += (_, _) => { timer.Stop(); timer.Dispose(); };

        UiHelpers.StackTop(root, ramPanel, diskPanel);
        return root;
    }
}
