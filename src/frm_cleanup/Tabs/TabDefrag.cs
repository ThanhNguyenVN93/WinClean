using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

/// <summary>Menu mẹ "Chống phân mảnh" - gồm 2 menu con: Disk Defrag (an toàn, gọi thẳng Optimize-Volume
/// chính chủ Windows) và Registry Defrag (nguy hiểm nhất trong cả tool - chỉ lên lịch thay hive lúc khởi
/// động, không bao giờ đụng vào hive đang sống).</summary>
internal static class TabDefrag
{
    public static Action<string>? RequestSelectDrive;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, Dock = DockStyle.Fill, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var contentHost = new Panel { Dock = DockStyle.Fill };
        var pageDisk = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg };
        var pageRegistry = new Panel { Dock = DockStyle.Fill, BackColor = Theme.MainBg, Visible = false };
        contentHost.Controls.Add(pageRegistry);
        contentHost.Controls.Add(pageDisk);

        var btnTabDisk = Button(Strings.T("💿 Chống phân mảnh ổ đĩa", "💿 Disk Defrag"), ButtonKind.Primary);
        var btnTabRegistry = Button(Strings.T("⚠️ Nén Registry", "⚠️ Registry Compact"));
        var subNav = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        subNav.Controls.AddRange(new Control[] { btnTabDisk, btnTabRegistry });

        void SelectSubTab(int index)
        {
            pageDisk.Visible = index == 0;
            pageRegistry.Visible = index == 1;
            foreach (var (btn, i) in new[] { (btnTabDisk, 0), (btnTabRegistry, 1) })
            {
                bool active = i == index;
                btn.FillColor = active ? Theme.Primary : Theme.BtnBg;
                btn.BorderColor = active ? Theme.PrimaryDark : Theme.BtnBorder;
                btn.ForeColor = active ? Color.White : Theme.BtnText;
            }
        }
        btnTabDisk.Click += (_, _) => SelectSubTab(0);
        btnTabRegistry.Click += (_, _) => SelectSubTab(1);

        BuildDiskPage(pageDisk);
        BuildRegistryPage(pageRegistry);

        root.Controls.Add(contentHost);
        root.Controls.Add(subNav);
        return root;
    }

    // ===== Disk Defrag =====
    private static void BuildDiskPage(Panel page)
    {
        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Height = 36,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoEllipsis = true,
            Text = Strings.T(
                "Dùng thẳng Optimize-Volume của Windows - Defrag thật sự cho HDD, chỉ gửi lệnh TRIM cho SSD (không chống phân mảnh SSD kiểu cũ vì sẽ hại tuổi thọ ổ mà không có lợi ích).",
                "Uses Windows' own Optimize-Volume - real defrag for HDDs, TRIM-only for SSDs (no old-style SSD defrag since it only wears the drive with no benefit)."),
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

        var lblMediaType = new Label { AutoSize = true, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Margin = new Padding(4, 8, 0, 0) };
        var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 4) };
        topBar.Controls.AddRange(new Control[] { cmbDrive, lblMediaType });

        RequestSelectDrive = path =>
        {
            if (page.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            string? driveRoot = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(driveRoot)) return;
            int idx = cmbDrive.FindStringExact(driveRoot);
            if (idx >= 0) cmbDrive.SelectedIndex = idx;
        };

        var btnAnalyze = Button(Strings.T("🔍 Phân tích", "🔍 Analyze"));
        var btnOptimize = Button(Strings.T("▶️ Tối ưu hoá ngay", "▶️ Optimize Now"), ButtonKind.Primary);
        var actionBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 8) };
        actionBar.Controls.AddRange(new Control[] { btnAnalyze, btnOptimize });

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 300 };
        busyTimer.Tick += (_, _) => barBusy.Value = (barBusy.Value + 10) % 100;
        void StartBusy(string message) { lblBusy.Text = message; lblBusy.Visible = true; barBusy.Value = 0; barBusy.Visible = true; busyTimer.Start(); }
        void StopBusy() { busyTimer.Stop(); lblBusy.Visible = false; barBusy.Visible = false; }
        page.Disposed += (_, _) => busyTimer.Dispose();

        var txtLog = new Guna2TextBox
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
        var logCard = new Guna2Panel { Dock = DockStyle.Fill, BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg, Padding = new Padding(6) };
        logCard.Controls.Add(txtLog);

        DriveMediaType mediaType = DriveMediaType.Unknown;
        async Task RefreshMediaTypeAsync()
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            lblMediaType.Text = Strings.T("⏳ Đang kiểm tra loại ổ đĩa...", "⏳ Checking drive type...");
            mediaType = await Task.Run(() => FileUndeleteService.GetDriveMediaType(drive));
            if (page.IsDisposed) return;
            lblMediaType.Text = mediaType switch
            {
                DriveMediaType.Ssd => Strings.T("💽 SSD - sẽ chỉ chạy TRIM (ReTrim), không defrag kiểu cũ", "💽 SSD - will only run TRIM (ReTrim), no legacy defrag"),
                DriveMediaType.Hdd => Strings.T("💿 HDD - sẽ chạy defrag thật sự (sắp xếp lại dữ liệu)", "💿 HDD - will run real defrag (rearranging data)"),
                _ => Strings.T("❔ Không xác định được loại ổ đĩa - mặc định chạy chế độ HDD", "❔ Could not determine drive type - defaulting to HDD mode"),
            };
        }

        btnAnalyze.Click += async (_, _) =>
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            btnAnalyze.Enabled = false;
            btnOptimize.Enabled = false;
            txtLog.Clear();
            StartBusy(Strings.T("⏳ Đang phân tích mức độ phân mảnh...", "⏳ Analyzing fragmentation..."));
            string result = await Task.Run(() => DiskDefragService.AnalyzeFragmentation(drive));
            if (!page.IsDisposed)
            {
                txtLog.Text = result;
                StopBusy();
                btnAnalyze.Enabled = true;
                btnOptimize.Enabled = true;
            }
        };

        btnOptimize.Click += async (_, _) =>
        {
            if (cmbDrive.SelectedItem is not string drive) return;
            string actionName = mediaType == DriveMediaType.Ssd ? Strings.T("chạy TRIM", "run TRIM") : Strings.T("chống phân mảnh", "defragment");
            var confirm = MessageBox.Show(
                Strings.T($"Chạy {actionName} cho ổ {drive}? Có thể mất nhiều phút tới vài giờ tuỳ dung lượng và tình trạng ổ đĩa.",
                    $"Run {actionName} on drive {drive}? This can take minutes to hours depending on size and drive condition."),
                "Disk Defrag", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            btnAnalyze.Enabled = false;
            btnOptimize.Enabled = false;
            txtLog.Clear();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            StartBusy(Strings.T("⏳ Đang tối ưu hoá ổ đĩa (có thể mất lâu)...", "⏳ Optimizing drive (this can take a while)..."));
            AppDataService.WriteLog("DiskDefrag", "Start", $"{drive} ({mediaType})");

            var (success, output) = await Task.Run(() => DiskDefragService.RunOptimize(drive, mediaType, null));
            if (page.IsDisposed) return;
            sw.Stop();
            txtLog.Text = output;
            StopBusy();
            btnAnalyze.Enabled = true;
            btnOptimize.Enabled = true;
            AppDataService.WriteLog("DiskDefrag", "Done", $"{drive}: {(success ? "OK" : "Failed")} ({sw.Elapsed.TotalSeconds:N0}s)", success ? LogLevel.Info : LogLevel.Warning);
            MessageBox.Show(
                success ? Strings.T("Hoàn tất.", "Done.") : Strings.T($"Thất bại: {output}", $"Failed: {output}"),
                "Disk Defrag", MessageBoxButtons.OK, success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        };

        cmbDrive.SelectedIndexChanged += async (_, _) => await RefreshMediaTypeAsync();

        page.Controls.Add(logCard);
        page.Controls.Add(barBusy);
        page.Controls.Add(lblBusy);
        page.Controls.Add(actionBar);
        page.Controls.Add(topBar);
        page.Controls.Add(lblStatus);

        _ = RefreshMediaTypeAsync();
    }

    // ===== Registry Defrag (nguy hiểm nhất - rất nhiều lớp xác nhận) =====
    private static void BuildRegistryPage(Panel page)
    {
        var lblWarning = new Label
        {
            Dock = DockStyle.Top,
            Height = 70,
            Font = Theme.FontSmall,
            ForeColor = Theme.Danger,
            AutoEllipsis = true,
            Text = Strings.T(
                "⚠️ NGUY HIỂM: nén sai registry có thể khiến Windows không khởi động được. Tool KHÔNG sửa gì ngay lập tức - chỉ tạo bản nén mới và lên lịch thay thế vào lần khởi động kế tiếp (lúc hive chưa được nạp vào RAM). Luôn tạo điểm khôi phục hệ thống trước khi tiếp tục.",
                "⚠️ DANGEROUS: compacting the registry incorrectly can make Windows unbootable. This tool does NOT change anything immediately - it only prepares a compacted copy and schedules replacement at next boot (before the hive is loaded into RAM). Always create a system restore point before proceeding."),
        };

        var cmbHive = new Guna2ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, Height = 32, Margin = new Padding(0, 0, 0, 6) };
        cmbHive.ItemsAppearance.BackColor = Theme.CardBg;
        cmbHive.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbHive.ItemsAppearance.SelectedBackColor = Theme.Primary;
        cmbHive.FillColor = Theme.CardBg;
        cmbHive.ForeColor = Theme.TitleText;
        cmbHive.BorderColor = Theme.CardBorder;
        cmbHive.Items.Add(RegistryDefragService.GetDisplayName(RegistryHiveTarget.CurrentUser));
        cmbHive.Items.Add(RegistryDefragService.GetDisplayName(RegistryHiveTarget.LocalMachineSoftware) + Strings.T("  (rủi ro cao hơn)", "  (higher risk)"));
        cmbHive.Items.Add(RegistryDefragService.GetDisplayName(RegistryHiveTarget.LocalMachineSystem) + Strings.T("  (rủi ro cao nhất - có thể không boot được)", "  (highest risk - may fail to boot)"));
        cmbHive.SelectedIndex = 0;

        var chkConfirmRisk = CheckBox(Strings.T("Tôi hiểu thao tác này có rủi ro và đã sao lưu dữ liệu quan trọng", "I understand this carries risk and have backed up important data"), false);
        var chkConfirmRiskRow = CheckBoxRow(chkConfirmRisk, bottomMargin: 4);
        var chkConfirmRestorePoint = CheckBox(Strings.T("Đã tạo điểm khôi phục hệ thống (tab \"Điểm khôi phục\")", "I have created a system restore point (\"System Restore\" tab)"), false);
        var chkConfirmRestorePointRow = CheckBoxRow(chkConfirmRestorePoint);

        var btnCreateRestorePoint = Button(Strings.T("🛡 Tạo điểm khôi phục ngay", "🛡 Create restore point now"));
        var btnSchedule = Button(Strings.T("⏰ Lên lịch nén (áp dụng sau khi khởi động lại)", "⏰ Schedule compaction (applies after restart)"), ButtonKind.Danger, enabled: false);
        var actionBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 4, 0, 8) };
        actionBar.Controls.AddRange(new Control[] { btnCreateRestorePoint, btnSchedule });

        var lblPending = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText };

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Danger);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 300 };
        busyTimer.Tick += (_, _) => barBusy.Value = (barBusy.Value + 10) % 100;
        void StartBusy(string message) { lblBusy.Text = message; lblBusy.Visible = true; barBusy.Value = 0; barBusy.Visible = true; busyTimer.Start(); }
        void StopBusy() { busyTimer.Stop(); lblBusy.Visible = false; barBusy.Visible = false; }
        page.Disposed += (_, _) => busyTimer.Dispose();

        var txtLog = new Guna2TextBox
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
        var logCard = new Guna2Panel { Dock = DockStyle.Fill, BorderColor = Theme.CardBorder, BorderThickness = 1, BorderRadius = 7, FillColor = Theme.CardBg, Padding = new Padding(6) };
        logCard.Controls.Add(txtLog);

        void UpdatePendingLabel()
        {
            int count = RegistryDefragService.GetPendingOperationsCount();
            lblPending.Text = count > 0
                ? Strings.T($"ℹ️ Hiện có {count} thao tác đang chờ áp dụng lúc khởi động lại tiếp theo.", $"ℹ️ There are currently {count} operation(s) pending at the next restart.")
                : "";
        }
        UpdatePendingLabel();

        void RefreshScheduleButton() => btnSchedule.Enabled = chkConfirmRisk.Checked && chkConfirmRestorePoint.Checked;
        chkConfirmRisk.CheckedChanged += (_, _) => RefreshScheduleButton();
        chkConfirmRestorePoint.CheckedChanged += (_, _) => RefreshScheduleButton();

        btnCreateRestorePoint.Click += async (_, _) =>
        {
            btnCreateRestorePoint.Enabled = false;
            StartBusy(Strings.T("⏳ Đang tạo điểm khôi phục hệ thống...", "⏳ Creating system restore point..."));
            var (success, message) = await Task.Run(() => SystemRestoreService.CreateRestorePoint($"WinClean - before registry compact {DateTime.Now:yyyy-MM-dd HH:mm}"));
            if (!page.IsDisposed)
            {
                StopBusy();
                btnCreateRestorePoint.Enabled = true;
                MessageBox.Show(message, "Registry Compact", MessageBoxButtons.OK, success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                if (success) chkConfirmRestorePoint.Checked = true;
                AppDataService.WriteLog("RegistryDefrag", "CreateRestorePoint", message, success ? LogLevel.Info : LogLevel.Warning);
            }
        };

        btnSchedule.Click += async (_, _) =>
        {
            var target = (RegistryHiveTarget)cmbHive.SelectedIndex;
            var finalConfirm = MessageBox.Show(
                Strings.T(
                    $"Xác nhận lần cuối: lên lịch nén {RegistryDefragService.GetDisplayName(target)}?\nKHÔNG thay đổi gì ngay bây giờ - chỉ áp dụng sau khi khởi động lại máy. Có thể huỷ bằng cách không khởi động lại, nhưng không đảm bảo huỷ được 100% nếu đã lên lịch.",
                    $"Final confirmation: schedule compaction for {RegistryDefragService.GetDisplayName(target)}?\nNothing changes right now - it only applies after restarting. You can avoid it by not restarting, but this isn't a guaranteed 100% cancel once scheduled."),
                "Registry Compact", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (finalConfirm != DialogResult.Yes) return;

            btnSchedule.Enabled = false;
            btnCreateRestorePoint.Enabled = false;
            txtLog.Clear();
            StartBusy(Strings.T("⏳ Đang tạo bản nén và lên lịch...", "⏳ Preparing compacted copy and scheduling..."));
            AppDataService.WriteLog("RegistryDefrag", "ScheduleStart", target.ToString());

            var result = await Task.Run(() => RegistryDefragService.ScheduleCompaction(target));
            if (page.IsDisposed) return;
            StopBusy();
            btnCreateRestorePoint.Enabled = true;
            btnSchedule.Enabled = chkConfirmRisk.Checked && chkConfirmRestorePoint.Checked;
            UpdatePendingLabel();

            txtLog.Text = result.Message + (result.BackupRegFile != null
                ? Environment.NewLine + Strings.T($"Backup .reg: {result.BackupRegFile}", $"Backup .reg file: {result.BackupRegFile}")
                : "");
            AppDataService.WriteLog("RegistryDefrag", "ScheduleDone", $"{target}: {result.Message}", result.Success ? LogLevel.Info : LogLevel.Error);
            MessageBox.Show(result.Message, "Registry Compact", MessageBoxButtons.OK, result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            if (result.Success)
            {
                chkConfirmRisk.Checked = false;
                chkConfirmRestorePoint.Checked = false;
            }
        };

        page.Controls.Add(logCard);
        page.Controls.Add(barBusy);
        page.Controls.Add(lblBusy);
        page.Controls.Add(lblPending);
        page.Controls.Add(actionBar);
        page.Controls.Add(chkConfirmRestorePointRow);
        page.Controls.Add(chkConfirmRiskRow);
        page.Controls.Add(cmbHive);
        page.Controls.Add(lblWarning);
    }
}
