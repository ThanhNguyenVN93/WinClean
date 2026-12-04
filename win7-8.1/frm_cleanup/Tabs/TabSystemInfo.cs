using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabSystemInfo
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Thông tin phần cứng và hệ điều hành máy — CPU, RAM, Mainboard, Ổ đĩa, Màn hình, Mạng.",
                "Hardware and OS information — CPU, RAM, Mainboard, Drives, Display, Network."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 28,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        var btnExport = Button(Strings.T("💾 Xuất báo cáo", "💾 Export Report"), ButtonKind.Primary);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.Add(btnRefresh);
        toolbar.Controls.Add(btnExport);

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        int busySeconds = 0;
        busyTimer.Tick += (_, _) =>
        {
            busySeconds++;
            barBusy.Value = (barBusy.Value + 10) % 100;
            lblBusy.Text = Strings.T($"⏳ Đang xử lý... {busySeconds}s", $"⏳ Working... {busySeconds}s");
        };

        void StartBusy(string message)
        {
            busySeconds = 0;
            lblBusy.Text = message;
            lblBusy.Visible = true;
            barBusy.Value = 0;
            barBusy.Visible = true;
            busyTimer.Start();
        }

        void StopBusy()
        {
            busyTimer.Stop();
            lblBusy.Visible = false;
            barBusy.Visible = false;
        }

        root.Disposed += (_, _) => busyTimer.Dispose();

        var body = new Panel { Dock = DockStyle.Fill };

        var navPanel = new Guna2Panel
        {
            Dock = DockStyle.Left,
            Width = 190,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 8, 0),
        };
        var navList = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        navPanel.Controls.Add(navList);

        var rightPanel = new Panel { Dock = DockStyle.Fill };

        var comboBar = new Panel { Dock = DockStyle.Top, Height = 36, Visible = false, Padding = new Padding(0, 0, 0, 6) };
        var cmbSelector = new Guna2ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbSelector.ItemsAppearance.BackColor = Theme.CardBg;
        cmbSelector.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbSelector.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        comboBar.Controls.Add(cmbSelector);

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
            Font = Theme.FontSmall,
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 35, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Giá trị", "Value"), ReadOnly = true, FillWeight = 65, SortMode = DataGridViewColumnSortMode.NotSortable });

        var procGrid = new DataGridView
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
            Visible = false,
        };
        procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tiến trình", "Process"), ReadOnly = true, FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Bộ nhớ (RAM)", "Memory"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        procGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 50, SortMode = DataGridViewColumnSortMode.NotSortable });

        var summaryPanel = new Panel { Dock = DockStyle.Bottom, Height = 54, Visible = false, Padding = new Padding(0, 8, 0, 0) };
        var lblSummary = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.TitleText };
        var barUsage = ProgressBar(Theme.Primary);
        summaryPanel.Controls.Add(barUsage);
        summaryPanel.Controls.Add(lblSummary);

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        card.Controls.Add(grid);
        card.Controls.Add(procGrid);
        card.Controls.Add(summaryPanel);
        card.Controls.Add(comboBar);

        rightPanel.Controls.Add(card);
        body.Controls.Add(rightPanel);
        body.Controls.Add(navPanel);

        root.Controls.Add(body);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(toolbar);
        root.Controls.Add(lblStatus);

        void SetSummary(long totalMb, long usedMb, long freeMb, string unit)
        {
            summaryPanel.Visible = true;
            int pct = totalMb <= 0 ? 0 : (int)MathCompat.Clamp(usedMb * 100L / totalMb, 0, 100);
            barUsage.Value = pct;
            barUsage.ProgressColor = pct >= 90 ? Theme.Danger : (pct >= 70 ? Theme.Warning : Theme.Primary);
            lblSummary.Text = Strings.T(
                $"Tổng: {totalMb:N0} {unit}   •   Đã dùng: {usedMb:N0} {unit} ({pct}%)   •   Còn trống: {freeMb:N0} {unit}",
                $"Total: {totalMb:N0} {unit}   •   Used: {usedMb:N0} {unit} ({pct}%)   •   Free: {freeMb:N0} {unit}");
        }

        void FillGrid(System.Collections.Generic.List<(string Name, string Value)> rows)
        {
            grid.Visible = true;
            procGrid.Visible = false;
            comboBar.Visible = false;
            summaryPanel.Visible = false;
            grid.Rows.Clear();
            foreach (var r in rows) grid.Rows.Add(r.Name, r.Value);
        }

        int memoryLoadToken = 0;
        async void FillProcesses()
        {
            int myToken = ++memoryLoadToken;
            grid.Visible = false;
            comboBar.Visible = false;
            summaryPanel.Visible = false;
            procGrid.Visible = true;
            procGrid.Rows.Clear();
            StartBusy(Strings.T("⏳ Đang tải danh sách tiến trình...", "⏳ Loading process list..."));

            var list = await System.Threading.Tasks.Task.Run(SystemInfoService.GetProcessList);
            var mem = await System.Threading.Tasks.Task.Run(SystemInfoService.GetMemorySummary);
            if (root.IsDisposed) return;
            if (myToken != memoryLoadToken) return;
            StopBusy();

            procGrid.Rows.Clear();
            foreach (var p in list)
                procGrid.Rows.Add(p.Name, FormatBytes(p.WorkingSet), string.IsNullOrEmpty(p.Path) ? "-" : p.Path);

            var memDict = mem.ToDictionary(r => r.Name, r => r.Value);
            long ParseMb(string s) => long.TryParse(s.Replace(" MB", ""), out long v) ? v : 0;
            if (memDict.Count > 0)
                SetSummary(ParseMb(memDict.GetValueOrDefault("Physical Memory", "0 MB")), ParseMb(memDict.GetValueOrDefault("Used Memory", "0 MB")), ParseMb(memDict.GetValueOrDefault("Free Memory", "0 MB")), "MB");
            lblSummary.Text += Strings.T($"   •   Số tiến trình: {list.Count}", $"   •   Processes: {list.Count}");
        }

        void ShowDrives()
        {
            grid.Visible = true;
            procGrid.Visible = false;
            comboBar.Visible = true;
            cmbSelector.Items.Clear();
            cmbSelector.Items.AddRange(SystemInfoService.GetDriveNames().ToArray());
            cmbSelector.SelectedIndexChanged -= DriveSelected;
            cmbSelector.SelectedIndexChanged -= NetworkSelected;
            cmbSelector.SelectedIndexChanged += DriveSelected;
            if (cmbSelector.Items.Count > 0) cmbSelector.SelectedIndex = 0;
            else summaryPanel.Visible = false;
        }

        void DriveSelected(object? s, EventArgs e)
        {
            if (cmbSelector.SelectedItem is not string sel) return;
            string letter = sel.Split(' ')[0];
            grid.Rows.Clear();
            try
            {
                var info = new System.IO.DriveInfo(letter);
                foreach (var r in SystemInfoService.GetDriveInfo(letter)) grid.Rows.Add(r.Name, r.Value);
                if (info.IsReady)
                {
                    long totalMb = info.TotalSize / (1024 * 1024);
                    long freeMb = info.AvailableFreeSpace / (1024 * 1024);
                    SetSummary(totalMb, totalMb - freeMb, freeMb, "MB");
                }
                else summaryPanel.Visible = false;
            }
            catch
            {
                summaryPanel.Visible = false;
            }
        }

        void ShowNetwork()
        {
            grid.Visible = true;
            procGrid.Visible = false;
            comboBar.Visible = true;
            summaryPanel.Visible = false;
            cmbSelector.Items.Clear();
            cmbSelector.Items.AddRange(SystemInfoService.GetNetworkAdapterNames().ToArray());
            cmbSelector.SelectedIndexChanged -= DriveSelected;
            cmbSelector.SelectedIndexChanged -= NetworkSelected;
            cmbSelector.SelectedIndexChanged += NetworkSelected;
            if (cmbSelector.Items.Count > 0) cmbSelector.SelectedIndex = 0;
            else grid.Rows.Clear();
        }

        void NetworkSelected(object? s, EventArgs e)
        {
            if (cmbSelector.SelectedItem is not string sel) return;
            grid.Rows.Clear();
            foreach (var r in SystemInfoService.GetNetworkAdapterInfo(sel)) grid.Rows.Add(r.Name, r.Value);
        }

        Guna2Button? activeNavBtn = null;
        void SelectNav(Guna2Button btn)
        {
            if (activeNavBtn != null)
            {
                activeNavBtn.FillColor = Theme.BtnBg;
                activeNavBtn.ForeColor = Theme.BtnText;
            }
            btn.FillColor = Theme.Primary;
            btn.ForeColor = Color.White;
            activeNavBtn = btn;
        }

        var categories = new (string Key, string Label, Action Load)[]
        {
            ("overview", Strings.T("🏠 Tổng quan", "🏠 Overview"), () => FillGrid(SystemInfoService.GetOverview())),
            ("os", Strings.T("🪟 Hệ điều hành", "🪟 Operating System"), () => FillGrid(SystemInfoService.GetOperatingSystem())),
            ("devices", Strings.T("🔧 Thiết bị hệ thống", "🔧 System Devices"), () => FillGrid(SystemInfoService.GetSystemDevices())),
            ("memory", Strings.T("🧠 Bộ nhớ", "🧠 Memory"), FillProcesses),
            ("drives", Strings.T("💽 Ổ đĩa", "💽 Drives"), ShowDrives),
            ("display", Strings.T("🖥️ Màn hình", "🖥️ Display"), () => FillGrid(SystemInfoService.GetDisplay())),
            ("network", Strings.T("🌐 Mạng", "🌐 Network"), ShowNetwork),
            ("other", Strings.T("🔌 Thiết bị khác", "🔌 Other Devices"), () => FillGrid(SystemInfoService.GetOtherDevices())),
        };

        Action currentLoad = () => { };

        foreach (var cat in categories)
        {
            var btn = Button(cat.Label);
            btn.Width = 170;
            btn.AutoSize = false;
            btn.Margin = new Padding(0, 0, 0, 4);
            btn.Click += (_, _) =>
            {
                SelectNav(btn);
                currentLoad = cat.Load;
                currentLoad();
            };
            navList.Controls.Add(btn);
            if (cat.Key == "overview")
            {
                SelectNav(btn);
                currentLoad = cat.Load;
                currentLoad();
            }
        }

        btnRefresh.Click += (_, _) => currentLoad();

        btnExport.Click += async (_, _) =>
        {
            var (destRoot, isSingleDrive) = SystemInfoService.GetDefaultReportRoot();
            string warn = isSingleDrive
                ? Strings.T("\n\n⚠️ Máy chỉ có 1 ổ đĩa nên báo cáo nằm cùng ổ với Windows — nếu ổ cứng hỏng sẽ mất luôn. Nên copy file này ra USB/ổ ngoài để an toàn.",
                             "\n\n⚠️ This machine has only one drive, so the report sits on the same drive as Windows — copy it to a USB/external drive for real safety.")
                : "";
            var icon = isSingleDrive ? MessageBoxIcon.Warning : MessageBoxIcon.Question;
            var confirm = MessageBox.Show(
                Strings.T($"Sẽ xuất báo cáo thông tin hệ thống (dạng file .txt dễ đọc) vào:\n{destRoot}{warn}", $"Will export a readable system info report (.txt) to:\n{destRoot}{warn}"),
                "System Information", MessageBoxButtons.YesNo, icon);
            if (confirm != DialogResult.Yes) return;

            btnExport.Enabled = false;
            StartBusy(Strings.T("⏳ Đang xuất báo cáo...", "⏳ Exporting report..."));
            try
            {
                string fileName = $"SystemInfo_{Environment.MachineName}_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                string fullPath = System.IO.Path.Combine(destRoot, fileName);

                await System.Threading.Tasks.Task.Run(() =>
                {
                    System.IO.Directory.CreateDirectory(destRoot);
                    string report = SystemInfoService.BuildFullReport();
                    System.IO.File.WriteAllText(fullPath, report, System.Text.Encoding.UTF8);
                });

                if (root.IsDisposed) return;
                StopBusy();
                AppDataService.WriteLog("SystemInfo", "ExportReport", fullPath);

                var open = MessageBox.Show(
                    Strings.T($"Đã xuất báo cáo:\n{fullPath}\n\nMở thư mục chứa file?", $"Report exported:\n{fullPath}\n\nOpen the containing folder?"),
                    "System Information", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (open == DialogResult.Yes) OpenFolderInExplorer(destRoot);
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi xuất báo cáo: {ex.Message}", $"Error exporting report: {ex.Message}"), "System Information", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnExport.Enabled = true;
                    StopBusy();
                }
            }
        };

        return root;
    }
}
