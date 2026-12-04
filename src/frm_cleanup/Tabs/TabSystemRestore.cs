using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabSystemRestore
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Tạo điểm khôi phục hệ thống trước khi thay đổi lớn. Việc khôi phục thật sự cần khởi động lại nên tool chỉ mở trình khôi phục gốc của Windows để bạn tự chọn và xác nhận.",
                "Create a system restore point before making big changes. Actually restoring requires a reboot, so this tool only opens Windows' own restore wizard for you to pick and confirm."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 48,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var btnCreate = Button(Strings.T("➕ Tạo điểm khôi phục", "➕ Create Restore Point"), ButtonKind.Primary);
        var btnRefresh = Button(Strings.T("🔄 Làm mới danh sách", "🔄 Refresh List"));
        var btnOpenWizard = Button(Strings.T("↩️ Mở trình khôi phục", "↩️ Open Restore Wizard"));
        var btnOpenSettings = Button(Strings.T("⚙️ Cài đặt System Protection", "⚙️ Protection Settings"));
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { btnCreate, btnRefresh, btnOpenWizard, btnOpenSettings });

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
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", ReadOnly = true, FillWeight = 8, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Mô tả", "Description"), ReadOnly = true, FillWeight = 42, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Thời gian tạo", "Created"), ReadOnly = true, FillWeight = 30, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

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

        var lblProtection = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };

        bool isRefreshing = false;
        async Task RefreshListAsync()
        {
            if (isRefreshing || root.IsDisposed) return;
            isRefreshing = true;
            btnRefresh.Enabled = false;
            StartBusy(Strings.T("⏳ Đang tải danh sách điểm khôi phục...", "⏳ Loading restore points..."));
            try
            {
                var points = await Task.Run(SystemRestoreService.ListRestorePoints);
                if (root.IsDisposed) return;
                grid.Rows.Clear();
                foreach (var rp in points)
                    grid.Rows.Add(rp.SequenceNumber, rp.Description, rp.CreationTime == default ? "" : rp.CreationTime.ToString("yyyy-MM-dd HH:mm"), rp.RestorePointType);
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi tải danh sách: {ex.Message}", $"Error loading list: {ex.Message}"), "System Restore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                isRefreshing = false;
                if (!root.IsDisposed)
                {
                    btnRefresh.Enabled = true;
                    StopBusy();
                }
            }
        }

        async Task CheckAndEnableProtectionAsync()
        {
            bool enabled = await Task.Run(SystemRestoreService.IsProtectionEnabledOnSystemDrive);
            if (enabled || root.IsDisposed) return;

            lblProtection.Text = Strings.T("⏳ System Protection đang tắt — đang tự bật...", "⏳ System Protection is off — enabling automatically...");
            lblProtection.ForeColor = Theme.MutedText;
            lblProtection.Visible = true;

            var (success, message) = await Task.Run(() => SystemRestoreService.EnableProtection());
            if (root.IsDisposed) return;

            lblProtection.Text = success
                ? Strings.T("✅ Đã tự bật System Protection cho ổ hệ thống.", "✅ Automatically enabled System Protection for the system drive.")
                : Strings.T($"⚠️ Không tự bật được System Protection ({message}). Bấm \"Cài đặt System Protection\" để bật thủ công.",
                    $"⚠️ Could not enable System Protection automatically ({message}). Click \"Protection Settings\" to enable it manually.");
            lblProtection.ForeColor = success ? Theme.MutedText : Theme.Danger;
            AppDataService.WriteLog("SystemRestore", "AutoEnableProtection", message, success ? LogLevel.Info : LogLevel.Warning);
        }

        btnCreate.Click += async (_, _) =>
        {
            string desc = $"WinClean - {DateTime.Now:yyyy-MM-dd HH:mm}";
            btnCreate.Enabled = false;
            StartBusy(Strings.T("⏳ Đang tạo điểm khôi phục (có thể mất 1-2 phút)...", "⏳ Creating restore point (may take 1-2 minutes)..."));
            try
            {
                var (success, message) = await Task.Run(() => SystemRestoreService.CreateRestorePoint(desc));
                if (root.IsDisposed) return;
                MessageBox.Show(message, "System Restore", MessageBoxButtons.OK, success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                AppDataService.WriteLog("SystemRestore", "Create", $"{desc}: {message}", success ? LogLevel.Info : LogLevel.Warning);
                if (success) await RefreshListAsync();
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnCreate.Enabled = true;
                    StopBusy();
                }
            }
        };

        btnRefresh.Click += async (_, _) => await RefreshListAsync();
        btnOpenWizard.Click += (_, _) =>
        {
            try
            {
                SystemRestoreService.OpenRestoreWizard();
                AppDataService.WriteLog("SystemRestore", "OpenWizard", "");
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "System Restore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };
        btnOpenSettings.Click += (_, _) =>
        {
            try { SystemRestoreService.OpenProtectionSettings(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "System Restore", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };

        root.Controls.Add(card);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(toolbar);
        root.Controls.Add(lblProtection);
        root.Controls.Add(lblStatus);

        _ = RefreshListAsync();
        _ = CheckAndEnableProtectionAsync();
        return root;
    }
}
