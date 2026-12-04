using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabBrowserExtensions
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<BrowserExtensionItem>();

        var btnScan = Button(Strings.T("🔍 Quét extension", "🔍 Scan Extensions"), ButtonKind.Primary);
        var btnRemove = Button(Strings.T("🗑️ Gỡ đã chọn", "🗑️ Remove Selected"), ButtonKind.Danger);
        var btnOpenFolder = Button(Strings.T("📂 Mở thư mục", "📂 Open Folder"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnRemove, btnOpenFolder });

        var lblStatus = SectionLabel(Strings.T(
            "Liệt kê extension đã cài trên Chrome/Edge/Brave (mọi profile) kèm dung lượng, để tìm và gỡ extension nặng hoặc không còn dùng.",
            "Lists installed extensions on Chrome/Edge/Brave (all profiles) with their size, to find and remove heavy or unused ones."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = true,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trình duyệt", "Browser"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Profile", "Profile"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Extension", "Extension"), ReadOnly = true, FillWeight = 30 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Phiên bản", "Version"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 12 });
        grid.DataError += (_, e) => e.ThrowException = false;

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

        void PopulateGrid()
        {
            grid.Rows.Clear();
            long total = 0;
            foreach (var item in items)
            {
                total += item.SizeBytes;
                string status = item.Enabled ? Strings.T("Đang bật", "Enabled") : Strings.T("Đã tắt", "Disabled");
                int idx = grid.Rows.Add(false, item.BrowserName, item.ProfileName, item.Name, item.Version, status, FormatBytes(item.SizeBytes));
                grid.Rows[idx].Tag = item;
            }
            lblStatus.Text = Strings.T(
                $"Tìm thấy {items.Count} extension — tổng dung lượng {FormatBytes(total)}.",
                $"Found {items.Count} extensions — {FormatBytes(total)} total.");
        }

        async System.Threading.Tasks.Task RefreshListAsync()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét extension...", "Scanning extensions...");
            BusyIndicator.Show();
            try
            {
                items = await BrowserExtensionService.ScanAsync();
                if (root.IsDisposed) return;
                PopulateGrid();
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}");
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed) btnScan.Enabled = true;
            }
        }

        List<BrowserExtensionItem> CheckedItems()
        {
            var result = new List<BrowserExtensionItem>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is BrowserExtensionItem item)
                    result.Add(item);
            return result;
        }

        btnScan.Click += async (_, _) => await RefreshListAsync();

        btnOpenFolder.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count > 0 && grid.SelectedRows[0].Tag is BrowserExtensionItem item)
                OpenFolderInExplorer(item.ExtensionDir);
        };

        btnRemove.Click += async (_, _) =>
        {
            var selected = CheckedItems();
            if (selected.Count == 0) return;

            var runningProcesses = selected.SelectMany(i => i.ProcessNames).Distinct()
                .Where(p => BrowserCleanerService.IsBrowserRunning(new[] { p })).ToList();

            string warnRunning = runningProcesses.Count > 0
                ? Strings.T($"\n\nTrình duyệt đang chạy ({string.Join(", ", runningProcesses)}) sẽ được đóng lại trước khi gỡ.", $"\n\nRunning browser(s) ({string.Join(", ", runningProcesses)}) will be closed before removal.")
                : "";

            var confirm = MessageBox.Show(
                Strings.T($"Gỡ {selected.Count} extension đã chọn?{warnRunning}", $"Remove {selected.Count} selected extensions?{warnRunning}"),
                "Browser Extensions", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnRemove.Enabled = false;
            btnScan.Enabled = false;
            BusyIndicator.Show();
            int ok = 0, failed = 0;
            bool shouldRefresh = false;
            try
            {
                (ok, failed) = await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var procName in runningProcesses)
                        BrowserCleanerService.CloseBrowser(new[] { procName });

                    int removed = 0, err = 0;
                    foreach (var item in selected)
                    {
                        if (BrowserExtensionService.Remove(item)) removed++;
                        else err++;
                    }
                    return (removed, err);
                });
                if (root.IsDisposed) return;

                AppDataService.WriteLog("BrowserExtensions", "Remove", $"{ok} đã gỡ, {failed} thất bại");
                MessageBox.Show(
                    Strings.T($"Đã gỡ {ok} extension. Thất bại: {failed}.", $"Removed {ok} extensions. Failed: {failed}."),
                    "Browser Extensions", MessageBoxButtons.OK, failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

                shouldRefresh = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi gỡ extension: {ex.Message}", $"Removal error: {ex.Message}"), "Browser Extensions", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnRemove.Enabled = true;
                    btnScan.Enabled = true;
                }
            }

            if (shouldRefresh && !root.IsDisposed)
                await RefreshListAsync();
        };

        _ = RefreshListAsync();

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
