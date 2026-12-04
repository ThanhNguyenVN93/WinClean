using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabBrowserCleaner
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<BrowserCleanItem>();

        var btnScan = Button(Strings.T("🔍 Quét trình duyệt", "🔍 Scan Browsers"), ButtonKind.Primary);
        var btnClean = Button(Strings.T("🧹 Dọn mục đã chọn", "🧹 Clean Selected"), ButtonKind.Danger);
        var btnSelectAll = Button(Strings.T("☑ Chọn tất cả", "☑ Select All"));
        var btnSelectSafe = Button(Strings.T("⭐ Chọn an toàn (trừ Cookie)", "⭐ Select Safe (excl. Cookies)"));
        var btnDeselectAll = Button(Strings.T("☐ Bỏ chọn tất cả", "☐ Deselect All"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnClean, btnSelectAll, btnSelectSafe, btnDeselectAll });

        var lblStatus = SectionLabel(Strings.T(
            "Dọn Cache, Cookie, Lịch sử, Tự động điền và Phiên làm việc của Chrome/Edge/Brave/Firefox — quét tất cả profile. Cookie sẽ đăng xuất các trang web.",
            "Clean Cache, Cookies, History, Autofill, and Session for Chrome/Edge/Brave/Firefox — scans all profiles. Cookies will log you out of websites."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trình duyệt", "Browser"), ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Profile", "Profile"), ReadOnly = true, FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Mục", "Item"), ReadOnly = true, FillWeight = 36 });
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

        static string FormatSize(long bytes)
        {
            double b = bytes;
            string[] units = { "B", "KB", "MB", "GB" };
            int i = 0;
            while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
            return $"{b:F1} {units[i]}";
        }

        void PopulateGrid()
        {
            grid.Rows.Clear();
            long total = 0;
            foreach (var item in items)
            {
                total += item.SizeBytes;
                bool defaultChecked = item.Category != BrowserCleanCategory.Cookies;
                int idx = grid.Rows.Add(defaultChecked, item.BrowserName, item.ProfileName, item.CategoryLabel, FormatSize(item.SizeBytes));
                grid.Rows[idx].Tag = item;
            }
            lblStatus.Text = Strings.T(
                $"Tìm thấy {items.Count} mục có thể dọn — tổng {FormatSize(total)}.",
                $"Found {items.Count} cleanable items — {FormatSize(total)} total.");
        }

        async System.Threading.Tasks.Task RefreshListAsync()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét trình duyệt...", "Scanning browsers...");
            BusyIndicator.Show();
            try
            {
                items = await BrowserCleanerService.ScanAsync();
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

        List<BrowserCleanItem> CheckedItems()
        {
            var result = new List<BrowserCleanItem>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is BrowserCleanItem item)
                    result.Add(item);
            return result;
        }

        btnScan.Click += async (_, _) => await RefreshListAsync();

        btnSelectAll.Click += (_, _) => { foreach (DataGridViewRow row in grid.Rows) row.Cells[0].Value = true; };
        btnDeselectAll.Click += (_, _) => { foreach (DataGridViewRow row in grid.Rows) row.Cells[0].Value = false; };
        btnSelectSafe.Click += (_, _) =>
        {
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Tag is BrowserCleanItem item)
                    row.Cells[0].Value = item.Category != BrowserCleanCategory.Cookies;
        };

        btnClean.Click += async (_, _) =>
        {
            var selected = CheckedItems();
            if (selected.Count == 0) return;

            var runningProcesses = selected.SelectMany(i => i.ProcessNames).Distinct()
                .Where(p => BrowserCleanerService.IsBrowserRunning(new[] { p })).ToList();

            string warnRunning = runningProcesses.Count > 0
                ? Strings.T($"\n\nTrình duyệt đang chạy ({string.Join(", ", runningProcesses)}) sẽ được đóng lại trước khi dọn.", $"\n\nRunning browser(s) ({string.Join(", ", runningProcesses)}) will be closed before cleaning.")
                : "";

            var confirm = MessageBox.Show(
                Strings.T($"Dọn {selected.Count} mục đã chọn?{warnRunning}", $"Clean {selected.Count} selected items?{warnRunning}"),
                "Browser Cleaner", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnClean.Enabled = false;
            btnScan.Enabled = false;
            BusyIndicator.Show();
            bool shouldRefresh = false;
            try
            {
                var (freed, failed) = await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var procName in runningProcesses)
                        BrowserCleanerService.CloseBrowser(new[] { procName });
                    return BrowserCleanerService.CleanItems(selected);
                });
                if (root.IsDisposed) return;

                AppDataService.WriteLog("BrowserCleaner", "Clean", $"{selected.Count} items, {FormatSize(freed)} freed, {failed} failed");
                MessageBox.Show(
                    Strings.T($"Đã giải phóng {FormatSize(freed)}. Thất bại: {failed}.", $"Freed {FormatSize(freed)}. Failed: {failed}."),
                    "Browser Cleaner", MessageBoxButtons.OK, failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

                shouldRefresh = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi dọn: {ex.Message}", $"Clean error: {ex.Message}"), "Browser Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                BusyIndicator.Hide();
                if (!root.IsDisposed)
                {
                    btnClean.Enabled = true;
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
