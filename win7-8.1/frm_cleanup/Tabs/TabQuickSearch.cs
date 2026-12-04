using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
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

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Tìm file/thư mục theo tên trên toàn bộ ổ đĩa. Tự dùng Everything (nếu máy đã cài) để tìm tức thì, không thì tự xây index tạm 1 lần rồi tìm trong đó.",
                "Find files/folders by name across all drives. Uses Everything (if installed) for instant results, otherwise builds a temporary index once and searches that."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 48,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var txtQuery = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = Strings.T("Nhập tên file/thư mục cần tìm...", "Type a file/folder name to search..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var btnSearch = Button(Strings.T("🔍 Tìm", "🔍 Search"), ButtonKind.Primary);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var searchBar = new Panel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(0, 0, 0, 8) };
        btnSearch.Dock = DockStyle.Right;
        btnStop.Dock = DockStyle.Right;
        var spacer1 = new Panel { Dock = DockStyle.Right, Width = 8 };
        var spacer2 = new Panel { Dock = DockStyle.Right, Width = 8 };
        searchBar.Controls.Add(txtQuery);
        searchBar.Controls.Add(spacer1);
        searchBar.Controls.Add(btnStop);
        searchBar.Controls.Add(spacer2);
        searchBar.Controls.Add(btnSearch);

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
        int busySeconds = 0;
        busyTimer.Tick += (_, _) =>
        {
            busySeconds++;
            barBusy.Value = (barBusy.Value + 10) % 100;
        };

        void StartBusy(string message)
        {
            busySeconds = 0;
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

        // Thanh tiến trình nhỏ theo dõi index nền (build lúc app khởi động) - hiện tự động, không cần bấm Search.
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
                lblBgIndex.Text = Strings.T($"🗂️ Đang xây index nền: {QuickSearchService.IndexedCount:N0} mục...", $"🗂️ Building background index: {QuickSearchService.IndexedCount:N0} item(s)...");
            }
            else
            {
                lblBgIndex.Visible = false;
                barBgIndex.Visible = false;
            }
        };
        bgIndexTimer.Start();
        root.Disposed += (_, _) => bgIndexTimer.Dispose();

        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = Theme.CardBg,
            BorderStyle = BorderStyle.None,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            Font = Theme.FontSmall,
        };
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 26, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 12, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 62, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || grid.Rows[e.RowIndex].Tag is not QuickSearchResult r) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{r.Path}\"") { UseShellExecute = true });
            }
            catch { }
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

        void PopulateGrid(System.Collections.Generic.List<QuickSearchResult> results)
        {
            grid.Rows.Clear();
            foreach (var r in results)
            {
                int idx = grid.Rows.Add(r.Name, r.IsFolder ? Strings.T("Thư mục", "Folder") : Strings.T("File", "File"), r.Path);
                grid.Rows[idx].Tag = r;
            }
        }

        root.Disposed += (_, _) => { cts?.Cancel(); cts?.Dispose(); cts = null; };

        btnSearch.Click += async (_, _) =>
        {
            string query = txtQuery.Text.Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                MessageBox.Show(Strings.T("Vui lòng nhập từ khóa cần tìm.", "Please enter a search term."), "Quick Search", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            btnSearch.Enabled = false;
            btnStop.Enabled = true;
            grid.Rows.Clear();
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
                    if (root.IsDisposed) return;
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
                    if (root.IsDisposed) return;
                    StopBusy();
                }
                if (myCts.IsCancellationRequested) return;
                lblEngine.Text = asFallback
                    ? Strings.T("🗂️ Everything không trả kết quả — đã tự chuyển sang index riêng.", "🗂️ Everything returned nothing — fell back to the own index.")
                    : Strings.T("🗂️ Đang dùng index tạm trong bộ nhớ.", "🗂️ Using in-memory temporary index.");
                var sw = Stopwatch.StartNew();
                var results = await Task.Run(() => QuickSearchService.SearchOwnIndex(query));
                sw.Stop();
                searchElapsedMs = sw.Elapsed.TotalMilliseconds;
                if (root.IsDisposed) return;
                PopulateGrid(results);
            }

            try
            {
                bool useEverything = await Task.Run(QuickSearchService.TryFindEverything);
                if (root.IsDisposed || myCts.IsCancellationRequested) return;

                if (useEverything)
                {
                    lblEngine.Text = Strings.T("⚡ Đang dùng Everything (tìm tức thì).", "⚡ Using Everything (instant search).");
                    var sw = Stopwatch.StartNew();
                    var results = await Task.Run(() => QuickSearchService.SearchViaEverything(query, myCts.Token));
                    sw.Stop();
                    searchElapsedMs = sw.Elapsed.TotalMilliseconds;
                    if (root.IsDisposed) return;

                    if (results.Count == 0 && !myCts.IsCancellationRequested)
                        await SearchViaOwnIndexAsync(asFallback: true); // Everything không có instance chạy ngầm thực sự -> fallback âm thầm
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
                        ? Strings.T($"{searchElapsedMs:N0} ms", $"{searchElapsedMs:N0} ms")
                        : Strings.T($"{searchElapsedMs / 1000:N2} giây", $"{searchElapsedMs / 1000:N2}s");
                    lblEngine.Text += Strings.T($" Tìm thấy {grid.Rows.Count} kết quả trong {timeText}.", $" Found {grid.Rows.Count} result(s) in {timeText}.");
                }
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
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
        };

        btnStop.Click += (_, _) => cts?.Cancel();
        txtQuery.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; btnSearch.PerformClick(); }
        };

        root.Controls.Add(card);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(lblEngine);
        root.Controls.Add(barBgIndex);
        root.Controls.Add(lblBgIndex);
        root.Controls.Add(searchBar);
        root.Controls.Add(lblStatus);
        return root;
    }
}
