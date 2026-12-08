using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabRegistryFinder
{
    public static Panel Build()
    {
        var results = new List<RegistryFinderResult>();
        CancellationTokenSource? searchCts = null;
        bool isSearching = false;
        bool isPopulating = false;

        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        root.Disposed += (_, _) =>
        {
            try { searchCts?.Cancel(); } catch { }
            searchCts?.Dispose();
        };

        // Search bar row
        var txtQuery = new Guna2TextBox
        {
            PlaceholderText = Strings.T("Nhập từ khóa cần tìm (ví dụ: Kaspersky, CLSID, ...)", "Enter search keyword (e.g. Kaspersky, CLSID, ...)"),
            Width = 380,
            Height = 36,
            BorderRadius = 8,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
            FocusedState = { BorderColor = Theme.Primary },
            Font = Theme.FontBase,
            Margin = new Padding(0, 0, 8, 6)
        };

        var btnFind = Button(Strings.T("🔍 Tìm kiếm", "🔍 Find"), ButtonKind.Primary);
        var btnStop = Button(Strings.T("⏹ Dừng", "⏹ Stop"), ButtonKind.Danger, enabled: false);
        var btnOpenRegedit = Button(Strings.T("📂 Mở RegEdit", "📂 Open in RegEdit"), ButtonKind.Default, enabled: false);
        var btnExport = Button(Strings.T("💾 Xuất", "💾 Export"), ButtonKind.Default, enabled: false);
        var btnDelete = Button(Strings.T("🗑️ Xóa đã chọn", "🗑️ Delete Selected"), ButtonKind.Danger, enabled: false);
        var btnSelectAll = Button(Strings.T("☑ Chọn tất cả", "☑ Select All"), enabled: false);
        var btnDeselectAll = Button(Strings.T("☐ Bỏ chọn", "☐ Deselect All"), enabled: false);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[]
        {
            txtQuery, btnFind, btnStop, btnOpenRegedit, btnExport, btnDelete, btnSelectAll, btnDeselectAll
        });

        // Options row (Hives + Scope + Match options)
        var chkHkcr = new CheckBox { Text = "HKCR", Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkHkcu = new CheckBox { Text = "HKCU", Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkHklm = new CheckBox { Text = "HKLM", Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkHku = new CheckBox { Text = "HKU", Checked = false, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkHkcc = new CheckBox { Text = "HKCC", Checked = false, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 18, 4) };

        var chkKeys = new CheckBox { Text = Strings.T("Khóa (Keys)", "Keys"), Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkValNames = new CheckBox { Text = Strings.T("Tên giá trị", "Value Names"), Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkValData = new CheckBox { Text = Strings.T("Dữ liệu", "Value Data"), Checked = true, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 18, 4) };

        var chkMatchCase = new CheckBox { Text = Strings.T("Phân biệt hoa/thường", "Match Case"), Checked = false, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 10, 4) };
        var chkWholeWord = new CheckBox { Text = Strings.T("Khớp chính xác", "Exact Match"), Checked = false, AutoSize = true, ForeColor = Theme.TitleText, Font = Theme.FontBase, Margin = new Padding(0, 4, 0, 4) };

        var optionsPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        optionsPanel.Controls.AddRange(new Control[]
        {
            chkHkcr, chkHkcu, chkHklm, chkHku, chkHkcc,
            chkKeys, chkValNames, chkValData,
            chkMatchCase, chkWholeWord
        });

        // Stats row
        var lblMatchesNum = StatNumberLabel("0", Theme.Primary);
        var lblScannedNum = StatNumberLabel("0", Theme.MutedText);
        var lblSelectedNum = StatNumberLabel("0", Theme.Success);

        var statsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 76,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(0, 4, 0, 10)
        };
        for (int i = 0; i < 3; i++) statsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        statsRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        statsRow.Controls.Add(StatCard(lblMatchesNum, Strings.T("Kết quả tìm thấy", "Matches Found")), 0, 0);
        statsRow.Controls.Add(StatCard(lblScannedNum, Strings.T("Khóa đã quét", "Keys Scanned")), 1, 0);
        statsRow.Controls.Add(StatCard(lblSelectedNum, Strings.T("Đã chọn", "Selected")), 2, 0);

        var lblStatus = SectionLabel(Strings.T("Nhập từ khóa và nhấn Tìm kiếm.", "Enter a keyword and click Find."));

        // Results Grid
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            RowHeadersVisible = false,
            EnableHeadersVisualStyles = false
        };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "colCheck", HeaderText = "", Width = 36, ReadOnly = false });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colKey", HeaderText = Strings.T("Đường dẫn khóa (Key Path)", "Key Path"), FillWeight = 42, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colValName", HeaderText = Strings.T("Tên giá trị", "Value Name"), FillWeight = 18, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colType", HeaderText = Strings.T("Loại", "Type"), FillWeight = 12, ReadOnly = true });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "colData", HeaderText = Strings.T("Dữ liệu", "Data"), FillWeight = 28, ReadOnly = true });

        void UpdateSelectionButtons()
        {
            int checkedCount = 0;
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Cells["colCheck"].Value is true)
                    checkedCount++;
            }
            lblSelectedNum.Text = checkedCount.ToString("N0");
            btnDelete.Enabled = !isSearching && checkedCount > 0;
            btnOpenRegedit.Enabled = grid.CurrentRow != null || checkedCount > 0;
        }

        grid.CellValueChanged += (_, e) =>
        {
            if (isPopulating || e.RowIndex < 0 || e.ColumnIndex != 0) return;
            UpdateSelectionButtons();
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell?.ColumnIndex == 0)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.SelectionChanged += (_, _) =>
        {
            btnOpenRegedit.Enabled = grid.CurrentRow != null;
        };

        RegistryFinderResult? GetActiveResult()
        {
            if (grid.CurrentRow != null && grid.CurrentRow.Index >= 0 && grid.CurrentRow.Index < results.Count)
                return results[grid.CurrentRow.Index];
            return null;
        }

        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < results.Count)
                RegistryFinderService.OpenInRegEdit(results[e.RowIndex].FullKeyPath);
        };

        // Context menu on grid
        var ctxMenu = new ContextMenuStrip();
        var mnuOpenRegedit = new ToolStripMenuItem(Strings.T("📂 Mở trong RegEdit", "📂 Open in RegEdit"));
        var mnuCopyKey = new ToolStripMenuItem(Strings.T("📋 Sao chép đường dẫn khóa", "📋 Copy Key Path"));
        var mnuCopyData = new ToolStripMenuItem(Strings.T("📋 Sao chép dữ liệu", "📋 Copy Value Data"));
        ctxMenu.Items.AddRange(new ToolStripItem[] { mnuOpenRegedit, mnuCopyKey, mnuCopyData });

        mnuOpenRegedit.Click += (_, _) =>
        {
            var r = GetActiveResult();
            if (r != null) RegistryFinderService.OpenInRegEdit(r.FullKeyPath);
        };
        mnuCopyKey.Click += (_, _) =>
        {
            var r = GetActiveResult();
            if (r != null) Clipboard.SetText(r.FullKeyPath);
        };
        mnuCopyData.Click += (_, _) =>
        {
            var r = GetActiveResult();
            if (r != null && !string.IsNullOrEmpty(r.ValueData)) Clipboard.SetText(r.ValueData);
        };
        grid.ContextMenuStrip = ctxMenu;

        async Task StartSearchAsync()
        {
            string query = txtQuery.Text.Trim();
            if (string.IsNullOrEmpty(query))
            {
                MessageBox.Show(
                    Strings.T("Vui lòng nhập từ khóa cần tìm.", "Please enter a search keyword."),
                    "Registry Finder",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            if (!chkHkcr.Checked && !chkHkcu.Checked && !chkHklm.Checked && !chkHku.Checked && !chkHkcc.Checked)
            {
                MessageBox.Show(
                    Strings.T("Vui lòng chọn ít nhất một nhánh Registry (HKCR, HKCU, HKLM...).", "Please select at least one Registry hive."),
                    "Registry Finder",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            isSearching = true;
            results.Clear();
            grid.Rows.Clear();
            lblMatchesNum.Text = "0";
            lblScannedNum.Text = "0";
            lblSelectedNum.Text = "0";
            btnFind.Enabled = false;
            btnStop.Enabled = true;
            btnExport.Enabled = false;
            btnDelete.Enabled = false;
            btnSelectAll.Enabled = false;
            btnDeselectAll.Enabled = false;
            btnOpenRegedit.Enabled = false;

            searchCts?.Cancel();
            searchCts?.Dispose();
            searchCts = new CancellationTokenSource();
            var ct = searchCts.Token;

            var options = new RegistryFinderOptions
            {
                Query = query,
                MatchCase = chkMatchCase.Checked,
                WholeWord = chkWholeWord.Checked,
                SearchKeys = chkKeys.Checked,
                SearchValueNames = chkValNames.Checked,
                SearchValueData = chkValData.Checked,
                IncludeHkcr = chkHkcr.Checked,
                IncludeHkcu = chkHkcu.Checked,
                IncludeHklm = chkHklm.Checked,
                IncludeHku = chkHku.Checked,
                IncludeHkcc = chkHkcc.Checked
            };

            var progress = new Progress<RegistryFinderProgress>(p =>
            {
                if (root.IsDisposed) return;
                lblScannedNum.Text = p.KeysScanned.ToString("N0");
                lblMatchesNum.Text = p.MatchesFound.ToString("N0");
                if (!string.IsNullOrEmpty(p.CurrentKey))
                {
                    string shortKey = p.CurrentKey.Length > 90 ? p.CurrentKey[..87] + "..." : p.CurrentKey;
                    lblStatus.Text = Strings.T($"Đang quét: {shortKey}", $"Scanning: {shortKey}");
                }
            });

            try
            {
                var found = await Task.Run(() =>
                    RegistryFinderService.Search(options, null, progress, ct), ct);

                if (root.IsDisposed) return;

                results.AddRange(found);
                isPopulating = true;
                grid.SuspendLayout();
                foreach (var item in results)
                {
                    grid.Rows.Add(false, item.FullKeyPath, item.ValueName, item.ValueKind, item.ValueData);
                }
                grid.ResumeLayout();
                isPopulating = false;

                lblMatchesNum.Text = results.Count.ToString("N0");
                lblStatus.Text = ct.IsCancellationRequested
                    ? Strings.T($"Đã dừng tìm kiếm. Tìm thấy {results.Count:N0} kết quả.", $"Search stopped. Found {results.Count:N0} matches.")
                    : Strings.T($"Hoàn tất! Tìm thấy {results.Count:N0} kết quả.", $"Done! Found {results.Count:N0} matches.");
            }
            catch (OperationCanceledException)
            {
                lblStatus.Text = Strings.T("Đã hủy tìm kiếm.", "Search cancelled.");
            }
            finally
            {
                isSearching = false;
                if (!root.IsDisposed)
                {
                    btnFind.Enabled = true;
                    btnStop.Enabled = false;
                    btnExport.Enabled = results.Count > 0;
                    btnSelectAll.Enabled = results.Count > 0;
                    btnDeselectAll.Enabled = results.Count > 0;
                    UpdateSelectionButtons();
                }
            }
        }

        btnFind.Click += async (_, _) => await StartSearchAsync();
        txtQuery.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !isSearching)
            {
                e.SuppressKeyPress = true;
                await StartSearchAsync();
            }
        };
        btnStop.Click += (_, _) =>
        {
            try { searchCts?.Cancel(); } catch { }
            btnStop.Enabled = false;
        };
        btnOpenRegedit.Click += (_, _) =>
        {
            var r = GetActiveResult();
            if (r != null) RegistryFinderService.OpenInRegEdit(r.FullKeyPath);
        };
        btnExport.Click += (_, _) =>
        {
            if (results.Count == 0) return;

            var exportItems = new List<RegistryFinderResult>();
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                if (grid.Rows[i].Cells["colCheck"].Value is true && i < results.Count)
                    exportItems.Add(results[i]);
            }
            if (exportItems.Count == 0)
                exportItems.AddRange(results);

            using var sfd = new SaveFileDialog
            {
                Title = Strings.T("Xuất kết quả tìm kiếm Registry", "Export Registry Search Results"),
                Filter = "Registry File (*.reg)|*.reg|CSV File (*.csv)|*.csv",
                FileName = $"regfinder_{DateTime.Now:yyyyMMdd_HHmmss}"
            };

            if (sfd.ShowDialog() != DialogResult.OK) return;

            bool ok = sfd.FilterIndex == 2 || sfd.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                ? RegistryFinderService.ExportToCsv(exportItems, sfd.FileName)
                : RegistryFinderService.ExportToReg(exportItems, sfd.FileName);

            lblStatus.Text = ok
                ? Strings.T($"Đã xuất {exportItems.Count} mục ra: {sfd.FileName}", $"Exported {exportItems.Count} items to: {sfd.FileName}")
                : Strings.T("Lỗi khi xuất file.", "Failed to export file.");

            if (ok)
            {
                MessageBox.Show(
                    Strings.T($"Đã xuất thành công {exportItems.Count} mục!", $"Successfully exported {exportItems.Count} items!"),
                    "Registry Finder",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        };
        btnSelectAll.Click += (_, _) =>
        {
            isPopulating = true;
            foreach (DataGridViewRow row in grid.Rows)
                row.Cells["colCheck"].Value = true;
            isPopulating = false;
            UpdateSelectionButtons();
        };
        btnDeselectAll.Click += (_, _) =>
        {
            isPopulating = true;
            foreach (DataGridViewRow row in grid.Rows)
                row.Cells["colCheck"].Value = false;
            isPopulating = false;
            UpdateSelectionButtons();
        };
        btnDelete.Click += (_, _) =>
        {
            var selectedIndices = new List<int>();
            var selectedItems = new List<RegistryFinderResult>();
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                if (grid.Rows[i].Cells["colCheck"].Value is true && i < results.Count)
                {
                    selectedIndices.Add(i);
                    selectedItems.Add(results[i]);
                }
            }

            if (selectedItems.Count == 0) return;

            var confirm = MessageBox.Show(
                Strings.T(
                    $"Bạn có chắc muốn xóa {selectedItems.Count} mục Registry đã chọn?\nHệ thống sẽ tự động sao lưu (.reg) trước khi xóa.",
                    $"Are you sure you want to delete {selectedItems.Count} selected Registry items?\nA .reg backup will be created automatically."),
                "Registry Finder",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm != DialogResult.Yes) return;

            var (deleted, failed, backupPath) = RegistryFinderService.DeleteResults(selectedItems);

            // Remove deleted rows from grid & results in reverse order
            for (int i = selectedIndices.Count - 1; i >= 0; i--)
            {
                int idx = selectedIndices[i];
                grid.Rows.RemoveAt(idx);
                results.RemoveAt(idx);
            }

            lblMatchesNum.Text = results.Count.ToString("N0");
            UpdateSelectionButtons();

            string msg = Strings.T(
                $"Đã xóa {deleted} mục" + (failed > 0 ? $", lỗi {failed} mục." : ".") +
                (backupPath != null ? $"\nFile sao lưu: {backupPath}" : ""),
                $"Deleted {deleted} items" + (failed > 0 ? $", failed {failed}." : ".") +
                (backupPath != null ? $"\nBackup: {backupPath}" : ""));

            lblStatus.Text = Strings.T($"Đã xóa {deleted} mục.", $"Deleted {deleted} items.");
            MessageBox.Show(msg, "Registry Finder", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };

        var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };
        gridWrap.Controls.Add(grid);

        root.Controls.Add(gridWrap);
        root.Controls.Add(lblStatus);
        root.Controls.Add(statsRow);
        root.Controls.Add(optionsPanel);
        root.Controls.Add(toolbar);

        return root;
    }

    private static Label StatNumberLabel(string text, Color color) => new()
    {
        Text = text,
        Font = Theme.FontStatNumber,
        ForeColor = color,
        Dock = DockStyle.Top,
        Height = 32,
        TextAlign = ContentAlignment.MiddleCenter
    };

    private static Guna2Panel StatCard(Label numLabel, string label)
    {
        var card = Card();
        card.Padding = new Padding(8);
        card.Margin = new Padding(4, 0, 4, 0);
        var lbl = new Label
        {
            Text = label,
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.TopCenter
        };
        card.Controls.Add(lbl);
        card.Controls.Add(numLabel);
        return card;
    }
}
