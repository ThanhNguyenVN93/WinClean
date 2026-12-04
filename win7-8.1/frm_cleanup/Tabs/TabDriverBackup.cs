using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabDriverBackup
{
    private static string CategoryName(DriverCategory c) => c switch
    {
        DriverCategory.OemLaptop => Strings.T("Hãng máy / Mainboard", "OEM / Mainboard"),
        DriverCategory.Chipset => Strings.T("Chipset / Linh kiện", "Chipset / Components"),
        _ => Strings.T("Khác", "Other"),
    };

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var allDrivers = new List<DriverInfo>();

        var lblNote = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Quét driver bên thứ 3 đang có trong Driver Store, phân loại theo Hãng máy/Mainboard, Chipset/Linh kiện, Khác. Có thể sao lưu cả nhóm, sao lưu mục đã chọn, hoặc sao lưu lẻ từng driver.",
                "Scan third-party drivers in the Driver Store and group them by OEM/Mainboard, Chipset/Components, Other. Back up a whole group, selected items, or a single driver."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var cmbCategory = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 220,
            Height = 32,
            Margin = new Padding(0, 0, 8, 8),
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbCategory.ItemsAppearance.BackColor = Theme.CardBg;
        cmbCategory.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbCategory.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        cmbCategory.Items.Add(Strings.T("Tất cả nhóm", "All groups"));
        cmbCategory.Items.Add(CategoryName(DriverCategory.OemLaptop));
        cmbCategory.Items.Add(CategoryName(DriverCategory.Chipset));
        cmbCategory.Items.Add(CategoryName(DriverCategory.Other));
        cmbCategory.SelectedIndex = 0;

        var btnScan = Button(Strings.T("🔍 Quét lại", "🔍 Rescan"), ButtonKind.Primary);
        var btnDuplicates = Button(Strings.T("🔁 Chỉ xem trùng phiên bản", "🔁 Duplicates Only"));
        var btnBackupGroup = Button(Strings.T("📦 Sao lưu cả nhóm", "📦 Back Up Group"));
        var btnBackupSelected = Button(Strings.T("💾 Sao lưu đã chọn", "💾 Back Up Selected"), enabled: false);
        var btnCleanOld = Button(Strings.T("🗑 Gỡ các bản cũ", "🗑 Remove Old Versions"), ButtonKind.Danger);

        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { cmbCategory, btnScan, btnDuplicates, btnBackupGroup, btnBackupSelected, btnCleanOld });

        var progressBar = new Guna2ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 10,
            BorderRadius = 5,
            FillColor = Theme.MainBg,
            ProgressColor = Theme.Primary,
            ProgressColor2 = Theme.AccentBlue,
            Maximum = 100,
            Value = 0,
            Visible = false,
        };
        var lblProgress = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoEllipsis = true,
            Visible = false,
        };

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeColumns = false,
            AllowUserToResizeRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        grid.DataError += (_, e) => e.ThrowException = false;

        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 5, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Thiết bị / Hãng", "Device / Provider"), ReadOnly = true, FillWeight = 28 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Class"), ReadOnly = true, FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nhóm", "Group"), ReadOnly = true, FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Phiên bản", "Version"), ReadOnly = true, FillWeight = 16 });
        var colBackup = new DataGridViewButtonColumn
        {
            HeaderText = "",
            Text = Strings.T("💾 Lẻ", "💾 Single"),
            UseColumnTextForButtonValue = true,
            MinimumWidth = 80,
            AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
            Resizable = DataGridViewTriState.False,
            FlatStyle = FlatStyle.Flat,
        };
        grid.Columns.Add(colBackup);

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        gridCard.Controls.Add(grid);

        var lblStatus = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 24,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 0),
        };

        bool showDuplicatesOnly = false;

        void PopulateGrid()
        {
            DriverCategory? filter = cmbCategory.SelectedIndex switch
            {
                1 => DriverCategory.OemLaptop,
                2 => DriverCategory.Chipset,
                3 => DriverCategory.Other,
                _ => null,
            };

            var baseList = filter.HasValue ? allDrivers.Where(d => d.Category == filter.Value).ToList() : allDrivers;

            var dupGroups = baseList
                .Where(d => !string.IsNullOrWhiteSpace(d.OriginalName))
                .GroupBy(d => d.OriginalName, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.Version, VersionTokenComparer.Instance).ToList(), StringComparer.OrdinalIgnoreCase);

            var list = showDuplicatesOnly ? baseList.Where(d => dupGroups.ContainsKey(d.OriginalName)).ToList() : baseList;

            grid.Rows.Clear();
            foreach (var d in list)
            {
                string deviceLabel = string.IsNullOrWhiteSpace(d.OriginalName) ? d.Provider : $"{d.Provider} ({d.OriginalName})";
                int idx = grid.Rows.Add(false, deviceLabel, d.ClassName, CategoryName(d.Category), d.Version, Strings.T("💾 Lẻ", "💾 Single"));
                grid.Rows[idx].Tag = d;

                if (dupGroups.TryGetValue(d.OriginalName, out var ordered) && ordered.Count > 1 && !ReferenceEquals(ordered[0], d))
                {
                    grid.Rows[idx].Cells[4].Style.ForeColor = Theme.Danger;
                    grid.Rows[idx].Cells[4].ToolTipText = Strings.T("Phiên bản cũ hơn của cùng thiết bị — có thể dọn bớt", "Older version of the same device — safe to clean up");
                }
            }

            lblStatus.Text = showDuplicatesOnly
                ? Strings.T($"Có {dupGroups.Count} thiết bị bị trùng phiên bản ({list.Count} driver). Bản tô đỏ là bản cũ hơn.", $"{dupGroups.Count} device(s) have duplicate versions ({list.Count} drivers). Red rows are older versions.")
                : Strings.T($"Tìm thấy {allDrivers.Count} driver.", $"Found {allDrivers.Count} driver(s).");

            grid.ClearSelection();
            grid.CurrentCell = null;
            btnBackupSelected.Enabled = false;
        }

        List<DriverInfo> GetOldDuplicates()
        {
            return allDrivers
                .Where(d => !string.IsNullOrWhiteSpace(d.OriginalName))
                .GroupBy(d => d.OriginalName, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .SelectMany(g => g.OrderByDescending(x => x.Version, VersionTokenComparer.Instance).Skip(1))
                .ToList();
        }

        async Task LoadAllAsync()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét driver...", "Scanning drivers...");
            grid.Rows.Clear();
            BusyIndicator.Show();
            try
            {
                allDrivers = await Task.Run(DriverBackupService.ScanDrivers);
                if (root.IsDisposed) return;
                PopulateGrid();

                if (allDrivers.Count == 0)
                    lblStatus.Text = Strings.T("Không tìm thấy driver bên thứ 3 nào trong Driver Store.", "No third-party drivers found in the Driver Store.");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi quét driver: {ex.Message}", $"Driver scan error: {ex.Message}");
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed) btnScan.Enabled = true;
            }
        }

        _ = LoadAllAsync();

        btnScan.Click += async (_, _) => await LoadAllAsync();
        cmbCategory.SelectedIndexChanged += (_, _) => PopulateGrid();
        btnDuplicates.Click += (_, _) =>
        {
            showDuplicatesOnly = !showDuplicatesOnly;
            btnDuplicates.FillColor = showDuplicatesOnly ? Theme.Primary : Theme.BtnBg;
            btnDuplicates.BorderColor = showDuplicatesOnly ? Theme.PrimaryDark : Theme.BtnBorder;
            btnDuplicates.ForeColor = showDuplicatesOnly ? Color.White : Theme.BtnText;
            PopulateGrid();
        };

        grid.CellValueChanged += (_, e) =>
        {
            if (e.ColumnIndex == colCheck.Index)
                btnBackupSelected.Enabled = grid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[colCheck.Index].Value is true);
        };
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };

        grid.CellClick += async (_, e) =>
        {
            if (e.RowIndex < 0 || e.ColumnIndex != colBackup.Index) return;
            if (grid.Rows[e.RowIndex].Tag is not DriverInfo d) return;

            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục lưu driver", "Choose a folder to back up the driver to") };
            if (fbd.ShowDialog(root.FindForm()) != DialogResult.OK) return;

            BusyIndicator.Show();
            try
            {
                bool ok = await Task.Run(() => DriverBackupService.ExportDriver(d.PublishedName, fbd.SelectedPath));
                if (root.IsDisposed) return;
                AppDataService.WriteLog("DriverBackup", "ExportSingle", $"{d.PublishedName} ({d.Provider}) -> {fbd.SelectedPath}: {(ok ? "OK" : "Failed")}");
                MessageBox.Show(
                    ok ? Strings.T($"Đã sao lưu driver \"{d.Provider}\" vào:\n{fbd.SelectedPath}", $"Backed up driver \"{d.Provider}\" to:\n{fbd.SelectedPath}")
                       : Strings.T("Sao lưu thất bại.", "Backup failed."),
                    "Driver Backup", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi sao lưu: {ex.Message}", $"Backup error: {ex.Message}"), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
            }
        };

        bool ConfirmBackupDestination(string destRoot, bool isSingleDrive)
        {
            string warn = isSingleDrive
                ? Strings.T("\n\n⚠️ Máy chỉ có 1 ổ đĩa nên bản sao lưu nằm cùng ổ với Windows — nếu ổ cứng hỏng sẽ mất luôn bản sao lưu. Nên copy thư mục này ra USB/ổ ngoài để an toàn.",
                             "\n\n⚠️ This machine has only one drive, so the backup sits on the same drive as Windows — if the drive fails, the backup is lost too. Copy this folder to a USB/external drive for real safety.")
                : "";
            var icon = isSingleDrive ? MessageBoxIcon.Warning : MessageBoxIcon.Question;
            var confirm = MessageBox.Show(
                Strings.T($"Sẽ sao lưu vào:\n{destRoot}\n(tự tạo thư mục con theo nhóm driver){warn}", $"Will back up to:\n{destRoot}\n(per-group subfolders will be created){warn}"),
                "Driver Backup", MessageBoxButtons.YesNo, icon);
            return confirm == DialogResult.Yes;
        }

        void SetButtonsEnabled(bool enabled)
        {
            btnScan.Enabled = enabled;
            btnDuplicates.Enabled = enabled;
            btnBackupGroup.Enabled = enabled;
            btnBackupSelected.Enabled = enabled && grid.Rows.Cast<DataGridViewRow>().Any(r => r.Cells[colCheck.Index].Value is true);
            btnCleanOld.Enabled = enabled;
        }

        async Task<int> BackupWithProgressAsync(List<DriverInfo> drivers, string destRoot)
        {
            SetButtonsEnabled(false);
            progressBar.Visible = true;
            lblProgress.Visible = true;
            progressBar.Maximum = drivers.Count;
            progressBar.Value = 0;

            int done = 0;
            try
            {
                for (int i = 0; i < drivers.Count; i++)
                {
                    if (root.IsDisposed) return done;
                    var d = drivers[i];
                    lblProgress.Text = Strings.T($"Đang sao lưu {i + 1}/{drivers.Count}: {d.Provider} ({d.Version})...", $"Backing up {i + 1}/{drivers.Count}: {d.Provider} ({d.Version})...");

                    string folder = Path.Combine(destRoot, DriverBackupService.CategoryFolderName(d.Category), DriverBackupService.SanitizeDriverFolderName(d));
                    bool ok = await Task.Run(() => DriverBackupService.ExportDriver(d.PublishedName, folder));
                    if (ok) done++;
                    else AppDataService.WriteLog("DriverBackup", "ExportItemFailed", $"{d.PublishedName} | {d.Provider} ({d.OriginalName}, {d.Version}) -> {folder}", LogLevel.Warning);
                    if (root.IsDisposed) return done;
                    progressBar.Value = i + 1;
                }
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    progressBar.Visible = false;
                    lblProgress.Visible = false;
                    SetButtonsEnabled(true);
                }
            }
            return done;
        }

        btnBackupGroup.Click += async (_, _) =>
        {
            var rows = grid.Rows.Cast<DataGridViewRow>().Where(r => r.Tag is DriverInfo).Select(r => (DriverInfo)r.Tag!).ToList();
            if (rows.Count == 0)
            {
                MessageBox.Show(Strings.T("Không có driver nào trong nhóm hiện tại.", "No drivers in the current group."), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var (destRoot, isSingleDrive) = DriverBackupService.GetDefaultBackupRoot();
            if (!ConfirmBackupDestination(destRoot, isSingleDrive)) return;

            try
            {
                int done = await BackupWithProgressAsync(rows, destRoot);
                if (root.IsDisposed) return;
                AppDataService.WriteLog("DriverBackup", "ExportGroup", $"{done}/{rows.Count} drivers -> {destRoot}");
                MessageBox.Show(
                    Strings.T($"Đã sao lưu {done}/{rows.Count} driver vào các thư mục con theo nhóm tại:\n{destRoot}", $"Backed up {done}/{rows.Count} driver(s) into per-group subfolders at:\n{destRoot}"),
                    "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi sao lưu: {ex.Message}", $"Backup error: {ex.Message}"), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnBackupSelected.Click += async (_, _) =>
        {
            var rows = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[colCheck.Index].Value is true && r.Tag is DriverInfo)
                .Select(r => (DriverInfo)r.Tag!)
                .ToList();
            if (rows.Count == 0) return;

            var (destRoot, isSingleDrive) = DriverBackupService.GetDefaultBackupRoot();
            if (!ConfirmBackupDestination(destRoot, isSingleDrive)) return;

            try
            {
                int done = await BackupWithProgressAsync(rows, destRoot);
                if (root.IsDisposed) return;
                AppDataService.WriteLog("DriverBackup", "ExportSelected", $"{done}/{rows.Count} drivers -> {destRoot}");
                MessageBox.Show(
                    Strings.T($"Đã sao lưu {done}/{rows.Count} driver đã chọn vào:\n{destRoot}", $"Backed up {done}/{rows.Count} selected driver(s) to:\n{destRoot}"),
                    "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi sao lưu: {ex.Message}", $"Backup error: {ex.Message}"), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnCleanOld.Click += async (_, _) =>
        {
            var oldDrivers = GetOldDuplicates();
            if (oldDrivers.Count == 0)
            {
                MessageBox.Show(Strings.T("Không có bản driver cũ nào bị trùng để gỡ.", "No old duplicate driver versions to remove."), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Bật luôn bộ lọc "Chỉ xem trùng phiên bản" để người dùng thấy đúng những dòng sắp bị gỡ trên bảng.
            if (!showDuplicatesOnly)
            {
                showDuplicatesOnly = true;
                btnDuplicates.FillColor = Theme.Primary;
                btnDuplicates.BorderColor = Theme.PrimaryDark;
                btnDuplicates.ForeColor = Color.White;
                PopulateGrid();
            }

            var (destRoot, isSingleDrive) = DriverBackupService.GetDefaultBackupRoot();
            string warn = isSingleDrive
                ? Strings.T("\n\n⚠️ Máy chỉ có 1 ổ đĩa nên bản sao lưu nằm cùng ổ với Windows — nếu ổ cứng hỏng sẽ mất luôn bản sao lưu. Nên copy thư mục này ra USB/ổ ngoài để an toàn.",
                             "\n\n⚠️ This machine has only one drive, so the backup sits on the same drive as Windows — if the drive fails, the backup is lost too. Copy this folder to a USB/external drive for real safety.")
                : "";

            string preview = string.Join("\n", oldDrivers.Take(8).Select(d => $"• {d.Provider} ({d.Version})"));
            if (oldDrivers.Count > 8)
                preview += Strings.T($"\n... và {oldDrivers.Count - 8} driver khác", $"\n... and {oldDrivers.Count - 8} more");

            var confirm = MessageBox.Show(
                Strings.T($"Các bản driver cũ sau sẽ bị gỡ (đã lọc hiển thị ở bảng):\n\n{preview}\n\nSẽ sao lưu vào:\n{destRoot}\n(thư mục con theo nhóm) rồi gỡ khỏi Driver Store (có thể cần khởi động lại để áp dụng).{warn}\n\nTiếp tục?",
                           $"The following old driver version(s) will be removed (table is now filtered to show them):\n\n{preview}\n\nThey will be backed up to:\n{destRoot}\n(per-group subfolders) then removed from the Driver Store (a restart may be needed).{warn}\n\nContinue?"),
                "Driver Backup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            SetButtonsEnabled(false);
            progressBar.Visible = true;
            lblProgress.Visible = true;
            progressBar.Maximum = oldDrivers.Count;
            progressBar.Value = 0;

            string backupRoot = Path.Combine(destRoot, "OldVersions");
            int removed = 0;
            bool completed = false;
            try
            {
                for (int i = 0; i < oldDrivers.Count; i++)
                {
                    if (root.IsDisposed) return;
                    var d = oldDrivers[i];
                    lblProgress.Text = Strings.T($"Đang xử lý {i + 1}/{oldDrivers.Count}: {d.Provider} ({d.Version})...", $"Processing {i + 1}/{oldDrivers.Count}: {d.Provider} ({d.Version})...");

                    string backupFolder = Path.Combine(backupRoot, DriverBackupService.CategoryFolderName(d.Category), DriverBackupService.SanitizeDriverFolderName(d));
                    var (backedUp, deleted) = await Task.Run(() =>
                    {
                        bool bk = DriverBackupService.ExportDriver(d.PublishedName, backupFolder);
                        bool del = bk && DriverBackupService.DeleteDriver(d.PublishedName);
                        return (bk, del);
                    });

                    AppDataService.WriteLog("DriverBackup", "RemoveOldItem",
                        $"{d.PublishedName} | {d.Provider} ({d.Version}) -> backup={(backedUp ? "OK" : "FAIL")}, delete={(deleted ? "OK" : "FAIL")}");

                    if (deleted) removed++;
                    if (root.IsDisposed) return;
                    progressBar.Value = i + 1;
                }

                AppDataService.WriteLog("DriverBackup", "RemoveOld", $"{removed}/{oldDrivers.Count} old driver(s) removed, backup at {backupRoot}");
                completed = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi gỡ driver cũ: {ex.Message}", $"Error removing old drivers: {ex.Message}"), "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    progressBar.Visible = false;
                    lblProgress.Visible = false;
                    SetButtonsEnabled(true);
                }
            }

            if (completed && !root.IsDisposed)
            {
                MessageBox.Show(
                    Strings.T($"Đã gỡ {removed}/{oldDrivers.Count} bản driver cũ (đã sao lưu tại:\n{backupRoot}).", $"Removed {removed}/{oldDrivers.Count} old driver version(s) (backed up at:\n{backupRoot})."),
                    "Driver Backup", MessageBoxButtons.OK, MessageBoxIcon.Information);
                if (!root.IsDisposed)
                    await LoadAllAsync();
            }
        };

        UiHelpers.StackTop(root, lblNote, toolbar, progressBar, lblProgress, gridCard, lblStatus);
        return root;
    }

    /// <summary>So sánh chuỗi version driver (có thể kèm ngày tháng) — ưu tiên parse số, rơi về so sánh chuỗi nếu không parse được.</summary>
    private sealed class VersionTokenComparer : IComparer<string>
    {
        public static readonly VersionTokenComparer Instance = new();

        public int Compare(string? a, string? b)
        {
            a ??= ""; b ??= "";
            string va = ExtractVersionToken(a);
            string vb = ExtractVersionToken(b);
            if (Version.TryParse(va, out var pa) && Version.TryParse(vb, out var pb)) return pa.CompareTo(pb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static string ExtractVersionToken(string v)
        {
            var parts = v.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 0 ? parts[^1] : v;
        }
    }
}
