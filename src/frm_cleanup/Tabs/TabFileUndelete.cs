using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFileUndelete
{
    public static Action<string>? RequestSelectDrive;

    private static void StyleGridHeaders(DataGridView grid)
    {
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Theme.CardBorder;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Theme.TitleText;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Theme.CardBorder;
        grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Theme.TitleText;
        grid.DefaultCellStyle.BackColor = Theme.CardBg;
        grid.DefaultCellStyle.ForeColor = Theme.TitleText;
        grid.DefaultCellStyle.SelectionBackColor = Theme.Primary;
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.GridColor = Theme.CardBorder;
    }

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, Dock = DockStyle.Fill, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? carveCts = null;

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Ưu tiên tìm trong Recycle Bin và Previous Versions (VSS) trước - an toàn và chắc chắn hơn. Chỉ dùng \"Dò sâu\" khi 2 cách trên không có, và chỉ có tác dụng với HDD.",
                "Checks Recycle Bin and Previous Versions (VSS) first - safer and more reliable. Use \"Deep Scan\" only when those don't have it, and it only works on HDDs."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var cmbDrive = new Guna2ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Height = 32, Margin = new Padding(0, 0, 8, 8) };
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            cmbDrive.Items.Add(drive.Name);
        if (cmbDrive.Items.Count > 0) cmbDrive.SelectedIndex = 0;
        cmbDrive.ItemsAppearance.BackColor = Theme.CardBg;
        cmbDrive.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbDrive.ItemsAppearance.SelectedBackColor = Theme.Primary;
        cmbDrive.FillColor = Theme.CardBg;
        cmbDrive.ForeColor = Theme.TitleText;
        cmbDrive.BorderColor = Theme.CardBorder;

        var lblMediaType = new Label { AutoSize = true, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Margin = new Padding(4, 8, 0, 0), Text = "" };
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 4) };
        topBar.Controls.AddRange(new Control[] { cmbDrive, lblMediaType });

        RequestSelectDrive = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            string? driveRoot = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(driveRoot)) return;
            int idx = cmbDrive.FindStringExact(driveRoot);
            if (idx >= 0) cmbDrive.SelectedIndex = idx;
        };

        var btnStartCarve = Button(Strings.T("▶️ Bắt đầu dò sâu", "▶️ Start Deep Scan"), ButtonKind.Primary, enabled: false);

        DriveMediaType mediaType = DriveMediaType.Unknown;
        async Task RefreshMediaTypeAsync()
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            lblMediaType.Text = Strings.T("⏳ Đang kiểm tra loại ổ đĩa...", "⏳ Checking drive type...");
            mediaType = await Task.Run(() => FileUndeleteService.GetDriveMediaType(drive));
            if (root.IsDisposed) return;
            lblMediaType.Text = mediaType switch
            {
                DriveMediaType.Ssd => Strings.T("💽 SSD - Dò sâu gần như vô ích do TRIM, chỉ nên dùng Recycle Bin/VSS", "💽 SSD - Deep scan is mostly useless due to TRIM; use Recycle Bin/VSS instead"),
                DriveMediaType.Hdd => Strings.T("💿 HDD - Có thể dùng Dò sâu nếu Recycle Bin/VSS không có", "💿 HDD - Deep scan is viable if Recycle Bin/VSS don't have it"),
                _ => Strings.T("❔ Không xác định được loại ổ đĩa", "❔ Could not determine drive type"),
            };
            lblMediaType.ForeColor = mediaType == DriveMediaType.Ssd ? Theme.Danger : Theme.MutedText;
            btnStartCarve.Enabled = mediaType != DriveMediaType.Ssd;
        }

        var contentHost = new Panel { Dock = DockStyle.Fill };
        var pageRecycleBin = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        var pageVss = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = false };
        var pageCarve = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = false };
        contentHost.Controls.Add(pageCarve);
        contentHost.Controls.Add(pageVss);
        contentHost.Controls.Add(pageRecycleBin);

        var btnTabBin = Button(Strings.T("🗑 Recycle Bin", "🗑 Recycle Bin"), ButtonKind.Primary);
        var btnTabVss = Button(Strings.T("🕐 Previous Versions (VSS)", "🕐 Previous Versions (VSS)"));
        var btnTabCarve = Button(Strings.T("🔎 Dò sâu (HDD)", "🔎 Deep Scan (HDD)"));
        var subNav = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        subNav.Controls.AddRange(new Control[] { btnTabBin, btnTabVss, btnTabCarve });

        void SelectSubTab(int index)
        {
            pageRecycleBin.Visible = index == 0;
            pageVss.Visible = index == 1;
            pageCarve.Visible = index == 2;
            foreach (var (btn, i) in new[] { (btnTabBin, 0), (btnTabVss, 1), (btnTabCarve, 2) })
            {
                bool active = i == index;
                btn.FillColor = active ? Theme.Primary : Theme.BtnBg;
                btn.BorderColor = active ? Theme.PrimaryDark : Theme.BtnBorder;
                btn.ForeColor = active ? Color.White : Theme.BtnText;
            }
        }
        btnTabBin.Click += (_, _) => SelectSubTab(0);
        btnTabVss.Click += (_, _) => SelectSubTab(1);
        btnTabCarve.Click += (_, _) => SelectSubTab(2);

        // ===== Tab 1: Recycle Bin =====
        var gridBin = new DataGridView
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
        gridBin.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridBin.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Vị trí gốc", "Original Location"), ReadOnly = true, FillWeight = 40, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridBin.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày xóa", "Deleted"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridBin.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Kích thước", "Size"), ReadOnly = true, FillWeight = 15, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridBin.DataError += (_, e) => e.ThrowException = false;
        StyleGridHeaders(gridBin);
        var binItems = new List<RecycleBinItem>();

        var btnRefreshBin = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"));
        var btnRestoreBin = Button(Strings.T("↩️ Khôi phục", "↩️ Restore"), ButtonKind.Primary, enabled: false);
        var binToolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        binToolbar.Controls.AddRange(new Control[] { btnRefreshBin, btnRestoreBin });

        async Task RefreshBinAsync()
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            btnRefreshBin.Enabled = false;
            gridBin.Rows.Clear();
            binItems.Clear();
            binItems.AddRange(await Task.Run(() => FileUndeleteService.ListRecycleBinItems(drive)));
            if (pageRecycleBin.IsDisposed) return;
            foreach (var it in binItems)
                gridBin.Rows.Add(it.Name, it.OriginalLocation, it.DeletedDate, $"{it.SizeBytes / 1024.0:N0} KB");
            btnRefreshBin.Enabled = true;
        }

        gridBin.SelectionChanged += (_, _) => btnRestoreBin.Enabled = gridBin.SelectedRows.Count > 0;
        btnRefreshBin.Click += async (_, _) => await RefreshBinAsync();
        btnRestoreBin.Click += async (_, _) =>
        {
            if (gridBin.SelectedRows.Count == 0) return;
            int rowIndex = gridBin.SelectedRows[0].Index;
            if (rowIndex < 0 || rowIndex >= binItems.Count) return;
            var item = binItems[rowIndex];
            btnRestoreBin.Enabled = false;
            var (success, message) = await Task.Run(() => FileUndeleteService.RestoreRecycleBinItem(item.ItemPath));
            AppDataService.WriteLog("FileUndelete", "RestoreRecycleBin", $"{item.Name}: {message}", success ? LogLevel.Info : LogLevel.Warning);
            MessageBox.Show(message, "File Undelete", MessageBoxButtons.OK, success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            if (success) await RefreshBinAsync();
            else btnRestoreBin.Enabled = true;
        };

        var cardBin = new Guna2Panel { Dock = DockStyle.Fill, BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg, Padding = new Padding(6) };
        cardBin.Controls.Add(gridBin);
        pageRecycleBin.Controls.Add(cardBin);
        pageRecycleBin.Controls.Add(binToolbar);

        // ===== Tab 2: VSS Previous Versions =====
        var lblVssStatus = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var cmbShadow = new Guna2ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, Height = 32, Margin = new Padding(0, 0, 0, 6) };
        cmbShadow.ItemsAppearance.BackColor = Theme.CardBg;
        cmbShadow.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbShadow.ItemsAppearance.SelectedBackColor = Theme.Primary;
        cmbShadow.FillColor = Theme.CardBg;
        cmbShadow.ForeColor = Theme.TitleText;
        cmbShadow.BorderColor = Theme.CardBorder;
        var shadows = new List<ShadowCopyInfo>();

        var txtRelPath = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
            PlaceholderText = Strings.T(@"Đường dẫn tương đối, vd: Users\Ten\Documents", @"Relative path, e.g. Users\Name\Documents"),
        };
        var btnBrowseVss = Button(Strings.T("📂 Liệt kê", "📂 List"));
        var vssPathBar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(0, 0, 0, 6) };
        btnBrowseVss.Dock = DockStyle.Right;
        vssPathBar.Controls.Add(txtRelPath);
        vssPathBar.Controls.Add(btnBrowseVss);

        var gridVss = new DataGridView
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
        gridVss.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 50, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridVss.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 15, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridVss.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Kích thước", "Size"), ReadOnly = true, FillWeight = 15, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridVss.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Sửa đổi lần cuối", "Last Modified"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        gridVss.DataError += (_, e) => e.ThrowException = false;
        StyleGridHeaders(gridVss);

        var btnRestoreVss = Button(Strings.T("↩️ Khôi phục file đã chọn vào...", "↩️ Restore selected to..."), ButtonKind.Primary, enabled: false);
        var vssBottomBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 6, 0, 0) };
        vssBottomBar.Controls.Add(btnRestoreVss);

        async Task RefreshShadowsAsync()
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            cmbShadow.Items.Clear();
            shadows.Clear();
            shadows.AddRange(await Task.Run(() => FileUndeleteService.ListShadowCopies(drive)));
            foreach (var s in shadows)
                cmbShadow.Items.Add(s.CreationTime == default
                    ? Strings.T("(không rõ thời gian)", "(unknown time)")
                    : s.CreationTime.ToString("yyyy-MM-dd HH:mm:ss"));
            if (cmbShadow.Items.Count > 0)
            {
                cmbShadow.SelectedIndex = 0;
                lblVssStatus.Visible = false;
            }
            else
            {
                lblVssStatus.Text = Strings.T(
                    "ℹ️ Ổ này chưa có bản Shadow Copy (Previous Versions) nào. Thử tạo điểm khôi phục ở tab \"Điểm khôi phục\" trước, hoặc bật System Protection.",
                    "ℹ️ This drive has no Shadow Copy (Previous Versions) snapshots yet. Try creating a restore point in the \"System Restore\" tab first, or enable System Protection.");
                lblVssStatus.Visible = true;
            }
        }

        btnBrowseVss.Click += (_, _) =>
        {
            if (cmbShadow.SelectedIndex < 0 || cmbShadow.SelectedIndex >= shadows.Count) return;
            gridVss.Rows.Clear();
            var shadow = shadows[cmbShadow.SelectedIndex];
            var entries = FileUndeleteService.ListShadowCopyFolder(shadow, txtRelPath.Text.Trim());
            foreach (var (name, isDir, size, modified) in entries)
                gridVss.Rows.Add(name, isDir ? Strings.T("Thư mục", "Folder") : Strings.T("File", "File"),
                    isDir ? "" : $"{size / 1024.0:N0} KB", modified.ToString("yyyy-MM-dd HH:mm"));
        };
        gridVss.SelectionChanged += (_, _) =>
        {
            bool isFile = gridVss.SelectedRows.Count > 0 && (string)gridVss.SelectedRows[0].Cells[1].Value == Strings.T("File", "File");
            btnRestoreVss.Enabled = isFile;
        };
        gridVss.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            string name = (string)gridVss.Rows[e.RowIndex].Cells[0].Value;
            string type = (string)gridVss.Rows[e.RowIndex].Cells[1].Value;
            if (type == Strings.T("Thư mục", "Folder"))
                txtRelPath.Text = Path.Combine(txtRelPath.Text.Trim(), name);
        };
        btnRestoreVss.Click += (_, _) =>
        {
            if (gridVss.SelectedRows.Count == 0 || cmbShadow.SelectedIndex < 0) return;
            string name = (string)gridVss.SelectedRows[0].Cells[0].Value;
            var shadow = shadows[cmbShadow.SelectedIndex];
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để lưu file khôi phục", "Choose a folder to save the restored file") };
            if (fbd.ShowDialog(root.FindForm()) != DialogResult.OK) return;
            try
            {
                string relFilePath = Path.Combine(txtRelPath.Text.Trim(), name);
                FileUndeleteService.RestoreFromShadowCopy(shadow, relFilePath, fbd.SelectedPath);
                AppDataService.WriteLog("FileUndelete", "RestoreVss", relFilePath);
                MessageBox.Show(Strings.T("Đã khôi phục thành công.", "Restored successfully."), "File Undelete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Lỗi: {ex.Message}", $"Error: {ex.Message}"), "File Undelete", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        var cardVss = new Guna2Panel { Dock = DockStyle.Fill, BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg, Padding = new Padding(6) };
        cardVss.Controls.Add(gridVss);
        pageVss.Controls.Add(cardVss);
        pageVss.Controls.Add(vssBottomBar);
        pageVss.Controls.Add(vssPathBar);
        pageVss.Controls.Add(cmbShadow);
        pageVss.Controls.Add(lblVssStatus);

        // ===== Tab 3: Deep scan (raw carving) =====
        var lblCarveWarning = new Label
        {
            Dock = DockStyle.Top,
            Height = 48,
            Font = Theme.FontSmall,
            ForeColor = Theme.Danger,
            AutoEllipsis = true,
            Text = Strings.T(
                "⚠️ Quét toàn bộ ổ đĩa ở mức sector, có thể mất rất lâu (hàng giờ với ổ lớn). Chỉ dùng cho HDD - SSD có TRIM nên gần như không khôi phục được gì. File tìm được có thể không nguyên vẹn 100%.",
                "⚠️ Scans the whole drive at the sector level and can take hours on large drives. Only useful on HDDs - SSD TRIM means almost nothing is recoverable. Recovered files may not be 100% intact."),
        };

        var chkJpg = CheckBox("JPG", true);
        var chkPng = CheckBox("PNG", true);
        var chkPdf = CheckBox("PDF", true);
        var chkZip = CheckBox(Strings.T("ZIP/DOCX/XLSX", "ZIP/DOCX/XLSX"), true);
        var typesBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 4, 0, 8) };
        typesBar.Controls.AddRange(new Control[] { chkJpg, chkPng, chkPdf, chkZip });

        var txtOutFolder = new Guna2TextBox { Dock = DockStyle.Fill, ReadOnly = true, ForeColor = Theme.TitleText, FillColor = Theme.CardBg, BorderColor = Theme.CardBorder, PlaceholderText = Strings.T("Chưa chọn thư mục lưu kết quả...", "No output folder selected...") };
        var btnPickOutFolder = Button(Strings.T("📁 Chọn thư mục lưu", "📁 Pick Output Folder"));
        var outFolderBar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(0, 0, 0, 8) };
        btnPickOutFolder.Dock = DockStyle.Right;
        outFolderBar.Controls.Add(txtOutFolder);
        outFolderBar.Controls.Add(btnPickOutFolder);

        var btnStopCarve = Button(Strings.T("⏹ Dừng", "⏹ Stop"), ButtonKind.Danger, enabled: false);
        var carveActionBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        carveActionBar.Controls.AddRange(new Control[] { btnStartCarve, btnStopCarve });

        var lblCarveProgress = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText };
        var barCarve = ProgressBar(Theme.Primary);
        barCarve.Maximum = 1000;

        var txtCarveLog = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            Font = Theme.FontSmall,
            ScrollBars = ScrollBars.Vertical,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        var carveLogCard = new Guna2Panel { Dock = DockStyle.Fill, BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg, Padding = new Padding(6) };
        carveLogCard.Controls.Add(txtCarveLog);

        string? outFolder = null;
        btnPickOutFolder.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để lưu file khôi phục được", "Choose a folder to save recovered files") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                outFolder = fbd.SelectedPath;
                txtOutFolder.Text = outFolder;
            }
        };

        btnStartCarve.Click += async (_, _) =>
        {
            if (cmbDrive.SelectedItem is not string drive || outFolder == null) return;
            if (mediaType == DriveMediaType.Ssd)
            {
                var proceed = MessageBox.Show(
                    Strings.T("Ổ này là SSD - khả năng khôi phục được gì gần như bằng 0 do TRIM. Vẫn muốn chạy thử?", "This drive is an SSD - recovery chances are nearly zero due to TRIM. Run anyway?"),
                    "File Undelete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (proceed != DialogResult.Yes) return;
            }

            var types = new HashSet<CarveFileType>();
            if (chkJpg.Checked) types.Add(CarveFileType.Jpg);
            if (chkPng.Checked) types.Add(CarveFileType.Png);
            if (chkPdf.Checked) types.Add(CarveFileType.Pdf);
            if (chkZip.Checked) types.Add(CarveFileType.ZipDocx);
            if (types.Count == 0)
            {
                MessageBox.Show(Strings.T("Chọn ít nhất 1 loại file.", "Pick at least one file type."), "File Undelete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            txtCarveLog.Clear();
            btnStartCarve.Enabled = false;
            btnStopCarve.Enabled = true;
            carveCts = new CancellationTokenSource();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            AppDataService.WriteLog("FileUndelete", "CarveStart", $"{drive} -> {outFolder}");

            try
            {
                int found = await Task.Run(() => FileCarveService.Scan(drive, types, outFolder,
                    (pos, total, foundCount) =>
                    {
                        if (root.IsDisposed) return;
                        root.BeginInvoke(() =>
                        {
                            if (total > 0) barCarve.Value = (int)Math.Min(1000, pos * 1000 / total);
                            lblCarveProgress.Text = total > 0
                                ? Strings.T($"Đã quét {pos / (1024.0 * 1024 * 1024):N2} GB / {total / (1024.0 * 1024 * 1024):N2} GB - Tìm thấy {foundCount} file",
                                    $"Scanned {pos / (1024.0 * 1024 * 1024):N2} GB / {total / (1024.0 * 1024 * 1024):N2} GB - Found {foundCount} file(s)")
                                : Strings.T($"Đã quét {pos / (1024.0 * 1024 * 1024):N2} GB - Tìm thấy {foundCount} file",
                                    $"Scanned {pos / (1024.0 * 1024 * 1024):N2} GB - Found {foundCount} file(s)");
                        });
                    }, carveCts.Token));
                if (root.IsDisposed) return;
                sw.Stop();
                txtCarveLog.AppendText(Strings.T($"--- Hoàn tất sau {sw.Elapsed.TotalMinutes:N1} phút. Tìm thấy {found} file tại {outFolder} ---",
                    $"--- Done in {sw.Elapsed.TotalMinutes:N1} min. Found {found} file(s) at {outFolder} ---") + Environment.NewLine);
                AppDataService.WriteLog("FileUndelete", "CarveDone", $"{drive}: {found} file(s) in {sw.Elapsed.TotalSeconds:N0}s");
            }
            catch (OperationCanceledException)
            {
                txtCarveLog.AppendText(Strings.T("--- Đã dừng. ---", "--- Stopped. ---") + Environment.NewLine);
            }
            catch (Exception ex)
            {
                txtCarveLog.AppendText($"--- {Strings.T("Lỗi", "Error")}: {ex.Message} ---" + Environment.NewLine);
                AppDataService.WriteLog("FileUndelete", "CarveFailed", ex.Message, LogLevel.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnStartCarve.Enabled = mediaType != DriveMediaType.Ssd;
                    btnStopCarve.Enabled = false;
                }
            }
        };
        btnStopCarve.Click += (_, _) => carveCts?.Cancel();

        pageCarve.Controls.Add(carveLogCard);
        pageCarve.Controls.Add(barCarve);
        pageCarve.Controls.Add(lblCarveProgress);
        pageCarve.Controls.Add(carveActionBar);
        pageCarve.Controls.Add(outFolderBar);
        pageCarve.Controls.Add(typesBar);
        pageCarve.Controls.Add(lblCarveWarning);

        cmbDrive.SelectedIndexChanged += async (_, _) =>
        {
            await RefreshMediaTypeAsync();
            await RefreshBinAsync();
            await RefreshShadowsAsync();
        };

        root.Controls.Add(contentHost);
        root.Controls.Add(subNav);
        root.Controls.Add(topBar);
        root.Controls.Add(lblStatus);

        _ = RefreshMediaTypeAsync();
        _ = RefreshBinAsync();
        _ = RefreshShadowsAsync();
        return root;
    }
}
