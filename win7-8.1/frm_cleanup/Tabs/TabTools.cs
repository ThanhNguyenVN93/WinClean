using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabTools
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<InvalidShortcutItem>();
        bool isPopulating = false;
        var cts = new CancellationTokenSource();
        root.Disposed += (_, _) => { try { cts.Cancel(); } catch { } cts.Dispose(); };

        var btnScan = Button(Strings.T("🔍 Quét Shortcut lỗi", "🔍 Scan Shortcuts"), ButtonKind.Primary);
        var btnFix = Button(Strings.T("🗑 Xóa đã chọn", "🗑 Delete Selected"), ButtonKind.Danger, enabled: false);
        var btnSelectAll = Button(Strings.T("☑ Chọn hết", "☑ Select All"), enabled: false);
        var btnDeselectAll = Button(Strings.T("☐ Bỏ chọn", "☐ Deselect All"), enabled: false);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnFix, btnSelectAll, btnDeselectAll });

        var lblStatus = SectionLabel(Strings.T("Quét shortcut hỏng trên Desktop / Start Menu.", "Scan broken shortcuts on Desktop / Start Menu."));

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", Width = 32, AutoSizeMode = DataGridViewAutoSizeColumnMode.None };
        var colName = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên Shortcut", "Shortcut Name"), ReadOnly = true, FillWeight = 22 };
        var colTarget = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đích bị mất", "Missing Target"), ReadOnly = true, FillWeight = 38 };
        var colPath = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn .lnk", "Shortcut Path"), ReadOnly = true, FillWeight = 40 };
        grid.Columns.AddRange(colCheck, colName, colTarget, colPath);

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

        void RefreshButtons()
        {
            bool anySelected = items.Any(i => i.IsSelected);
            btnFix.Enabled = anySelected;
            btnSelectAll.Enabled = items.Count > 0;
            btnDeselectAll.Enabled = items.Count > 0;
        }

        void PopulateGrid()
        {
            isPopulating = true;
            try
            {
                grid.Rows.Clear();
                foreach (var item in items)
                {
                    int idx = grid.Rows.Add(item.IsSelected, item.Name, item.TargetPath, item.ShortcutPath);
                    grid.Rows[idx].Tag = item;
                }
            }
            finally { isPopulating = false; }
            RefreshButtons();
        }

        grid.CellValueChanged += (_, e) =>
        {
            if (isPopulating || e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count) return;
            if (grid.Rows[e.RowIndex].Tag is InvalidShortcutItem item)
            {
                item.IsSelected = grid.Rows[e.RowIndex].Cells[0].Value is true;
                RefreshButtons();
            }
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty) grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        btnSelectAll.Click += (_, _) => { foreach (var i in items) i.IsSelected = true; PopulateGrid(); };
        btnDeselectAll.Click += (_, _) => { foreach (var i in items) i.IsSelected = false; PopulateGrid(); };

        btnScan.Click += async (_, _) =>
        {
            btnScan.Enabled = false;
            btnFix.Enabled = false;
            btnSelectAll.Enabled = false;
            btnDeselectAll.Enabled = false;
            grid.Enabled = false;
            lblStatus.Text = Strings.T("Đang quét shortcut...", "Scanning shortcuts...");
            try
            {
                items = await SystemToolsService.ScanInvalidShortcutsAsync(cts.Token);
                if (root.IsDisposed) return;
                PopulateGrid();
                lblStatus.Text = Strings.T($"Tìm thấy {items.Count} shortcut lỗi.", $"Found {items.Count} invalid shortcuts.");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnSelectAll.Enabled = items.Count > 0;
                    btnDeselectAll.Enabled = items.Count > 0;
                    grid.Enabled = true;
                    RefreshButtons();
                }
            }
        };

        btnFix.Click += async (_, _) =>
        {
            var selected = items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0) return;

            btnFix.Enabled = false;
            btnScan.Enabled = false;
            btnSelectAll.Enabled = false;
            btnDeselectAll.Enabled = false;
            grid.Enabled = false;
            try
            {
                var (deleted, failed) = await SystemToolsService.DeleteShortcutsAsync(selected);
                if (root.IsDisposed) return;

                var deletedSet = selected.Where(s => !System.IO.File.Exists(s.ShortcutPath)).ToHashSet();
                items.RemoveAll(i => deletedSet.Contains(i));
                PopulateGrid();
                AppDataService.WriteLog("Shortcuts", "Delete", $"Deleted {deleted}, Failed {failed}");
                lblStatus.Text = Strings.T($"Đã xóa {deleted} shortcut lỗi (lỗi: {failed}).", $"Deleted {deleted} invalid shortcuts (failed: {failed}).");
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi xóa: {ex.Message}", $"Delete error: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnSelectAll.Enabled = items.Count > 0;
                    btnDeselectAll.Enabled = items.Count > 0;
                    grid.Enabled = true;
                    RefreshButtons();
                }
            }
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
