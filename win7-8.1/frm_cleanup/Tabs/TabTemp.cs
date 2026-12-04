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

internal static class TabTemp
{
    public static Panel Build()
    {
        var items = TempCleanerService.GetAllItems();

        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        root.Disposed += (_, _) =>
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        };

        var btnScan = Button(Strings.T("🔍 Quét file tạm", "🔍 Scan Temp Files"), ButtonKind.Primary);
        var btnClean = Button(Strings.T("🗑 Dọn mục đã chọn", "🗑 Clean Selected"), ButtonKind.Danger, enabled: false);
        var btnSelectAll = Button(Strings.T("☑ Chọn tất cả", "☑ Select All"));
        var btnDeselectAll = Button(Strings.T("☐ Bỏ chọn tất cả", "☐ Deselect All"));
        var btnDefault = Button(Strings.T("⭐ Mặc định", "⭐ Default"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnClean, btnSelectAll, btnDeselectAll, btnDefault });

        var lblStatus = SectionLabel(Strings.T("Chọn mục file rác cần dọn và nhấn Quét file tạm.", "Select junk files to clean and click Scan Temp Files."));

        var tree = new TreeView
        {
            Dock = DockStyle.Fill,
            CheckBoxes = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall
        };

        var previewList = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall,
            HorizontalScrollbar = true
        };

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Theme.MainBg
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var leftCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        leftCard.Controls.Add(tree);
        split.Controls.Add(leftCard, 0, 0);

        var rightCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        rightCard.Controls.Add(previewList);
        split.Controls.Add(rightCard, 1, 0);

        void ShowPreview(TempItem? item)
        {
            previewList.BeginUpdate();
            previewList.Items.Clear();
            var files = item != null
                ? item.PreviewFiles
                : items.Where(i => i.IsSelected).SelectMany(i => i.PreviewFiles).Take(200);
            foreach (var f in files) previewList.Items.Add(f);
            if (previewList.Items.Count == 0)
                previewList.Items.Add(Strings.T("(Chọn mục hoặc bấm Scan để xem trước danh sách file)", "(Select an item or Scan to preview files)"));
            previewList.EndUpdate();
        }

        tree.AfterSelect += (_, e) => ShowPreview(e.Node?.Tag as TempItem);

        bool updatingChecks = false;

        void PopulateTree()
        {
            updatingChecks = true;
            try
            {
                tree.BeginUpdate();
                tree.Nodes.Clear();
                foreach (TempGroup grp in Enum.GetValues(typeof(TempGroup)))
                {
                    var grpItems = items.Where(i => i.Group == grp).ToList();
                    if (grpItems.Count == 0) continue;

                    var parent = new TreeNode(grp.ToString())
                    {
                        Checked = grpItems.All(i => i.IsSelected)
                    };
                    foreach (var item in grpItems)
                    {
                        string info = item.FoundFiles > 0 ? Strings.T($" - {item.FoundFiles} file ({FormatBytes(item.FoundBytes)})", $" - {item.FoundFiles} files ({FormatBytes(item.FoundBytes)})") : "";
                        var child = new TreeNode($"{item.Name}{info}")
                        {
                            Tag = item,
                            Checked = item.IsSelected
                        };
                        parent.Nodes.Add(child);
                    }
                    tree.Nodes.Add(parent);
                    parent.Expand();
                }
            }
            finally
            {
                tree.EndUpdate();
                updatingChecks = false;
            }
            ShowPreview(null);
        }

        void SetBusy(bool busy)
        {
            btnScan.Enabled = !busy;
            btnDefault.Enabled = !busy;
            btnSelectAll.Enabled = !busy && items.Count > 0;
            btnDeselectAll.Enabled = !busy && items.Count > 0;
            btnClean.Enabled = !busy && items.Any(i => i.IsSelected);
            tree.Enabled = !busy;
        }

        PopulateTree();
        SetBusy(false);

        tree.AfterCheck += (_, e) =>
        {
            if (updatingChecks || e.Node == null) return;
            updatingChecks = true;
            try
            {
                if (e.Node.Tag is TempItem item)
                {
                    item.IsSelected = e.Node.Checked;
                    if (e.Node.Parent is TreeNode parent)
                    {
                        parent.Checked = parent.Nodes.Cast<TreeNode>().All(n => n.Checked);
                    }
                }
                else
                {
                    foreach (TreeNode child in e.Node.Nodes)
                    {
                        child.Checked = e.Node.Checked;
                        if (child.Tag is TempItem ci) ci.IsSelected = e.Node.Checked;
                    }
                }
                btnClean.Enabled = items.Any(i => i.IsSelected);
            }
            finally { updatingChecks = false; }
        };

        btnSelectAll.Click += (_, _) =>
        {
            foreach (var i in items) i.IsSelected = true;
            PopulateTree();
            btnClean.Enabled = items.Count > 0;
        };

        btnDeselectAll.Click += (_, _) =>
        {
            foreach (var i in items) i.IsSelected = false;
            PopulateTree();
            btnClean.Enabled = false;
        };

        btnDefault.Click += (_, _) =>
        {
            foreach (var i in items) i.IsSelected = i.Id != "tmp_wu";
            PopulateTree();
            btnClean.Enabled = items.Any(i => i.IsSelected);
        };

        btnScan.Click += async (_, _) =>
        {
            SetBusy(true);
            lblStatus.Text = Strings.T("Đang quét file rác...", "Scanning junk files...");
            try
            {
                await TempCleanerService.ScanAsync(items, token);
                if (root.IsDisposed) return;

                PopulateTree();
                int totalFiles = items.Sum(i => i.FoundFiles);
                long totalBytes = items.Sum(i => i.FoundBytes);
                lblStatus.Text = Strings.T($"Tìm thấy {totalFiles} file rác ({FormatBytes(totalBytes)}).", $"Found {totalFiles} junk file(s) ({FormatBytes(totalBytes)}).");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed) lblStatus.Text = Strings.T($"Lỗi khi quét: {ex.Message}", $"Error while scanning: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        btnClean.Click += async (_, _) =>
        {
            var selected = items.Where(i => i.IsSelected).ToList();
            if (selected.Count == 0) return;

            if (selected.Any(i => i.Group == TempGroup.Browsers) && !BrowserProcessHelper.PromptAndCloseIfRunning(root.FindForm()))
                return;

            SetBusy(true);
            lblStatus.Text = Strings.T("Đang dọn file rác...", "Cleaning junk files...");
            try
            {
                var (deleted, freed, skipped) = await TempCleanerService.CleanAsync(selected, token);
                await TempCleanerService.ScanAsync(items, token);
                if (root.IsDisposed) return;

                PopulateTree();
                string skipNote = skipped > 0 ? Strings.T($" (bỏ qua {skipped} file đang được sử dụng)", $" (skipped {skipped} file(s) in use)") : "";
                AppDataService.WriteLog("Temp", "Clean", $"Deleted {deleted} files ({FormatBytes(freed)}), Skipped {skipped} in-use");
                lblStatus.Text = Strings.T($"Đã xóa {deleted} file, giải phóng {FormatBytes(freed)}{skipNote}.", $"Deleted {deleted} file(s), freed {FormatBytes(freed)}{skipNote}.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed) lblStatus.Text = Strings.T($"Lỗi khi dọn: {ex.Message}", $"Error while cleaning: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        root.Controls.Add(split);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
