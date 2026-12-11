using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabUninstaller
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var apps = new List<InstalledAppInfo>();

        var txtSearch = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Tìm theo tên ứng dụng...", "Search by app name..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var cmbTypeFilter = new Guna2ComboBox
        {
            Dock = DockStyle.Right,
            Width = 190,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
            ForeColor = Theme.TitleText,
            Font = Theme.FontSmall,
        };
        cmbTypeFilter.Items.AddRange(new object[]
        {
            Strings.T("Tất cả loại", "All Types"),
            "Win32 / Desktop",
            "MSI",
            "MSIX / Store",
            "ClickOnce",
            Strings.T("Game (Steam / Epic)", "Game (Steam / Epic)"),
            "Scoop / Choco / WinGet",
        });
        cmbTypeFilter.SelectedIndex = 0;

        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));

        var searchBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnRefresh.Dock = DockStyle.Right;
        var spacerFilter = new Panel { Dock = DockStyle.Right, Width = 10 };
        var spacerSearchBtn = new Panel { Dock = DockStyle.Right, Width = 10 };
        searchBar.Controls.Add(txtSearch);
        searchBar.Controls.Add(spacerFilter);
        searchBar.Controls.Add(cmbTypeFilter);
        searchBar.Controls.Add(spacerSearchBtn);
        searchBar.Controls.Add(btnRefresh);

        var btnUninstall = Button(Strings.T("🗑 Gỡ cài đặt", "🗑 Uninstall"), ButtonKind.Primary);
        var btnScanLeftover = Button(Strings.T("🔍 Quét phần sót lại", "🔍 Scan Leftovers"));
        var btnScanByName = Button(Strings.T("🔎 Quét theo tên...", "🔎 Scan by Name..."));
        var btnForceRemove = Button(Strings.T("💣 Gỡ bỏ cưỡng chế", "💣 Force Remove"), ButtonKind.Danger);
        var btnOpenLocation = Button(Strings.T("📂 Mở vị trí", "📂 Open Location"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnUninstall, btnScanLeftover, btnScanByName, btnForceRemove, btnOpenLocation });

        var lblStatus = SectionLabel(Strings.T(
            "Quản lý ứng dụng đã cài đặt. Nếu trình gỡ gốc bị lỗi hoặc đã mất, dùng \"Gỡ bỏ cưỡng chế\" rồi quét phần sót lại. Ứng dụng đã gỡ xong (không còn trong danh sách) thì dùng \"Quét theo tên...\".",
            "Manage installed applications. If the native uninstaller fails or is missing, use \"Force Remove\" then scan for leftovers. For an app already fully uninstalled (no longer in the list), use \"Scan by Name...\"."));

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 300 };
        busyTimer.Tick += (_, _) => barBusy.Value = (barBusy.Value + 10) % 100;
        void StartBusy(string message) { lblBusy.Text = message; lblBusy.Visible = true; barBusy.Value = 0; barBusy.Visible = true; busyTimer.Start(); }
        void StopBusy() { busyTimer.Stop(); lblBusy.Visible = false; barBusy.Visible = false; }
        root.Disposed += (_, _) => busyTimer.Dispose();

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên ứng dụng", "Application Name"), ReadOnly = true, FillWeight = 30 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Phiên bản", "Version"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhà phát hành", "Publisher"), ReadOnly = true, FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 11 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày cài", "Install Date"), ReadOnly = true, FillWeight = 15 });
        grid.DataError += (_, e) => e.ThrowException = false;
        grid.CellFormatting += (_, e) =>
        {
            if (e.ColumnIndex != 1 || e.RowIndex < 0) return;
            if (grid.Rows[e.RowIndex].Tag is not InstalledAppInfo app) return;
            if (e.CellStyle is null) return;
            e.CellStyle.ForeColor = app.AppType switch
            {
                InstalledAppType.Msix => Theme.Primary,
                InstalledAppType.Msi => Theme.Success,
                InstalledAppType.Win32 => Theme.MutedText,
                _ => Theme.Warning,
            };
        };
        foreach (DataGridViewColumn col in grid.Columns)
            col.SortMode = DataGridViewColumnSortMode.Programmatic;

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6)
        };
        card.Controls.Add(grid);

        static string FormatSize(long kb)
        {
            if (kb <= 0) return "-";
            double mb = kb / 1024.0;
            return mb >= 1024 ? $"{mb / 1024:F1} GB" : $"{mb:F0} MB";
        }

        void PopulateGrid(IEnumerable<InstalledAppInfo> list)
        {
            grid.Rows.Clear();
            foreach (var a in list)
            {
                int idx = grid.Rows.Add(a.Name, a.TypeLabel, a.Version, a.Publisher, FormatSize(a.EstimatedSizeKb), a.InstallDate?.ToString("yyyy-MM-dd") ?? "-");
                grid.Rows[idx].Tag = a;
            }
        }

        int sortColumn = -1;
        bool sortAscending = true;

        IEnumerable<InstalledAppInfo> ApplySort(IEnumerable<InstalledAppInfo> list)
        {
            Func<InstalledAppInfo, object> keySelector = sortColumn switch
            {
                0 => a => a.Name,
                1 => a => a.TypeLabel,
                2 => a => a.Version,
                3 => a => a.Publisher,
                4 => a => a.EstimatedSizeKb,
                5 => a => a.InstallDate ?? DateTime.MinValue,
                _ => a => a.Name,
            };
            var ordered = sortAscending ? list.OrderBy(keySelector) : list.OrderByDescending(keySelector);
            return sortColumn < 0 ? list : ordered;
        }

        void ApplyFilter()
        {
            string q = txtSearch.Text.Trim();
            int typeIdx = cmbTypeFilter.SelectedIndex;
            var filtered = apps.Where(a =>
            {
                bool matchesText = string.IsNullOrWhiteSpace(q) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase);
                bool matchesType = typeIdx switch
                {
                    1 => a.AppType == InstalledAppType.Win32,
                    2 => a.AppType == InstalledAppType.Msi,
                    3 => a.AppType == InstalledAppType.Msix,
                    4 => a.AppType == InstalledAppType.ClickOnce,
                    5 => a.AppType == InstalledAppType.Game,
                    6 => a.AppType is InstalledAppType.Scoop or InstalledAppType.Chocolatey or InstalledAppType.WinGet,
                    _ => true,
                };
                return matchesText && matchesType;
            }).ToList();
            PopulateGrid(ApplySort(filtered));
            if (apps.Count > 0)
            {
                lblStatus.Text = filtered.Count == apps.Count
                    ? Strings.T($"Tìm thấy {apps.Count} ứng dụng đã cài đặt.", $"Found {apps.Count} installed applications.")
                    : Strings.T($"Hiển thị {filtered.Count} / {apps.Count} ứng dụng.", $"Showing {filtered.Count} / {apps.Count} applications.");
            }
        }

        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (e.ColumnIndex < 0 || e.ColumnIndex > 5) return;
            sortAscending = sortColumn == e.ColumnIndex ? !sortAscending : true;
            sortColumn = e.ColumnIndex;

            foreach (DataGridViewColumn col in grid.Columns)
                col.HeaderCell.SortGlyphDirection = SortOrder.None;
            grid.Columns[e.ColumnIndex].HeaderCell.SortGlyphDirection = sortAscending ? SortOrder.Ascending : SortOrder.Descending;

            ApplyFilter();
        };

        async void RefreshList()
        {
            btnRefresh.Enabled = false;
            lblStatus.Text = Strings.T("Đang tải danh sách ứng dụng...", "Loading installed applications...");
            apps = await UninstallerService.GetInstalledAppsAsync();
            if (root.IsDisposed) return;
            ApplyFilter();
            lblStatus.Text = Strings.T($"Tìm thấy {apps.Count} ứng dụng đã cài đặt.", $"Found {apps.Count} installed applications.");
            btnRefresh.Enabled = true;
        }

        InstalledAppInfo? SelectedApp() =>
            grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as InstalledAppInfo : null;

        txtSearch.TextChanged += (_, _) => ApplyFilter();
        cmbTypeFilter.SelectedIndexChanged += (_, _) => ApplyFilter();
        btnRefresh.Click += (_, _) => RefreshList();

        void SetActionButtonsEnabled(bool enabled)
        {
            btnUninstall.Enabled = enabled;
            btnScanLeftover.Enabled = enabled;
            btnScanByName.Enabled = enabled;
            btnForceRemove.Enabled = enabled;
        }

        btnUninstall.Click += async (_, _) =>
        {
            var app = SelectedApp();
            if (app is null) return;

            if (string.IsNullOrWhiteSpace(app.UninstallString) && string.IsNullOrWhiteSpace(app.QuietUninstallString))
            {
                MessageBox.Show(
                    Strings.T("Ứng dụng này không có trình gỡ cài đặt. Hãy dùng \"Gỡ bỏ cưỡng chế\".", "This application has no uninstaller. Use \"Force Remove\" instead."),
                    "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                Strings.T($"Chạy trình gỡ cài đặt cho \"{app.Name}\"?\nMột điểm khôi phục hệ thống sẽ được tạo ngầm trước khi gỡ.", $"Run the uninstaller for \"{app.Name}\"?\nA system restore point will be created silently first."),
                "Uninstaller", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            SetActionButtonsEnabled(false);
            StartBusy(Strings.T("Đang tạo điểm khôi phục hệ thống...", "Creating system restore point..."));
            try
            {
                var (rpOk, rpMsg) = await Task.Run(() => SystemRestoreService.CreateRestorePoint($"WinClean - before uninstall {app.Name}"));
                AppDataService.WriteLog("Uninstaller", "CreateRestorePoint", $"{app.Name}: {rpMsg}", rpOk ? LogLevel.Info : LogLevel.Warning);
                if (root.IsDisposed) return;

                StartBusy(Strings.T("Đang chạy trình gỡ cài đặt...", "Running the uninstaller..."));
                bool launched = await UninstallerService.LaunchUninstallerAndWaitAsync(app);
                if (root.IsDisposed) return;

                if (launched)
                {
                    AppDataService.WriteLog("Uninstaller", "Launch", app.Name);
                    StartBusy(Strings.T("Đang quét rác còn sót lại...", "Scanning for leftovers..."));
                    var leftovers = await UninstallerService.ScanLeftoversAsync(app.Name, app);
                    if (root.IsDisposed) return;
                    StopBusy();

                    if (leftovers.Count > 0)
                    {
                        using var dlg = BuildLeftoverDialog(app.Name, leftovers);
                        dlg.ShowDialog(root);
                    }

                    RefreshList();
                }
                else
                {
                    StopBusy();
                    MessageBox.Show(Strings.T("Không thể khởi chạy trình gỡ cài đặt.", "Could not launch the uninstaller."), "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    SetActionButtonsEnabled(true);
                }
            }
        };

        btnForceRemove.Click += async (_, _) =>
        {
            var app = SelectedApp();
            if (app is null) return;

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Gỡ bỏ cưỡng chế \"{app.Name}\"?\nThao tác này tạo điểm khôi phục hệ thống rồi xóa khóa registry và thư mục cài đặt trực tiếp, không qua trình gỡ cài đặt gốc. Không thể hoàn tác.",
                    $"Force remove \"{app.Name}\"?\nThis creates a system restore point, then deletes the registry entry and install folder directly, bypassing the native uninstaller. This cannot be undone."),
                "Uninstaller", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            SetActionButtonsEnabled(false);
            StartBusy(Strings.T("Đang tạo điểm khôi phục hệ thống...", "Creating system restore point..."));
            try
            {
                var (rpOk2, rpMsg2) = await Task.Run(() => SystemRestoreService.CreateRestorePoint($"WinClean - before force remove {app.Name}"));
                AppDataService.WriteLog("Uninstaller", "CreateRestorePoint", $"{app.Name}: {rpMsg2}", rpOk2 ? LogLevel.Info : LogLevel.Warning);
                if (root.IsDisposed) return;

                StartBusy(Strings.T("Đang xóa khóa registry và thư mục cài đặt...", "Deleting the registry entry and install folder..."));
                bool ok = await Task.Run(() => UninstallerService.ForceRemove(app, deleteInstallFolder: true));
                AppDataService.WriteLog("Uninstaller", "ForceRemove", $"{app.Name} - {(ok ? "OK" : "Partial/Failed")}");
                if (root.IsDisposed) return;

                if (!ok)
                {
                    StopBusy();
                    MessageBox.Show(
                        Strings.T("Gỡ bỏ một phần — một số mục có thể cần quyền Admin, hoặc đang bị khóa bởi tiến trình/antivirus đang chạy.", "Partially removed — some items may require Administrator rights, or are locked by a running process/antivirus."),
                        "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshList();
                    return;
                }

                StartBusy(Strings.T("Đang tự động quét phần sót lại...", "Automatically scanning for leftovers..."));
                var autoLeftovers = await UninstallerService.ScanLeftoversAsync(app.Name, app);
                if (root.IsDisposed) return;
                StopBusy();

                RefreshList();

                if (autoLeftovers.Count == 0)
                {
                    MessageBox.Show(Strings.T("Đã gỡ bỏ cưỡng chế. Không tìm thấy phần sót lại nào.", "Force removed. No leftovers found."), "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                using var dlg = BuildLeftoverDialog(app.Name, autoLeftovers);
                dlg.ShowDialog(root.FindForm());
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    SetActionButtonsEnabled(true);
                }
            }
        };

        btnOpenLocation.Click += (_, _) =>
        {
            var app = SelectedApp();
            if (app is null || string.IsNullOrWhiteSpace(app.InstallLocation) || !System.IO.Directory.Exists(app.InstallLocation)) return;
            try { System.Diagnostics.Process.Start("explorer.exe", app.InstallLocation); } catch { }
        };

        btnScanLeftover.Click += async (_, _) =>
        {
            var app = SelectedApp();
            if (app is null) return;

            SetActionButtonsEnabled(false);
            StartBusy(Strings.T("Đang quét phần sót lại...", "Scanning for leftovers..."));
            try
            {
                var leftovers = await UninstallerService.ScanLeftoversAsync(app.Name);
                if (root.IsDisposed) return;
                StopBusy();

                if (leftovers.Count == 0)
                {
                    MessageBox.Show(Strings.T("Không tìm thấy phần sót lại nào.", "No leftovers found."), "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                using var dlg = BuildLeftoverDialog(app.Name, leftovers);
                dlg.ShowDialog(root.FindForm());
                RefreshList();
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    SetActionButtonsEnabled(true);
                }
            }
        };

        btnScanByName.Click += async (_, _) =>
        {
            var name = PromptText(
                Strings.T("Quét theo tên", "Scan by Name"),
                Strings.T("Nhập tên ứng dụng đã gỡ (vd: Glary Utilities, Revo Uninstaller) để tìm phần sót lại:", "Enter the name of an already-uninstalled app (e.g. Glary Utilities, Revo Uninstaller) to find leftovers:"),
                Strings.T("Tên ứng dụng...", "Application name..."));
            if (string.IsNullOrWhiteSpace(name)) return;

            string trimmed = name.Trim();
            if (trimmed.Length < 3)
            {
                MessageBox.Show(Strings.T("Nhập ít nhất 3 ký tự để tránh quét nhầm.", "Enter at least 3 characters to avoid false matches."), "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            SetActionButtonsEnabled(false);
            StartBusy(Strings.T($"Đang quét phần sót lại của \"{trimmed}\"...", $"Scanning for leftovers of \"{trimmed}\"..."));
            try
            {
                var leftovers = await UninstallerService.ScanLeftoversAsync(trimmed);
                if (root.IsDisposed) return;
                StopBusy();

                if (leftovers.Count == 0)
                {
                    MessageBox.Show(Strings.T("Không tìm thấy phần sót lại nào.", "No leftovers found."), "Uninstaller", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                using var dlg = BuildLeftoverDialog(trimmed, leftovers);
                dlg.ShowDialog(root.FindForm());
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    SetActionButtonsEnabled(true);
                }
            }
        };

        RefreshList();

        root.Controls.Add(card);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        root.Controls.Add(searchBar);
        return root;
    }

    private static Form BuildLeftoverDialog(string appName, List<LeftoverItem> leftovers)
    {
        var dlg = new Form
        {
            Text = Strings.T($"Phần sót lại của {appName}", $"Leftovers of {appName}"),
            Size = new System.Drawing.Size(640, 480),
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.MainBg,
            ForeColor = Theme.TitleText,
            Font = Theme.FontBase,
            MinimizeBox = false,
            MaximizeBox = false,
            FormBorderStyle = FormBorderStyle.FixedDialog,
        };

        var list = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            CheckOnClick = true,
            Font = Theme.FontSmall,
        };
        foreach (var item in leftovers)
        {
            string prefix = item.IsRegistry ? Strings.T("[Registry] ", "[Registry] ") : Strings.T("[Thư mục] ", "[Folder] ");
            list.Items.Add(prefix + item.Path, true);
        }

        var btnDelete = Button(Strings.T("🗑 Xóa mục đã chọn", "🗑 Delete Selected"), ButtonKind.Danger);
        var btnClose = Button(Strings.T("Đóng", "Close"));
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 48,
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(8),
        };
        footer.Controls.Add(btnClose);
        footer.Controls.Add(btnDelete);

        btnDelete.Click += (_, _) =>
        {
            var toDelete = new List<LeftoverItem>();
            for (int i = 0; i < list.Items.Count; i++)
                if (list.GetItemChecked(i)) toDelete.Add(leftovers[i]);

            if (toDelete.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Xóa vĩnh viễn {toDelete.Count} mục đã chọn?\nNếu file đang bị khóa, công cụ sẽ tự đóng tiến trình đang giữ file đó để xóa (không cần phần mềm bên thứ 3).",
                    $"Permanently delete {toDelete.Count} selected items?\nIf a file is locked, the tool will automatically close the process holding it in order to delete it (no 3rd-party software needed)."),
                "Uninstaller", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            var (deleted, scheduled, failed) = UninstallerService.DeleteLeftovers(toDelete);
            AppDataService.WriteLog("Uninstaller", "DeleteLeftovers", $"{appName}: {deleted} deleted, {scheduled} scheduled on reboot, {failed} failed");

            string msg = Strings.T($"Đã xóa {deleted} mục.", $"Deleted {deleted} items.");
            if (scheduled > 0)
                msg += "\n" + Strings.T(
                    $"{scheduled} mục vẫn bị khóa sau khi đã thử đóng tiến trình giữ file — đã đặt lịch xóa khi khởi động lại máy.",
                    $"{scheduled} item(s) were still locked after closing the holding process — scheduled to delete on next restart.");
            if (failed > 0)
                msg += "\n" + Strings.T(
                    $"{failed} mục thất bại hẳn (có thể do driver/antivirus khóa ở mức hệ thống) — nếu khởi động lại vẫn còn, thử dùng công cụ unlocker như LockHunter hoặc IObit Unlocker.",
                    $"{failed} item(s) failed entirely (likely a driver/antivirus-level lock) — if still present after a restart, try an unlocker tool like LockHunter or IObit Unlocker.");

            MessageBox.Show(msg, "Uninstaller", MessageBoxButtons.OK,
                failed > 0 ? MessageBoxIcon.Warning : (scheduled > 0 ? MessageBoxIcon.Information : MessageBoxIcon.Information));
            dlg.Close();
        };
        btnClose.Click += (_, _) => dlg.Close();

        dlg.Controls.Add(list);
        dlg.Controls.Add(footer);
        return dlg;
    }
}
