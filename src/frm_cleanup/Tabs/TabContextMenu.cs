using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabContextMenu
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var entries = new List<ContextMenuEntry>();

        var btnScan = Button(Strings.T("🔍 Quét", "🔍 Scan"), ButtonKind.Primary);
        var btnDelete = Button(Strings.T("🗑 Xóa mục đã chọn", "🗑 Delete Selected"), ButtonKind.Danger);
        var btnGroupSubmenu = Button(Strings.T("📁 Gộp menu con", "📁 Group Submenu"));
        var btnOpenBackups = Button(Strings.T("📂 Mở thư mục sao lưu", "📂 Open Backups Folder"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        var btnSaveMenu = Button(Strings.T("💾 Lưu menu chuột phải", "💾 Save Context Menu"), ButtonKind.Primary);
        btnSaveMenu.Width = 175;
        toolbar.Controls.AddRange(new Control[] { btnScan, btnDelete, btnGroupSubmenu, btnOpenBackups, btnSaveMenu });

        var txtSearch = new Guna2TextBox
        {
            PlaceholderText = Strings.T("🔍 Tìm kiếm theo tên, phạm vi, đích...", "🔍 Search by name, scope, target..."),
            Width = 320,
            Height = 32,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
            FocusedState = { BorderColor = Theme.Primary },
            Font = Theme.FontBase,
            Margin = new Padding(0, 2, 12, 4)
        };
        var filterBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 4)
        };
        filterBar.Controls.Add(txtSearch);

        var lblStatus = SectionLabel(Strings.T(
            "Dọn các mục rác trong menu chuột phải (Context Menu) do phần mềm cũ để lại. Mục đã xóa sẽ được sao lưu, có thể khôi phục ở tab Restore Center.",
            "Clean up leftover right-click context menu entries from old software. Deleted entries are backed up and can be restored from the Restore Center tab."));

        var chkAddScanMenu = CheckBox(
            Strings.T("Thêm \"Quét trùng lặp với WinClean\" vào menu chuột phải của thư mục", "Add \"Scan duplicates with WinClean\" to folder right-click menu"),
            ContextMenuCleanerService.IsScanMenuRegistered());
        var chkAddScanMenuRow = CheckBoxRow(chkAddScanMenu);
        bool revertingScanMenu = false;
        chkAddScanMenu.CheckedChanged += (_, _) =>
        {
            if (revertingScanMenu) return;
            bool ok = ContextMenuCleanerService.SetScanMenuRegistered(chkAddScanMenu.Checked);
            if (!ok)
            {
                revertingScanMenu = true;
                chkAddScanMenu.Checked = !chkAddScanMenu.Checked;
                revertingScanMenu = false;
                MessageBox.Show(
                    Strings.T("Không thể cập nhật menu chuột phải.", "Could not update the right-click menu."),
                    "Context Menu Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };

        var chkAddOpenAppMenu = CheckBox(
            Strings.T("Thêm \"Mở WinClean\" vào menu chuột phải của mọi file/thư mục/ổ đĩa", "Add \"Open WinClean\" to the right-click menu of every file/folder/drive"),
            ContextMenuCleanerService.IsOpenAppMenuRegistered());
        var chkAddOpenAppMenuRow = CheckBoxRow(chkAddOpenAppMenu);
        btnSaveMenu.Click += (_, _) =>
        {
            bool ok1 = ContextMenuCleanerService.SetScanMenuRegistered(chkAddScanMenu.Checked);
            bool ok2 = ContextMenuCleanerService.SetOpenAppMenuRegistered(chkAddOpenAppMenu.Checked);
            MessageBox.Show(
                ok1 && ok2
                    ? Strings.T("Đã lưu và cập nhật menu chuột phải thành công.", "Context menu saved and updated successfully.")
                    : Strings.T("Không thể cập nhật một số mục menu chuột phải.", "Could not update some context menu items."),
                "Context Menu Cleaner",
                MessageBoxButtons.OK,
                ok1 && ok2 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        };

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên mục", "Name"), ReadOnly = true, FillWeight = 26 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Phạm vi", "Scope"), ReadOnly = true, FillWeight = 16 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 14 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Nguồn", "Source"), ReadOnly = true, FillWeight = 12 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đích (DLL/Lệnh)", "Target (DLL/Command)"), ReadOnly = true, FillWeight = 32 });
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
            string q = txtSearch.Text.Trim();
            var filtered = string.IsNullOrEmpty(q)
                ? entries
                : entries.Where(e =>
                    e.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.Scope.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.Target.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    e.RegPath.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var e in filtered)
            {
                string type = e.IsHandler ? Strings.T("Trình xử lý (shellex)", "Handler (shellex)") : Strings.T("Lệnh menu", "Menu command");
                int idx = grid.Rows.Add(false, e.Name, e.Scope, type, e.Source, e.Target);
                var row = grid.Rows[idx];
                row.Tag = new List<ContextMenuEntry> { e };
                if (e.IsSystem)
                {
                    row.Cells[0].ReadOnly = true;
                    row.Cells[0].ToolTipText = Strings.T("Mục của Windows — không thể chọn để xóa.", "Windows system entry — cannot be selected for deletion.");
                    row.DefaultCellStyle.BackColor = Theme.CardBg;
                    foreach (DataGridViewCell cell in row.Cells)
                        cell.Style.ForeColor = Theme.StatusBarText;
                }
            }
            lblStatus.Text = string.IsNullOrEmpty(q)
                ? Strings.T($"Tìm thấy {entries.Count} mục trong menu chuột phải.", $"Found {entries.Count} context menu entries.")
                : Strings.T($"Hiển thị {grid.Rows.Count} / {entries.Count} mục.", $"Showing {grid.Rows.Count} / {entries.Count} entries.");
        }

        txtSearch.TextChanged += (_, _) => PopulateGrid();

        void ScanNow()
        {
            btnScan.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét...", "Scanning...");
            Application.DoEvents();
            try
            {
                entries = ContextMenuCleanerService.Scan();
                PopulateGrid();
            }
            finally
            {
                btnScan.Enabled = true;
            }
        }

        btnScan.Click += (_, _) => ScanNow();
        btnOpenBackups.Click += (_, _) => OpenFolderInExplorer(ContextMenuCleanerService.BackupDirectory);

        btnDelete.Click += (_, _) =>
        {
            var toDelete = new List<ContextMenuEntry>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Cells[0].Value is true && row.Tag is List<ContextMenuEntry> list)
                {
                    foreach (var entry in list)
                    {
                        if (!entry.IsSystem) toDelete.Add(entry);
                    }
                }
            }
            if (toDelete.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T($"Xóa {toDelete.Count} mục đã chọn khỏi menu chuột phải? Sẽ được sao lưu trước khi xóa.", $"Delete {toDelete.Count} selected context menu entries? They will be backed up first."),
                "Context Menu Cleaner",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            int ok = 0, fail = 0;
            foreach (var e in toDelete)
            {
                string? backup = ContextMenuCleanerService.BackupAndDelete(e);
                if (backup != null)
                {
                    AppDataService.WriteLog("ContextMenu", "Delete", $"{e.Name} ({e.RegPath})");
                    ok++;
                }
                else
                {
                    fail++;
                }
            }

            bool restarted = ok > 0 && ContextMenuCleanerService.RestartExplorer($"deleted {ok} entries");
            string restartNote = ok > 0
                ? (restarted
                    ? Strings.T(" Đã tự động khởi động lại Explorer.", " Explorer has been restarted automatically.")
                    : Strings.T(" Không thể tự khởi động lại Explorer, hãy thử restart thủ công.", " Could not restart Explorer automatically; please restart it manually."))
                : "";

            MessageBox.Show(
                Strings.T($"Đã xóa {ok} mục. Thất bại: {fail}.", $"Deleted {ok} entries. Failed: {fail}.") + restartNote,
                "Context Menu Cleaner",
                MessageBoxButtons.OK,
                fail > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            ScanNow();
        };

        btnGroupSubmenu.Click += (_, _) =>
        {
            var toGroup = new List<ContextMenuEntry>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Cells[0].Value is true && row.Tag is List<ContextMenuEntry> list)
                {
                    foreach (var entry in list)
                    {
                        if (!entry.IsSystem && !entry.IsHandler)
                            toGroup.Add(entry);
                    }
                }
            }

            if (toGroup.Count < 2)
            {
                MessageBox.Show(
                    Strings.T(
                        "Vui lòng tick chọn ít nhất 2 mục loại 'Lệnh menu' (Menu command) để gộp thành menu con.",
                        "Please select at least 2 'Menu command' entries to group into a submenu."),
                    "Context Menu Cleaner",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            string? groupName = Microsoft.VisualBasic.Interaction.InputBox(
                Strings.T("Nhập tên menu con (ví dụ: VLC media player):", "Enter submenu name (e.g. VLC media player):"),
                Strings.T("Gộp thành menu con", "Group into Submenu"),
                toGroup[0].Name);

            if (string.IsNullOrWhiteSpace(groupName)) return;

            var (grouped, failed) = ContextMenuCleanerService.GroupIntoSubmenu(toGroup, groupName);
            bool restarted = grouped > 0 && ContextMenuCleanerService.RestartExplorer($"grouped {grouped} entries");
            string restartNote = grouped > 0
                ? (restarted
                    ? Strings.T(" Đã tự động khởi động lại Explorer.", " Explorer has been restarted automatically.")
                    : Strings.T(" Không thể tự khởi động lại Explorer, hãy thử restart thủ công.", " Could not restart Explorer automatically; please restart it manually."))
                : "";

            MessageBox.Show(
                Strings.T($"Đã gộp {grouped} mục vào menu con \"{groupName}\". Thất bại: {failed}.", $"Grouped {grouped} entries into \"{groupName}\". Failed: {failed}.") + restartNote,
                "Context Menu Cleaner",
                MessageBoxButtons.OK,
                failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            ScanNow();
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(filterBar);
        root.Controls.Add(chkAddOpenAppMenuRow);
        root.Controls.Add(chkAddScanMenuRow);
        root.Controls.Add(toolbar);

        root.VisibleChanged += (_, _) =>
        {
            if (root.Visible && entries.Count == 0) ScanNow();
        };

        return root;
    }
}
