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

internal static class TabTracks
{
    public static Panel Build()
    {
        var items = TracksEraserService.GetAllItems();

        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        root.Disposed += (_, _) =>
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        };

        var btnScan = Button(Strings.T("🔍 Quét dấu vết", "🔍 Scan Tracks"), ButtonKind.Primary);
        var btnClean = Button(Strings.T("🧹 Xóa mục đã chọn", "🧹 Erase Selected"), ButtonKind.Danger, enabled: false);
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

        var lblStatus = SectionLabel(Strings.T("Chọn dấu vết cần xóa và nhấn Quét dấu vết.", "Select tracks to erase and click Scan Tracks."));

        var tree = new TreeView
        {
            Dock = DockStyle.Fill,
            CheckBoxes = true,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            Font = Theme.FontSmall
        };

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(8)
        };
        card.Controls.Add(tree);

        bool updatingChecks = false;

        void PopulateTree()
        {
            updatingChecks = true;
            try
            {
                tree.BeginUpdate();
                tree.Nodes.Clear();
                foreach (TrackGroup grp in Enum.GetValues(typeof(TrackGroup)))
                {
                    var grpItems = items.Where(i => i.Group == grp).ToList();
                    if (grpItems.Count == 0) continue;

                    var parent = new TreeNode(grp.ToString())
                    {
                        Checked = grpItems.All(i => i.IsSelected)
                    };

                    var subGroups = grpItems.GroupBy(i => i.SubGroup);
                    foreach (var sg in subGroups)
                    {
                        if (string.IsNullOrEmpty(sg.Key))
                        {
                            foreach (var item in sg)
                            {
                                string sizeText = item.FoundBytes > 0 ? $" ({FormatBytes(item.FoundBytes)})" : "";
                                string countText = item.FoundItems > 0 ? Strings.T($" - {item.FoundItems} mục{sizeText}", $" - {item.FoundItems} items{sizeText}") : "";
                                parent.Nodes.Add(new TreeNode($"{item.Name}{countText}")
                                {
                                    Tag = item,
                                    Checked = item.IsSelected
                                });
                            }
                        }
                        else
                        {
                            var sgList = sg.ToList();
                            var sgNode = new TreeNode(sg.Key)
                            {
                                Checked = sgList.All(i => i.IsSelected)
                            };
                            foreach (var item in sgList)
                            {
                                string sizeText = item.FoundBytes > 0 ? $" ({FormatBytes(item.FoundBytes)})" : "";
                                string countText = item.FoundItems > 0 ? Strings.T($" - {item.FoundItems} mục{sizeText}", $" - {item.FoundItems} items{sizeText}") : "";
                                sgNode.Nodes.Add(new TreeNode($"{item.Name}{countText}")
                                {
                                    Tag = item,
                                    Checked = item.IsSelected
                                });
                            }
                            parent.Nodes.Add(sgNode);
                            sgNode.Expand();
                        }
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
                void SetChildren(TreeNode node, bool isChecked)
                {
                    foreach (TreeNode child in node.Nodes)
                    {
                        child.Checked = isChecked;
                        if (child.Tag is TrackItem ci) ci.IsSelected = isChecked;
                        SetChildren(child, isChecked);
                    }
                }

                void SyncParents(TreeNode node)
                {
                    var p = node.Parent;
                    while (p != null)
                    {
                        p.Checked = p.Nodes.Cast<TreeNode>().All(n => n.Checked);
                        p = p.Parent;
                    }
                }

                if (e.Node.Tag is TrackItem item)
                {
                    item.IsSelected = e.Node.Checked;
                }
                else
                {
                    SetChildren(e.Node, e.Node.Checked);
                }
                SyncParents(e.Node);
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
            foreach (var i in items) i.IsSelected = i.DefaultSelected;
            PopulateTree();
            btnClean.Enabled = items.Any(i => i.IsSelected);
        };

        btnScan.Click += async (_, _) =>
        {
            SetBusy(true);
            lblStatus.Text = Strings.T("Đang quét dấu vết...", "Scanning tracks...");
            try
            {
                await TracksEraserService.ScanAsync(items, token);
                if (root.IsDisposed) return;

                PopulateTree();
                int totalItems = items.Sum(i => i.FoundItems);
                long totalBytes = items.Sum(i => i.FoundBytes);
                lblStatus.Text = Strings.T($"Tìm thấy {totalItems} mục ({FormatBytes(totalBytes)}).", $"Found {totalItems} item(s) ({FormatBytes(totalBytes)}).");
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

            if (selected.Any(i => i.Group == TrackGroup.Browsers) && !BrowserProcessHelper.PromptAndCloseIfRunning(root.FindForm()))
                return;

            SetBusy(true);
            lblStatus.Text = Strings.T("Đang xóa dấu vết...", "Erasing tracks...");
            try
            {
                if (selected.Any(i => i.IsSpecialClipboard))
                {
                    try { Clipboard.Clear(); } catch { }
                }

                var (cleaned, freed) = await TracksEraserService.CleanAsync(selected, token);
                await TracksEraserService.ScanAsync(items, token);
                if (root.IsDisposed) return;

                PopulateTree();
                AppDataService.WriteLog("Tracks", "Clean", $"Cleaned {cleaned} items ({FormatBytes(freed)})");
                lblStatus.Text = Strings.T($"Đã xóa {cleaned} mục, giải phóng {FormatBytes(freed)}.", $"Erased {cleaned} item(s), freed {FormatBytes(freed)}.");
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed) lblStatus.Text = Strings.T($"Lỗi khi xóa: {ex.Message}", $"Error while erasing: {ex.Message}");
            }
            finally
            {
                if (!root.IsDisposed) SetBusy(false);
            }
        };

        root.Controls.Add(card);
        root.Controls.Add(lblStatus);
        root.Controls.Add(toolbar);
        return root;
    }
}
