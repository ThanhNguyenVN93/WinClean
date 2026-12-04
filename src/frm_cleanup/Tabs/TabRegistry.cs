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

internal static class TabRegistry
{
    internal static event Action<int>? IssueCountChanged;

    public static Panel Build()
    {
        var issues = new List<RegistryIssue>();
        int fixedCount = 0;
        bool isPopulating = false;

        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        root.Disposed += (_, _) =>
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        };

        var btnScan = Button(Strings.T("🔍 Quét", "🔍 Scan"), ButtonKind.Primary);
        var btnFix = Button(Strings.T("🔧 Sao lưu && Sửa", "🔧 Backup && Fix"), ButtonKind.Default, enabled: false);
        var btnBackup = Button(Strings.T("💾 Sao lưu", "💾 Backup"), ButtonKind.Default, enabled: false);
        var btnUndo = Button(Strings.T("↩️ Hoàn tác", "↩️ Undo"), ButtonKind.Danger, enabled: false);
        var btnSelectAll = Button(Strings.T("☑ Chọn tất cả", "☑ Select All"), enabled: false);
        var btnDeselectAll = Button(Strings.T("☐ Bỏ chọn tất cả", "☐ Deselect All"), enabled: false);

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 12)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnFix, btnBackup, btnUndo, btnSelectAll, btnDeselectAll });

        var lblTotalNum = StatNumberLabel("0", Theme.Primary);
        var lblSelectedNum = StatNumberLabel("0", Theme.Success);
        var lblFixedNum = StatNumberLabel("0", Theme.Danger);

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
        statsRow.Controls.Add(StatCard(lblTotalNum, Strings.T("Tổng vấn đề", "Total Issues")), 0, 0);
        statsRow.Controls.Add(StatCard(lblSelectedNum, Strings.T("Đã chọn", "Selected")), 1, 0);
        statsRow.Controls.Add(StatCard(lblFixedNum, Strings.T("Đã sửa", "Fixed")), 2, 0);

        var lblStatus = SectionLabel(Strings.T("Chọn mục cần quét và nhấn Quét.", "Select items to scan and click Scan."));

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.MainBg
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var clbSections = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall,
            IntegralHeight = false
        };
        foreach (var (_, displayName) in RegistryCleanerService.AllSections)
        {
            clbSections.Items.Add(displayName, true);
        }

        var leftCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        leftCard.Controls.Add(clbSections);
        split.Controls.Add(leftCard, 0, 0);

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
        var colSection = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Mục", "Section"), ReadOnly = true, FillWeight = 18 };
        var colPath = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn Registry", "Registry Path"), ReadOnly = true, FillWeight = 38 };
        var colValue = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Giá trị", "Value"), ReadOnly = true, FillWeight = 16 };
        var colReason = new DataGridViewTextBoxColumn { HeaderText = Strings.T("Lý do", "Reason"), ReadOnly = true, FillWeight = 28 };
        grid.Columns.AddRange(colCheck, colSection, colPath, colValue, colReason);

        var ctxMenu = new ContextMenuStrip();
        var mnuIgnore = new ToolStripMenuItem(Strings.T("🚫 Thêm vào danh sách bỏ qua", "🚫 Add to Ignore List"));
        ctxMenu.Items.Add(mnuIgnore);
        grid.ContextMenuStrip = ctxMenu;

        var rightCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6)
        };
        rightCard.Controls.Add(grid);
        split.Controls.Add(rightCard, 1, 0);

        void RefreshStats()
        {
            int selected = issues.Count(i => i.IsSelected);
            lblTotalNum.Text = issues.Count.ToString();
            lblSelectedNum.Text = selected.ToString();
            lblFixedNum.Text = fixedCount.ToString();
            btnFix.Enabled = selected > 0;
            btnBackup.Enabled = selected > 0;
            btnSelectAll.Enabled = issues.Count > 0;
            btnDeselectAll.Enabled = issues.Count > 0;
            btnUndo.Enabled = !string.IsNullOrEmpty(RegistryCleanerService.LastBackupPath);
            IssueCountChanged?.Invoke(issues.Count);
        }

        void SetBusy(bool busy)
        {
            btnScan.Enabled = !busy;
            clbSections.Enabled = !busy;
            grid.ReadOnly = busy;
            if (busy)
            {
                btnFix.Enabled = false;
                btnBackup.Enabled = false;
                btnUndo.Enabled = false;
                btnSelectAll.Enabled = false;
                btnDeselectAll.Enabled = false;
            }
            else
            {
                RefreshStats();
            }
        }

        void PopulateGrid()
        {
            isPopulating = true;
            try
            {
                grid.SuspendLayout();
                grid.Rows.Clear();
                foreach (var issue in issues)
                {
                    int rowIdx = grid.Rows.Add(issue.IsSelected, issue.SectionName, issue.FullPath, issue.ValueData, issue.Reason);
                    grid.Rows[rowIdx].Tag = issue;
                }
            }
            finally
            {
                grid.ResumeLayout();
                isPopulating = false;
            }
            RefreshStats();
        }

        mnuIgnore.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            var toIgnore = grid.SelectedRows
                .Cast<DataGridViewRow>()
                .Select(r => r.Tag as RegistryIssue)
                .Where(i => i != null)
                .Cast<RegistryIssue>()
                .ToList();
            if (toIgnore.Count == 0) return;

            var ignoreList = AppDataService.LoadIgnoreList();
            foreach (var issue in toIgnore)
            {
                if (!ignoreList.Any(x => string.Equals(x.Key, issue.FullPath, StringComparison.OrdinalIgnoreCase)))
                {
                    ignoreList.Add(new IgnoreEntry
                    {
                        Key = issue.FullPath,
                        AddedDate = DateTime.Now.ToString("yyyy-MM-dd"),
                        Reason = "user"
                    });
                }
                issues.Remove(issue);
            }
            AppDataService.SaveIgnoreList(ignoreList);
            PopulateGrid();
            lblStatus.Text = Strings.T($"Đã thêm {toIgnore.Count} mục vào danh sách bỏ qua.", $"Added {toIgnore.Count} item(s) to the ignore list.");
        };

        grid.CellValueChanged += (_, e) =>
        {
            if (isPopulating || e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= grid.Rows.Count)
                return;

            if (grid.Rows[e.RowIndex].Tag is RegistryIssue issue)
            {
                issue.IsSelected = grid.Rows[e.RowIndex].Cells[0].Value is true;
                RefreshStats();
            }
        };
        grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell)
                grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        grid.DataError += (_, e) => e.ThrowException = false;

        btnSelectAll.Click += (_, _) =>
        {
            foreach (var i in issues) i.IsSelected = true;
            PopulateGrid();
        };

        btnDeselectAll.Click += (_, _) =>
        {
            foreach (var i in issues) i.IsSelected = false;
            PopulateGrid();
        };

        btnScan.Click += async (_, _) =>
        {
            var selectedSections = new List<RegistrySection>();
            for (int i = 0; i < clbSections.Items.Count; i++)
            {
                if (clbSections.GetItemChecked(i))
                    selectedSections.Add(RegistryCleanerService.AllSections[i].Section);
            }

            if (selectedSections.Count == 0)
            {
                MessageBox.Show(Strings.T("Vui lòng chọn ít nhất 1 mục để quét.", "Please select at least 1 item to scan."), "Registry Cleaner", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SetBusy(true);
            issues.Clear();
            PopulateGrid();

            var progress = new Progress<string>(msg =>
            {
                if (!lblStatus.IsDisposed) lblStatus.Text = msg;
            });

            try
            {
                issues = await RegistryCleanerService.ScanAsync(selectedSections, progress, token);
                if (root.IsDisposed) return;

                PopulateGrid();
                lblStatus.Text = Strings.T($"{issues.Count} vấn đề được tìm thấy.", $"{issues.Count} issue(s) found.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Error while scanning: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        btnBackup.Click += async (_, _) =>
        {
            var selected = issues.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0) return;

            SetBusy(true);
            lblStatus.Text = Strings.T("Đang tạo backup registry...", "Creating registry backup...");
            try
            {
                var path = await Task.Run(() => RegistryCleanerService.CreateBackup(selected), token);
                if (root.IsDisposed) return;

                lblStatus.Text = string.IsNullOrEmpty(path)
                    ? Strings.T("Không có registry entry nào được backup.", "No registry entries were backed up.")
                    : Strings.T($"Đã lưu backup tại: {path}", $"Backup saved to: {path}");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi sao lưu: {ex.Message}", $"Error while backing up: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        btnFix.Click += async (_, _) =>
        {
            var selected = issues.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0) return;

            SetBusy(true);
            lblStatus.Text = Strings.T("Đang tạo backup và xóa registry entries...", "Backing up and removing registry entries...");
            try
            {
                var result = await RegistryCleanerService.CleanAsync(selected, token);
                if (root.IsDisposed) return;

                var fixedSet = result.FixedIssues.ToHashSet();
                fixedCount += result.FixedCount;
                issues.RemoveAll(i => fixedSet.Contains(i));
                PopulateGrid();

                if (result.FixedCount > 0)
                {
                    AppDataService.WriteLog("Registry", "Fix", $"Fixed {result.FixedCount} issues (Backup: {result.BackupFilePath ?? "none"})");
                }

                lblStatus.Text = Strings.T(
                    $"Đã sửa {result.FixedCount} mục (lỗi: {result.FailedCount}). Backup: {result.BackupFilePath ?? "không có"}",
                    $"Fixed {result.FixedCount} item(s) (failed: {result.FailedCount}). Backup: {result.BackupFilePath ?? "none"}");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi khi sửa: {ex.Message}", $"Error while fixing: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        btnUndo.Click += async (_, _) =>
        {
            SetBusy(true);
            lblStatus.Text = Strings.T("Đang khôi phục registry từ backup...", "Restoring registry from backup...");
            try
            {
                bool ok = await RegistryCleanerService.UndoLastBackupAsync();
                if (root.IsDisposed) return;

                if (ok)
                {
                    AppDataService.WriteLog("Registry", "Undo", $"Restored from {RegistryCleanerService.LastBackupPath}");
                    lblStatus.Text = Strings.T($"Đã khôi phục từ: {RegistryCleanerService.LastBackupPath}", $"Restored from: {RegistryCleanerService.LastBackupPath}");
                    MessageBox.Show(Strings.T("Đã khôi phục registry thành công.", "Registry restored successfully."), "Undo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    lblStatus.Text = Strings.T("Không thể khôi phục backup.", "Could not restore backup.");
                    MessageBox.Show(Strings.T("Không thể khôi phục backup (có thể cần quyền Admin).", "Could not restore backup (Admin rights may be required)."), "Undo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    lblStatus.Text = Strings.T($"Lỗi Hoàn tác: {ex.Message}", $"Undo error: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        root.Controls.Add(split);
        root.Controls.Add(lblStatus);
        root.Controls.Add(statsRow);
        root.Controls.Add(toolbar);
        return root;
    }

    private static Label StatNumberLabel(string text, Color color) => new()
    {
        Text = text,
        Font = Theme.FontStatNumber,
        ForeColor = color,
        Dock = DockStyle.Top,
        Height = 28,
        TextAlign = ContentAlignment.MiddleCenter
    };

    private static Guna2Panel StatCard(Label numLabel, string label)
    {
        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
            Padding = new Padding(4, 6, 4, 4),
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
        };
        var lbl = new Label { Text = label, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Dock = DockStyle.Top, Height = 18, TextAlign = ContentAlignment.TopCenter };
        StackTop(card, numLabel, lbl);
        return card;
    }
}
