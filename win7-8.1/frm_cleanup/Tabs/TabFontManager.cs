using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFontManager
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var fonts = new List<FontEntry>();

        var btnScan = Button(Strings.T("🔍 Quét font", "🔍 Scan Fonts"), ButtonKind.Primary);
        var btnRemove = Button(Strings.T("🗑 Xóa font trùng lặp đã chọn", "🗑 Remove Selected Duplicates"), ButtonKind.Danger);
        var btnOpenFolder = Button(Strings.T("📂 Mở thư mục Fonts", "📂 Open Fonts Folder"));
        var chkDuplicatesOnly = CheckBox(Strings.T("Chỉ hiện font trùng lặp", "Show duplicates only"), false);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnRemove, btnOpenFolder, chkDuplicatesOnly });

        var lblStatus = SectionLabel(Strings.T(
            "Liệt kê font đã cài và phát hiện font bị cài trùng lặp (cùng nội dung file) để gỡ bớt, giúp các app load font nhanh hơn. Font lõi của Windows (Segoe UI, Arial...) được bảo vệ, không thể xóa.",
            "Lists installed fonts and detects truly duplicate font files to remove, helping apps load fonts faster. Core Windows fonts (Segoe UI, Arial...) are protected and cannot be removed."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên font", "Font Name"), ReadOnly = true, FillWeight = 32 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Dung lượng", "Size"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 18 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn file", "File Path"), ReadOnly = true, FillWeight = 32 });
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
            string[] units = { "B", "KB", "MB" };
            int i = 0;
            while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
            return $"{b:F0} {units[i]}";
        }

        string StatusLabel(FontEntry f) => f.IsProtected
            ? Strings.T("🔒 Bảo vệ", "🔒 Protected")
            : f.IsDuplicate
                ? Strings.T("🟡 Trùng lặp", "🟡 Duplicate")
                : Strings.T("✅ Đang dùng", "✅ In use");

        void PopulateGrid()
        {
            grid.Rows.Clear();
            var list = chkDuplicatesOnly.Checked ? fonts.Where(f => f.IsDuplicate).ToList() : fonts;

            foreach (var f in list)
            {
                bool checkable = f.IsDuplicate && !f.IsProtected;
                int idx = grid.Rows.Add(checkable, f.Name, FormatSize(f.SizeBytes), StatusLabel(f), f.FilePath);
                grid.Rows[idx].Tag = f;
                grid.Rows[idx].Cells[0].ReadOnly = !checkable;
                if (f.IsDuplicate && !f.IsProtected)
                    foreach (DataGridViewCell cell in grid.Rows[idx].Cells)
                        cell.Style.ForeColor = Theme.Warning;
            }

            int dupCount = fonts.Count(f => f.IsDuplicate);
            lblStatus.Text = Strings.T(
                $"Tìm thấy {fonts.Count} font, trong đó {dupCount} font trùng lặp có thể xóa an toàn.",
                $"Found {fonts.Count} fonts, {dupCount} of which are safe-to-remove duplicates.");
        }

        async System.Threading.Tasks.Task RefreshListAsync()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét font đã cài...", "Scanning installed fonts...");
            BusyIndicator.Show();
            try
            {
                fonts = await FontManagerService.ScanAsync();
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

        btnScan.Click += async (_, _) => await RefreshListAsync();
        chkDuplicatesOnly.CheckedChanged += (_, _) => PopulateGrid();

        btnOpenFolder.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start("explorer.exe", Environment.GetFolderPath(Environment.SpecialFolder.Fonts)); } catch { }
        };

        btnRemove.Click += async (_, _) =>
        {
            var toRemove = new List<FontEntry>();
            foreach (DataGridViewRow row in grid.Rows)
                if (row.Cells[0].Value is true && row.Tag is FontEntry f)
                    toRemove.Add(f);

            if (toRemove.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Xóa {toRemove.Count} font trùng lặp đã chọn? Không thể hoàn tác.", $"Remove {toRemove.Count} selected duplicate fonts? This cannot be undone."),
                "Font Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            btnRemove.Enabled = false;
            btnScan.Enabled = false;
            BusyIndicator.Show();
            bool shouldRefresh = false;
            try
            {
                var (done, failed) = await System.Threading.Tasks.Task.Run(() =>
                {
                    int ok = 0, err = 0;
                    foreach (var f in toRemove)
                    {
                        if (FontManagerService.RemoveFont(f))
                        {
                            ok++;
                            AppDataService.WriteLog("FontManager", "Remove", f.Name);
                        }
                        else err++;
                    }
                    return (ok, err);
                });
                if (root.IsDisposed) return;

                MessageBox.Show(
                    Strings.T($"Đã xóa {done} font. Thất bại: {failed}.", $"Removed {done} fonts. Failed: {failed}."),
                    "Font Manager", MessageBoxButtons.OK, failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                shouldRefresh = true;
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi xóa font: {ex.Message}", $"Error removing fonts: {ex.Message}"), "Font Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
