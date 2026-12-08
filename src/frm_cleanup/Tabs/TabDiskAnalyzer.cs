using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabDiskAnalyzer
{
    /// <summary>Báo cho MainForm biết tab này đang quét hay không, để cảnh báo trước khi thoát app giữa chừng.</summary>
    public static event Action<bool>? ScanningChanged;
    public static Action<string>? RequestScan;

    // Cache kết quả quét theo đường dẫn gốc, sống trong suốt phiên làm việc (static) — tránh quét lại từ đầu khi
    // người dùng chuyển qua ổ khác rồi quay lại ổ cũ (quét lại tốn thời gian y như lần đầu vì OS có thể đã đẩy
    // MFT/cache của ổ cũ ra khỏi RAM để nhường chỗ cho ổ mới quét). Hết hạn sau ít phút để không hiển thị dữ liệu cũ.
    private static readonly Dictionary<string, (DiskNode Node, DateTime At)> ScanCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private static string NormalizeCacheKey(string path) => path.TrimEnd('\\');
    private static readonly Color[] FolderPalette =
    {
        Color.FromArgb(0x3b, 0x82, 0xc4), Color.FromArgb(0x2f, 0x6d, 0xa8), Color.FromArgb(0x4a, 0x95, 0xd1),
        Color.FromArgb(0x27, 0x5a, 0x8c), Color.FromArgb(0x5a, 0xa3, 0xd8),
    };
    private static readonly Color[] FilePalette =
    {
        Color.FromArgb(0xc4, 0x8b, 0x3b), Color.FromArgb(0xa8, 0x6d, 0x2f), Color.FromArgb(0xd1, 0x9a, 0x4a),
        Color.FromArgb(0x8c, 0x5a, 0x27), Color.FromArgb(0xd8, 0xa8, 0x5a),
    };

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? cts = null;
        DiskNode? rootNode = null;
        DiskNode? currentNode = null;
        var navStack = new Stack<DiskNode>();
        var scanTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        var scanStopwatch = new System.Diagnostics.Stopwatch();
        root.Disposed += (_, _) => { try { cts?.Cancel(); cts?.Dispose(); scanTimer.Dispose(); } catch { } };

        var cmbDrive = new Guna2ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, Height = 32, Margin = new Padding(0, 0, 8, 8) };
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            cmbDrive.Items.Add(drive.Name);
        if (cmbDrive.Items.Count > 0) cmbDrive.SelectedIndex = 0;
        cmbDrive.ItemsAppearance.BackColor = Theme.CardBg;
        cmbDrive.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbDrive.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        cmbDrive.FillColor = Theme.CardBg;
        cmbDrive.ForeColor = Theme.TitleText;
        cmbDrive.BorderColor = Theme.CardBorder;

        var cmbView = new Guna2ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 130,
            Height = 32,
            Margin = new Padding(0, 0, 8, 8),
        };
        cmbView.Items.Add(Strings.T("🗺 Treemap", "🗺 Treemap"));
        cmbView.Items.Add(Strings.T("▤ Danh sách cột", "▤ Bar list"));
        cmbView.Items.Add(Strings.T("🥧 Biểu đồ tròn", "🥧 Pie chart"));
        cmbView.SelectedIndex = 0;
        cmbView.ItemsAppearance.BackColor = Theme.CardBg;
        cmbView.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbView.ItemsAppearance.SelectedBackColor = Theme.NavHoverBg;
        cmbView.FillColor = Theme.CardBg;
        cmbView.ForeColor = Theme.TitleText;
        cmbView.BorderColor = Theme.CardBorder;

        var btnBrowse = Button(Strings.T("📁 Chọn thư mục", "📁 Choose Folder"));
        var btnScan = Button(Strings.T("🔍 Quét ổ đĩa", "🔍 Scan"), ButtonKind.Primary);
        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), enabled: false);
        var btnCancel = Button(Strings.T("⏹ Hủy", "⏹ Cancel"), enabled: false);
        var btnUp = Button(Strings.T("⬆ Lên trên", "⬆ Up"), enabled: false);
        var btnOpenLocation = Button(Strings.T("📂 Mở vị trí", "📂 Open Location"), enabled: false);
        var btnDelete = Button(Strings.T("🗑 Xóa", "🗑 Delete"), ButtonKind.Danger, enabled: false);

        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Padding = new Padding(0, 0, 0, 8)
        };
        topBar.Controls.AddRange(new Control[] { cmbDrive, cmbView, btnBrowse, btnScan, btnRefresh, btnCancel, btnUp, btnOpenLocation, btnDelete });

        var lblBreadcrumb = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T("Chọn ổ đĩa hoặc thư mục rồi nhấn Quét ổ đĩa.", "Pick a drive or folder, then click Scan."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 22,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 4),
        };

        var tree = new TreeView
        {
            Dock = DockStyle.Left,
            Width = 226,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = Theme.FontSmall,
            HideSelection = false,
        };

        var treeCard = new Guna2Panel
        {
            Dock = DockStyle.Left,
            Width = 234,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(4),
        };
        treeCard.Controls.Add(tree);

        var mapSpacer = new Panel { Dock = DockStyle.Left, Width = 10 };

        var treemapPanel = new DoubleBufferedPanel { Dock = DockStyle.Fill, BackColor = Theme.CardBg };
        var mapCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        mapCard.Controls.Add(treemapPanel);

        var body = new Panel { Dock = DockStyle.Fill };
        body.Controls.Add(mapCard);
        body.Controls.Add(mapSpacer);
        body.Controls.Add(treeCard);

        static string FormatSize(long bytes)
        {
            double b = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int i = 0;
            while (b >= 1024 && i < units.Length - 1) { b /= 1024; i++; }
            return $"{b:F1} {units[i]}";
        }

        List<(DiskNode Node, RectangleF Rect)> currentLayout = new();
        (DiskNode Node, RectangleF Rect)? hovered = null;

        // Chế độ "Danh sách cột": mỗi mục là 1 thanh ngang dài theo tỷ lệ dung lượng so với mục lớn nhất,
        // giống list view của TreeSize/WinDirStat — dễ đọc số liệu chính xác hơn treemap.
        static List<(DiskNode Node, RectangleF Rect)> BarLayout(IReadOnlyList<DiskNode> nodes, RectangleF bounds)
        {
            var result = new List<(DiskNode, RectangleF)>();
            var items = nodes.Where(n => n.SizeBytes > 0).OrderByDescending(n => n.SizeBytes).ToList();
            if (items.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0) return result;

            // Rect trả về là CẢ HÀNG (để bấm/hover trúng toàn hàng cho dễ) — độ dài thanh màu thực tế theo
            // tỷ lệ dung lượng được tính riêng lúc vẽ (Paint), dựa trên node đầu tiên (lớn nhất, đã sort desc).
            const float rowHeight = 30f;
            int maxRows = Math.Max(1, (int)(bounds.Height / rowHeight));
            var shown = items.Take(maxRows).ToList();

            float y = bounds.Top;
            foreach (var node in shown)
            {
                result.Add((node, new RectangleF(bounds.Left, y, bounds.Width, rowHeight - 6)));
                y += rowHeight;
            }
            return result;
        }

        void UpdateBreadcrumb()
        {
            if (currentNode is null) return;
            lblBreadcrumb.Text = $"{currentNode.FullPath}  —  {FormatSize(currentNode.SizeBytes)}";
            btnUp.Enabled = navStack.Count > 0;
            btnOpenLocation.Enabled = true;
            btnDelete.Enabled = true;
        }

        void NavigateTo(DiskNode node, bool pushHistory)
        {
            if (pushHistory && currentNode != null) navStack.Push(currentNode);
            currentNode = node;
            UpdateBreadcrumb();
            treemapPanel.Invalidate();
        }

        TreeNode BuildTreeNode(DiskNode node)
        {
            var tn = new TreeNode($"{node.Name}  ({FormatSize(node.SizeBytes)})") { Tag = node };
            if (node.Children.Any(c => c.IsDirectory))
                tn.Nodes.Add(new TreeNode("..."));
            return tn;
        }

        void PopulateTreeChildren(TreeNode parentTn, DiskNode node)
        {
            parentTn.Nodes.Clear();
            foreach (var child in node.Children.Where(c => c.IsDirectory).OrderByDescending(c => c.SizeBytes))
                parentTn.Nodes.Add(BuildTreeNode(child));
        }

        tree.BeforeExpand += (_, e) =>
        {
            if (e.Node?.Tag is DiskNode node && e.Node.Nodes.Count == 1 && e.Node.Nodes[0].Tag is null)
                PopulateTreeChildren(e.Node, node);
        };

        tree.AfterSelect += (_, e) =>
        {
            if (e.Node?.Tag is DiskNode node)
                NavigateTo(node, pushHistory: false);
        };

        Color ColorFor(DiskNode node, int index)
        {
            var palette = node.IsDirectory ? FolderPalette : FilePalette;
            return palette[index % palette.Length];
        }

        treemapPanel.Paint += (_, e) =>
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            currentLayout.Clear();
            if (currentNode is null || currentNode.Children.Count == 0) return;

            bool isBarMode = cmbView.SelectedIndex == 1;
            bool isPieMode = cmbView.SelectedIndex == 2;
            var bounds = new RectangleF(2, 2, treemapPanel.Width - 4, treemapPanel.Height - 4);
            if (isPieMode)
            {
                currentLayout.Clear();
                var pieItems = DrawPieChart(e.Graphics, currentNode.Children, bounds, ColorFor, FormatSize, hovered?.Node);
                currentLayout.AddRange(pieItems);
                return;
            }
            currentLayout = isBarMode
                ? BarLayout(currentNode.Children, bounds)
                : TreemapLayout.Layout(currentNode.Children, bounds);

            for (int i = 0; i < currentLayout.Count; i++)
            {
                var (node, rect) = currentLayout[i];
                if (rect.Width < 1 || rect.Height < 1) continue;

                bool isHover = hovered?.Node == node;
                using var brush = new SolidBrush(ColorFor(node, i));
                using var border = new Pen(Theme.MainBg, isHover ? 2f : 1f);

                if (isBarMode)
                {
                    // rect ở đây là cả hàng (dùng để hit-test click/hover) — thanh màu chỉ vẽ theo tỷ lệ dung lượng
                    // so với mục lớn nhất trong danh sách (phần tử đầu tiên, vì đã sắp xếp giảm dần).
                    long maxSize = currentLayout[0].Node.SizeBytes;
                    float barWidth = maxSize > 0 ? Math.Max(2f, (float)((double)node.SizeBytes / maxSize) * rect.Width) : 2f;
                    var barRect = new RectangleF(rect.X, rect.Y, barWidth, rect.Height);

                    using var rowBg = new SolidBrush(Color.FromArgb(isHover ? 40 : 18, Color.White));
                    e.Graphics.FillRectangle(rowBg, rect);
                    e.Graphics.FillRectangle(brush, barRect);
                    e.Graphics.DrawRectangle(border, barRect.X, barRect.Y, barRect.Width, barRect.Height);

                    string label = $"{node.Name}  —  {FormatSize(node.SizeBytes)}";
                    using var textBrush = new SolidBrush(Theme.TitleText);
                    using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
                    var textRect = new RectangleF(rect.X + 6, rect.Y, rect.Width - 12, rect.Height);
                    e.Graphics.DrawString(label, Theme.FontSmall, textBrush, textRect, fmt);
                }
                else
                {
                    e.Graphics.FillRectangle(brush, rect);
                    e.Graphics.DrawRectangle(border, rect.X, rect.Y, rect.Width, rect.Height);

                    if (rect.Width > 40 && rect.Height > 18)
                    {
                        string label = $"{node.Name}\n{FormatSize(node.SizeBytes)}";
                        using var textBrush = new SolidBrush(Color.White);
                        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.LineLimit };
                        var textRect = RectangleF.Inflate(rect, -3, -2);
                        e.Graphics.DrawString(label, Theme.FontSmall, textBrush, textRect, fmt);
                    }
                }
            }
        };

        cmbView.SelectedIndexChanged += (_, _) => treemapPanel.Invalidate();

        treemapPanel.MouseMove += (_, e) =>
        {
            var hit = currentLayout.FirstOrDefault(l => l.Rect.Contains(e.X, e.Y));
            if (hit.Node != hovered?.Node)
            {
                hovered = hit.Node != null ? hit : null;
                treemapPanel.Invalidate();
            }
        };
        treemapPanel.MouseLeave += (_, _) => { hovered = null; treemapPanel.Invalidate(); };

        treemapPanel.MouseClick += (_, e) =>
        {
            var hit = currentLayout.FirstOrDefault(l => l.Rect.Contains(e.X, e.Y));
            if (hit.Node is null) return;

            if (hit.Node.IsDirectory && hit.Node.Children.Count > 0)
            {
                NavigateTo(hit.Node, pushHistory: true);
                // also sync tree selection
                if (tree.SelectedNode?.Tag is DiskNode selNode && selNode == currentNode) return;
                foreach (TreeNode tn in EnumerateTreeNodes(tree.Nodes))
                    if (tn.Tag == hit.Node) { tree.SelectedNode = tn; tn.EnsureVisible(); break; }
            }
        };
        treemapPanel.Resize += (_, _) => treemapPanel.Invalidate();

        static IEnumerable<TreeNode> EnumerateTreeNodes(TreeNodeCollection nodes)
        {
            foreach (TreeNode n in nodes)
            {
                yield return n;
                foreach (var c in EnumerateTreeNodes(n.Nodes)) yield return c;
            }
        }

        btnUp.Click += (_, _) =>
        {
            if (navStack.Count == 0) return;
            currentNode = navStack.Pop();
            UpdateBreadcrumb();
            treemapPanel.Invalidate();
        };

        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục để quét", "Choose a folder to scan") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
                StartScan(fbd.SelectedPath);
        };

        string? scanningPath = null;

        scanTimer.Tick += (_, _) =>
        {
            if (root.IsDisposed) { scanTimer.Stop(); return; }
            string where = string.IsNullOrEmpty(scanningPath) ? "" : $"  —  {scanningPath}";
            lblBreadcrumb.Text = Strings.T($"Đang quét... {scanStopwatch.Elapsed:mm\\:ss}{where}", $"Scanning... {scanStopwatch.Elapsed:mm\\:ss}{where}");
        };

        string? lastScannedPath = null;

        void ShowScanned(DiskNode scanned, bool fromCache)
        {
            tree.Nodes.Clear();
            navStack.Clear();
            rootNode = scanned;
            var rootTn = BuildTreeNode(scanned);
            tree.Nodes.Add(rootTn);
            PopulateTreeChildren(rootTn, scanned);
            rootTn.Expand();
            tree.SelectedNode = rootTn;
            NavigateTo(scanned, pushHistory: false);
            lblBreadcrumb.Text = fromCache
                ? Strings.T($"{scanned.FullPath}  —  {FormatSize(scanned.SizeBytes)}  (dữ liệu đã lưu, bấm Làm mới để quét lại)",
                            $"{scanned.FullPath}  —  {FormatSize(scanned.SizeBytes)}  (cached, click Refresh to rescan)")
                : Strings.T($"{scanned.FullPath}  —  {FormatSize(scanned.SizeBytes)}  (quét xong trong {scanStopwatch.Elapsed:mm\\:ss})",
                            $"{scanned.FullPath}  —  {FormatSize(scanned.SizeBytes)}  (scanned in {scanStopwatch.Elapsed:mm\\:ss})");
            lastScannedPath = scanned.FullPath;
            btnRefresh.Enabled = true;
        }

        async void StartScan(string path, bool forceRefresh = false)
        {
            string cacheKey = NormalizeCacheKey(path);

            cts?.Cancel();
            cts?.Dispose();
            cts = null;

            // Có cache còn mới (chưa quá hạn) và không bị ép làm mới -> dùng lại ngay, khỏi quét lại từ đầu.
            if (!forceRefresh && ScanCache.TryGetValue(cacheKey, out var cached) && DateTime.Now - cached.At < CacheTtl)
            {
                ShowScanned(cached.Node, fromCache: true);
                return;
            }

            var myCts = new CancellationTokenSource();
            cts = myCts;
            var token = myCts.Token;

            btnScan.Enabled = false;
            btnBrowse.Enabled = false;
            btnRefresh.Enabled = false;
            btnCancel.Enabled = true;
            btnOpenLocation.Enabled = false;
            btnDelete.Enabled = false;
            tree.Nodes.Clear();
            navStack.Clear();
            currentNode = null;
            scanningPath = null;
            treemapPanel.Invalidate();
            scanStopwatch.Restart();
            scanTimer.Start();
            lblBreadcrumb.Text = Strings.T("Đang quét... 00:00", "Scanning... 00:00");
            ScanningChanged?.Invoke(true);

            void OnProgress(string currentPath)
            {
                // Gọi từ thread pool — chỉ lưu lại, không đụng UI trực tiếp; scanTimer.Tick (UI thread) sẽ đọc và hiển thị mỗi giây.
                scanningPath = currentPath;
            }

            try
            {
                var scanned = await DiskAnalyzerService.ScanAsync(path, token, OnProgress);
                if (root.IsDisposed || token.IsCancellationRequested || cts != myCts) return;

                ScanCache[cacheKey] = (scanned, DateTime.Now);
                ShowScanned(scanned, fromCache: false);
            }
            catch (OperationCanceledException)
            {
                if (!root.IsDisposed && cts == myCts)
                    lblBreadcrumb.Text = Strings.T("Đã hủy quét.", "Scan cancelled.");
            }
            catch (ObjectDisposedException)
            {
                // Form/tab đã đóng trong lúc quét nền vẫn đang chạy — bỏ qua, không có UI để cập nhật nữa.
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed && cts == myCts)
                    MessageBox.Show(Strings.T($"Lỗi khi quét: {ex.Message}", $"Scan error: {ex.Message}"), "Disk Analyzer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (cts == myCts)
                {
                    scanTimer.Stop();
                    scanStopwatch.Stop();
                    ScanningChanged?.Invoke(false);
                    if (!root.IsDisposed)
                    {
                        btnScan.Enabled = true;
                        btnBrowse.Enabled = true;
                        btnCancel.Enabled = false;
                    }
                    cts = null;
                }
                myCts.Dispose();
            }
        }

        btnScan.Click += (_, _) =>
        {
            if (cmbDrive.SelectedItem is string drive)
                StartScan(drive);
        };

        RequestScan = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (Directory.Exists(path))
                StartScan(path);
        };

        btnRefresh.Click += (_, _) =>
        {
            if (lastScannedPath != null) StartScan(lastScannedPath, forceRefresh: true);
        };

        btnCancel.Click += (_, _) => cts?.Cancel();

        btnOpenLocation.Click += (_, _) =>
        {
            var target = hovered?.Node ?? currentNode;
            if (target is null) return;
            try
            {
                if (target.IsDirectory && !target.IsAggregate) System.Diagnostics.Process.Start("explorer.exe", target.FullPath);
                else System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{target.FullPath}\"");
            }
            catch { }
        };

        btnDelete.Click += (_, _) =>
        {
            var target = hovered?.Node ?? currentNode;
            if (target is null || target.IsAggregate) return;

            string fullTarget = System.IO.Path.GetFullPath(target.FullPath).TrimEnd('\\', '/');
            string rootDrive = (System.IO.Path.GetPathRoot(fullTarget) ?? "").TrimEnd('\\', '/');
            if (string.Equals(fullTarget, rootDrive, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(Strings.T("Không thể xóa thư mục gốc của ổ đĩa.", "Cannot delete a drive root."), "Disk Analyzer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                Strings.T($"Xóa vĩnh viễn \"{target.Name}\" ({FormatSize(target.SizeBytes)})? Không thể hoàn tác.", $"Permanently delete \"{target.Name}\" ({FormatSize(target.SizeBytes)})? This cannot be undone."),
                "Disk Analyzer", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (confirm != DialogResult.Yes) return;

            if (DiskAnalyzerService.DeleteNode(target))
            {
                AppDataService.WriteLog("DiskAnalyzer", "Delete", $"{target.FullPath} ({FormatSize(target.SizeBytes)})");
                // Dữ liệu đĩa vừa thay đổi — bắt buộc quét lại thật (forceRefresh), không được lấy từ cache cũ.
                if (lastScannedPath != null) StartScan(lastScannedPath, forceRefresh: true);
            }
            else
            {
                MessageBox.Show(Strings.T("Không thể xóa mục này.", "Could not delete this item."), "Disk Analyzer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        UiHelpers.StackTop(root, topBar, lblBreadcrumb, body);
        return root;
    }

    private static List<(DiskNode Node, RectangleF Rect)> DrawPieChart(
        Graphics g,
        List<DiskNode> children,
        RectangleF bounds,
        Func<DiskNode, int, Color> colorFor,
        Func<long, string> formatSize,
        DiskNode? hoveredNode)
    {
        var hitAreas = new List<(DiskNode Node, RectangleF Rect)>();
        long total = children.Sum(c => c.SizeBytes);
        if (total <= 0) return hitAreas;

        float diameter = Math.Max(40f, Math.Min(bounds.Width * 0.48f, bounds.Height - 24f));
        float pieX = bounds.X + 16f;
        float pieY = bounds.Y + (bounds.Height - diameter) / 2f;
        var pieRect = new RectangleF(pieX, pieY, diameter, diameter);

        var topItems = children.Take(10).ToList();
        long topSum = topItems.Sum(c => c.SizeBytes);
        long otherSum = Math.Max(0, total - topSum);

        float startAngle = -90f;
        using var borderPen = new Pen(Theme.MainBg, 1.5f);
        using var hoverPen = new Pen(Color.White, 2.5f);

        for (int i = 0; i < topItems.Count; i++)
        {
            var item = topItems[i];
            float sweep = (float)((double)item.SizeBytes / total * 360.0);
            if (sweep < 0.2f) continue;

            bool isHover = hoveredNode == item;
            using var brush = new SolidBrush(isHover ? ControlPaint.Light(colorFor(item, i), 0.2f) : colorFor(item, i));
            g.FillPie(brush, pieRect, startAngle, sweep);
            g.DrawPie(isHover ? hoverPen : borderPen, pieRect, startAngle, sweep);
            startAngle += sweep;
        }

        if (otherSum > 0)
        {
            float sweep = 360f - (startAngle + 90f);
            if (sweep > 0.2f)
            {
                using var otherBrush = new SolidBrush(Color.FromArgb(90, 100, 115));
                g.FillPie(otherBrush, pieRect, startAngle, sweep);
                g.DrawPie(borderPen, pieRect, startAngle, sweep);
            }
        }

        // Legend on the right (clickable & hoverable)
        float legendX = pieX + diameter + 20f;
        float legendY = bounds.Y + 16f;
        float legendW = Math.Max(80f, bounds.Right - legendX - 8f);
        using var font = new Font("Segoe UI", 9f);
        using var textBrush = new SolidBrush(Theme.TitleText);
        using var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };

        for (int i = 0; i < topItems.Count; i++)
        {
            if (legendY + 22f > bounds.Bottom) break;
            var item = topItems[i];
            var rowRect = new RectangleF(legendX - 4f, legendY - 2f, legendW, 20f);
            hitAreas.Add((item, rowRect));

            if (hoveredNode == item)
            {
                using var hoverBg = new SolidBrush(Color.FromArgb(40, Color.White));
                g.FillRectangle(hoverBg, rowRect);
            }

            double pct = (double)item.SizeBytes / total * 100.0;
            using var swatch = new SolidBrush(colorFor(item, i));
            g.FillRectangle(swatch, legendX, legendY + 3f, 12f, 12f);
            string label = $"{item.Name} — {formatSize(item.SizeBytes)} ({pct:F1}%)";
            g.DrawString(label, font, textBrush, new RectangleF(legendX + 18f, legendY, legendW - 22f, 18f), sf);
            legendY += 22f;
        }

        if (otherSum > 0 && legendY + 22f <= bounds.Bottom)
        {
            double pct = (double)otherSum / total * 100.0;
            using var swatch = new SolidBrush(Color.FromArgb(90, 100, 115));
            g.FillRectangle(swatch, legendX, legendY + 3f, 12f, 12f);
            string label = $"{Strings.T("Khác", "Other")} — {formatSize(otherSum)} ({pct:F1}%)";
            g.DrawString(label, font, textBrush, new RectangleF(legendX + 18f, legendY, legendW - 22f, 18f), sf);
        }

        return hitAreas;
    }

    private sealed class DoubleBufferedPanel : Panel
    {
        public DoubleBufferedPanel() => DoubleBuffered = true;
    }
}
