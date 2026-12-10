using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using Microsoft.VisualBasic.FileIO;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabQuickSearch
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? cts = null;
        bool isUserTyping = false;

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Tìm file/thư mục theo tên, mờ (fuzzy) và bộ lọc nâng cao trên toàn bộ ổ đĩa. Tự dùng Everything nếu có, hoặc index riêng cập nhật theo thời gian thực.",
                "Find files/folders by name, fuzzy match, and advanced filters across all drives. Uses Everything if installed, or a real-time incremental local index."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 38,
            AutoEllipsis = true,
            Padding = new Padding(0, 2, 0, 4),
        };

        var txtQuery = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Nhập tên file hoặc bộ lọc (vd: ext:log size:>10mb)...", "Type a filename or filter (e.g. ext:log size:>10mb)..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnSearch = Button(Strings.T("🔍 Tìm", "🔍 Search"), ButtonKind.Primary);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var btnRefresh = Button(Strings.T("🔄 Làm mới", "🔄 Refresh"), ButtonKind.Default);

        var searchBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 4) };
        btnSearch.Dock = DockStyle.Right;
        btnStop.Dock = DockStyle.Right;
        btnRefresh.Dock = DockStyle.Right;
        var spacer1 = new Panel { Dock = DockStyle.Right, Width = 8 };
        var spacer2 = new Panel { Dock = DockStyle.Right, Width = 8 };
        var spacer3 = new Panel { Dock = DockStyle.Right, Width = 8 };
        searchBar.Controls.Add(txtQuery);
        searchBar.Controls.Add(spacer1);
        searchBar.Controls.Add(btnRefresh);
        searchBar.Controls.Add(spacer2);
        searchBar.Controls.Add(btnStop);
        searchBar.Controls.Add(spacer3);
        searchBar.Controls.Add(btnSearch);

        var lblSyntaxHint = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Cú pháp: ext:log,tmp   in:Downloads   size:>50mb   modified:<7d   type:file   content:\"err\"   -node_modules   re:\"^win.*\"",
                "Syntax: ext:log,tmp   in:Downloads   size:>50mb   modified:<7d   type:file   content:\"err\"   -node_modules   re:\"^win.*\""),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 20,
            AutoEllipsis = true,
        };

        var presetBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 0, 0, 4),
        };
        Guna2Button MakePresetChip(string label, string presetQuery, int cursorBack = 0)
        {
            var chip = new Guna2Button
            {
                Text = label,
                Font = Theme.FontSmall,
                Height = 24,
                AutoSize = true,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 0, 6, 0),
                FillColor = Theme.CardBg,
                BorderColor = Theme.CardBorder,
                ForeColor = Theme.TitleText,
                BorderThickness = 1,
                BorderRadius = 12,
                Cursor = Cursors.Hand,
            };
            chip.HoverState.FillColor = Theme.NavHoverBg;
            chip.Click += (_, _) =>
            {
                isUserTyping = false;
                txtQuery.Text = presetQuery;
                txtQuery.Focus();
                if (cursorBack > 0)
                    txtQuery.SelectionStart = Math.Max(0, presetQuery.Length - cursorBack);
                else
                    btnSearch.PerformClick();
            };
            return chip;
        }
        presetBar.Controls.Add(MakePresetChip(Strings.T("📦 File >100MB", "📦 Files >100MB"), "size:>100mb type:file"));
        presetBar.Controls.Add(MakePresetChip(Strings.T("🪵 Log / Temp", "🪵 Log / Temp"), "ext:log,tmp,bak"));
        presetBar.Controls.Add(MakePresetChip(Strings.T("🕒 Sửa hôm nay", "🕒 Modified today"), "modified:today"));
        presetBar.Controls.Add(MakePresetChip(Strings.T("📁 Chỉ thư mục", "📁 Folders only"), "type:folder"));
        presetBar.Controls.Add(MakePresetChip(Strings.T("📝 Tìm nội dung...", "📝 Search content..."), "ext:txt,log,json,ini content:\"\"", cursorBack: 1));

        var lblEngine = new Label
        {
            Dock = DockStyle.Top,
            Text = "",
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            Height = 20,
        };

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        busyTimer.Tick += (_, _) => barBusy.Value = (barBusy.Value + 10) % 100;

        void StartBusy(string message)
        {
            lblBusy.Text = message;
            lblBusy.Visible = true;
            barBusy.Value = 0;
            barBusy.Visible = true;
            busyTimer.Start();
        }

        void StopBusy()
        {
            busyTimer.Stop();
            lblBusy.Visible = false;
            barBusy.Visible = false;
        }

        root.Disposed += (_, _) => busyTimer.Dispose();

        // Thanh tiến trình nhỏ theo dõi index nền
        var lblBgIndex = new Label { Dock = DockStyle.Top, Height = 16, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBgIndex = ProgressBar(Theme.Primary);
        barBgIndex.Height = 4;
        barBgIndex.Visible = false;
        var bgIndexTimer = new System.Windows.Forms.Timer { Interval = 500 };
        bgIndexTimer.Tick += (_, _) =>
        {
            if (QuickSearchService.IsIndexing)
            {
                lblBgIndex.Visible = true;
                barBgIndex.Visible = true;
                barBgIndex.Value = (barBgIndex.Value + 7) % 100;
                lblBgIndex.Text = Strings.T(
                    $"🗂️ Đang xây index nền: {QuickSearchService.IndexedCount:N0} mục...",
                    $"🗂️ Building background index: {QuickSearchService.IndexedCount:N0} item(s)...");
            }
            else
            {
                lblBgIndex.Visible = false;
                barBgIndex.Visible = false;
            }
        };
        bgIndexTimer.Start();
        root.Disposed += (_, _) => bgIndexTimer.Dispose();

        var grid = DataGrid();
        grid.Dock = DockStyle.Fill;
        grid.ReadOnly = true;
        grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        grid.MultiSelect = true;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        grid.Font = Theme.FontSmall;
        grid.BackgroundColor = Theme.CardBg;
        grid.ThemeStyle.HeaderStyle.BackColor = Theme.MainBg;
        grid.ThemeStyle.HeaderStyle.ForeColor = Theme.MutedText;
        grid.ThemeStyle.RowsStyle.BackColor = Theme.CardBg;
        grid.ThemeStyle.RowsStyle.ForeColor = Theme.TitleText;
        grid.ThemeStyle.RowsStyle.SelectionBackColor = Theme.NavHoverBg;
        grid.ThemeStyle.RowsStyle.SelectionForeColor = Theme.TitleText;
        grid.ThemeStyle.AlternatingRowsStyle.BackColor = Theme.CardBg;
        grid.ThemeStyle.GridColor = Theme.CardBorder;
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 24, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 10, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Kích thước", "Size"), ReadOnly = true, FillWeight = 11, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày sửa", "Modified"), ReadOnly = true, FillWeight = 15, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 40, SortMode = DataGridViewColumnSortMode.Programmatic });
        grid.DataError += (_, e) => e.ThrowException = false;

        var currentResults = new List<QuickSearchResult>();
        int sortCol = -1;
        bool sortAsc = true;

        List<QuickSearchResult> GetSelectedResults()
        {
            var list = new List<QuickSearchResult>();
            foreach (DataGridViewRow row in grid.SelectedRows)
            {
                if (row.Tag is QuickSearchResult r) list.Add(r);
            }
            return list;
        }

        QuickSearchResult? GetSelectedResult() => GetSelectedResults().Count > 0 ? GetSelectedResults()[0] : null;

        void OpenSelectedItem()
        {
            var r = GetSelectedResult();
            if (r == null) return;
            try { Process.Start(new ProcessStartInfo(r.Path) { UseShellExecute = true }); }
            catch { }
        }

        void OpenContainingFolder()
        {
            var r = GetSelectedResult();
            if (r == null) return;
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{r.Path}\"") { UseShellExecute = true }); }
            catch { }
        }

        void CopySelectedPath()
        {
            var selected = GetSelectedResults();
            if (selected.Count == 0) return;
            try { Clipboard.SetText(string.Join(Environment.NewLine, selected.ConvertAll(r => r.Path))); }
            catch { }
        }

        void DeleteSelectedToRecycleBin()
        {
            var selected = GetSelectedResults();
            if (selected.Count == 0) return;

            string msg = selected.Count == 1
                ? Strings.T($"Chuyển mục này vào Recycle Bin?\n\n{selected[0].Path}", $"Move this item to Recycle Bin?\n\n{selected[0].Path}")
                : Strings.T($"Chuyển {selected.Count} mục đã chọn vào Recycle Bin?", $"Move {selected.Count} selected items to Recycle Bin?");

            var confirm = MessageBox.Show(msg, "Quick Search", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            var rowsToRemove = new List<DataGridViewRow>();
            foreach (DataGridViewRow row in grid.SelectedRows)
            {
                if (row.Tag is not QuickSearchResult r) continue;
                try
                {
                    if (r.IsFolder)
                    {
                        if (Directory.Exists(r.Path))
                            FileSystem.DeleteDirectory(r.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    else
                    {
                        if (File.Exists(r.Path))
                            FileSystem.DeleteFile(r.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    }
                    QuickSearchService.RemoveFromOwnIndex(r.Path);
                    currentResults.Remove(r);
                    rowsToRemove.Add(row);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(Strings.T($"Không thể xóa {r.Name}: {ex.Message}", $"Could not delete {r.Name}: {ex.Message}"), "Quick Search", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            foreach (var row in rowsToRemove)
                grid.Rows.Remove(row);
        }

        var ctxMenu = ThemedMenuStrip();
        ctxMenu.Items.Add(Strings.T("📂 Mở", "📂 Open"), null, (_, _) => OpenSelectedItem());
        ctxMenu.Items.Add(Strings.T("📁 Mở thư mục chứa", "📁 Open containing folder"), null, (_, _) => OpenContainingFolder());
        ctxMenu.Items.Add(Strings.T("📋 Copy đường dẫn (Ctrl+C)", "📋 Copy path (Ctrl+C)"), null, (_, _) => CopySelectedPath());
        ctxMenu.Items.Add(new ToolStripSeparator());
        ctxMenu.Items.Add(Strings.T("🗑️ Xóa vào Recycle Bin (Del)", "🗑️ Move to Recycle Bin (Del)"), null, (_, _) => DeleteSelectedToRecycleBin());
        grid.ContextMenuStrip = ctxMenu;
        root.Disposed += (_, _) => ctxMenu.Dispose();

        grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && !grid.Rows[e.RowIndex].Selected)
            {
                grid.ClearSelection();
                grid.Rows[e.RowIndex].Selected = true;
            }
        };
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0) OpenContainingFolder();
        };
        grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelectedItem(); }
            else if (e.Control && e.KeyCode == Keys.C) { e.SuppressKeyPress = true; CopySelectedPath(); }
            else if (e.KeyCode == Keys.Delete) { e.SuppressKeyPress = true; DeleteSelectedToRecycleBin(); }
        };

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        card.Controls.Add(grid);

        void RenderGridRows(List<QuickSearchResult> results)
        {
            grid.SuspendLayout();
            try
            {
                grid.Rows.Clear();
                foreach (var r in results)
                {
                    string typeText = r.IsFolder ? Strings.T("Thư mục", "Folder") : Strings.T("File", "File");
                    string sizeText = r.IsFolder ? "—" : QuickSearchService.FormatSize(r.Size);
                    string modText = r.LastWriteTimeUtc == default
                        ? "—"
                        : r.LastWriteTimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                    int idx = grid.Rows.Add(r.Name, typeText, sizeText, modText, r.Path);
                    grid.Rows[idx].Tag = r;
                }
            }
            finally
            {
                grid.ResumeLayout();
            }
        }

        void PopulateGrid(List<QuickSearchResult> results)
        {
            currentResults = results;
            sortCol = -1;
            foreach (DataGridViewColumn col in grid.Columns)
                col.HeaderCell.SortGlyphDirection = SortOrder.None;
            RenderGridRows(results);
        }

        grid.ColumnHeaderMouseClick += (_, e) =>
        {
            if (currentResults.Count == 0 || e.ColumnIndex < 0) return;
            if (sortCol == e.ColumnIndex) sortAsc = !sortAsc;
            else { sortCol = e.ColumnIndex; sortAsc = e.ColumnIndex is 0 or 1 or 4; }

            Comparison<QuickSearchResult> cmp = e.ColumnIndex switch
            {
                0 => (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                1 => (a, b) => a.IsFolder.CompareTo(b.IsFolder),
                2 => (a, b) => a.Size.CompareTo(b.Size),
                3 => (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc),
                4 => (a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase),
                _ => (a, b) => 0,
            };
            currentResults.Sort((a, b) => sortAsc ? cmp(a, b) : cmp(b, a));
            foreach (DataGridViewColumn col in grid.Columns)
                col.HeaderCell.SortGlyphDirection = col.Index == sortCol
                    ? (sortAsc ? SortOrder.Ascending : SortOrder.Descending)
                    : SortOrder.None;
            RenderGridRows(currentResults);
        };

        root.VisibleChanged += (_, _) =>
        {
            if (root.Visible && !root.IsDisposed)
                root.BeginInvoke(() => { if (!txtQuery.IsDisposed) txtQuery.Focus(); });
        };

        root.Disposed += (_, _) => { cts?.Cancel(); cts?.Dispose(); cts = null; };

        async Task RunSearchAsync(bool warnIfEmpty)
        {
            string query = txtQuery.Text.Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                if (warnIfEmpty)
                    MessageBox.Show(Strings.T("Vui lòng nhập từ khóa cần tìm.", "Please enter a search term."), "Quick Search", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                else
                {
                    grid.Rows.Clear();
                    lblEngine.Text = "";
                }
                return;
            }

            btnSearch.Enabled = false;
            btnStop.Enabled = true;
            cts?.Cancel();
            cts?.Dispose();
            var myCts = new CancellationTokenSource();
            cts = myCts;
            double searchElapsedMs = 0;

            async Task SearchViaOwnIndexAsync(bool asFallback)
            {
                if (!QuickSearchService.IsOwnIndexBuilt && QuickSearchService.IsIndexing)
                {
                    lblEngine.Text = Strings.T("🗂️ Đang xây index nền, chờ chút...", "🗂️ Background index is still building, please wait...");
                    StartBusy(Strings.T("⏳ Đang hoàn tất index nền...", "⏳ Finishing background indexing..."));
                    await QuickSearchService.WaitForIndexAsync();
                    if (root.IsDisposed || myCts.IsCancellationRequested) return;
                    StopBusy();
                }
                else if (!QuickSearchService.IsOwnIndexBuilt)
                {
                    lblEngine.Text = Strings.T("🗂️ Đang xây index tạm (chỉ lần đầu)...", "🗂️ Building a temporary index (first time only)...");
                    StartBusy(Strings.T("⏳ Đang quét ổ đĩa...", "⏳ Scanning drives..."));
                    await Task.Run(() =>
                    {
                        QuickSearchService.BuildOwnIndex(
                            n =>
                            {
                                if (root.IsDisposed) return;
                                try
                                {
                                    root.BeginInvoke(() =>
                                    {
                                        if (!root.IsDisposed)
                                            lblBusy.Text = Strings.T($"⏳ Đã quét {n:N0} mục...", $"⏳ Scanned {n:N0} item(s)...");
                                    });
                                }
                                catch (ObjectDisposedException) { }
                                catch (InvalidOperationException) { }
                            },
                            myCts.Token);
                        if (!myCts.IsCancellationRequested)
                            QuickSearchService.SaveIndexToDisk();
                    });
                    if (root.IsDisposed || myCts.IsCancellationRequested) return;
                    StopBusy();
                }
                if (myCts.IsCancellationRequested) return;

                lblEngine.Text = asFallback
                    ? Strings.T("🗂️ Everything không trả kết quả — đã tự chuyển sang index riêng.", "🗂️ Everything returned nothing — fell back to the own index.")
                    : Strings.T("🗂️ Đang dùng index riêng (xếp hạng thông minh).", "🗂️ Using local index (smart ranking).");
                var sw = Stopwatch.StartNew();
                var results = await Task.Run(() => QuickSearchService.SearchOwnIndex(query, myCts.Token));
                sw.Stop();
                searchElapsedMs = sw.Elapsed.TotalMilliseconds;
                if (root.IsDisposed || myCts.IsCancellationRequested) return;
                PopulateGrid(results);
            }

            try
            {
                bool useEverything = await Task.Run(QuickSearchService.TryFindEverything);
                if (root.IsDisposed || myCts.IsCancellationRequested) return;

                if (useEverything)
                {
                    lblEngine.Text = Strings.T("⚡ Đang dùng Everything + xếp hạng thông minh.", "⚡ Using Everything + smart ranking.");
                    var sw = Stopwatch.StartNew();
                    var results = await Task.Run(() => QuickSearchService.SearchViaEverything(query, myCts.Token));
                    sw.Stop();
                    searchElapsedMs = sw.Elapsed.TotalMilliseconds;
                    if (root.IsDisposed || myCts.IsCancellationRequested) return;

                    if (results.Count == 0 && !myCts.IsCancellationRequested)
                        await SearchViaOwnIndexAsync(asFallback: true);
                    else if (!myCts.IsCancellationRequested)
                        PopulateGrid(results);
                }
                else
                {
                    await SearchViaOwnIndexAsync(asFallback: false);
                }

                if (!root.IsDisposed && !myCts.IsCancellationRequested)
                {
                    string timeText = searchElapsedMs < 1000
                        ? $"{searchElapsedMs:N0} ms"
                        : Strings.T($"{searchElapsedMs / 1000:N2} giây", $"{searchElapsedMs / 1000:N2}s");
                    lblEngine.Text += Strings.T($" Tìm thấy {grid.Rows.Count} kết quả trong {timeText}.", $" Found {grid.Rows.Count} result(s) in {timeText}.");
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!root.IsDisposed && !myCts.IsCancellationRequested)
                    MessageBox.Show(Strings.T($"Lỗi khi tìm: {ex.Message}", $"Error searching: {ex.Message}"), "Quick Search", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnSearch.Enabled = true;
                    btnStop.Enabled = false;
                    StopBusy();
                }
                if (cts == myCts) cts = null;
                myCts.Dispose();
            }
        }

        // Search-as-you-type với debounce 220ms
        var debounceTimer = new System.Windows.Forms.Timer { Interval = 220 };
        debounceTimer.Tick += async (_, _) =>
        {
            debounceTimer.Stop();
            if (!isUserTyping || root.IsDisposed) return;
            isUserTyping = false;
            string q = txtQuery.Text.Trim();
            if (q.Length == 0 || q.Length >= 2)
                await RunSearchAsync(warnIfEmpty: false);
        };
        root.Disposed += (_, _) => debounceTimer.Dispose();

        txtQuery.TextChanged += (_, _) =>
        {
            isUserTyping = true;
            debounceTimer.Stop();
            debounceTimer.Start();
        };

        btnSearch.Click += async (_, _) =>
        {
            debounceTimer.Stop();
            isUserTyping = false;
            await RunSearchAsync(warnIfEmpty: true);
        };

        btnRefresh.Click += (_, _) =>
        {
            QuickSearchService.InvalidateOwnIndex();
            QuickSearchService.StartBackgroundRebuild();
            lblEngine.Text = Strings.T("🔄 Đang làm mới index nền...", "🔄 Rebuilding background index...");
        };

        btnStop.Click += (_, _) => cts?.Cancel();
        txtQuery.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                debounceTimer.Stop();
                isUserTyping = false;
                btnSearch.PerformClick();
            }
        };

        StackTop(root, lblStatus, searchBar, presetBar, lblSyntaxHint, lblBgIndex, barBgIndex, lblEngine, lblBusy, barBusy, card);
        return root;
    }
}
