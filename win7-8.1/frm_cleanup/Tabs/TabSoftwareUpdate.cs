using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabSoftwareUpdate
{
    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? cts = null;

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Quét phần mềm đã cài qua winget để tìm bản cập nhật mới — cần máy đã có sẵn winget.",
                "Scan apps installed via winget for available updates — requires winget to already be present."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 48,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var btnScan = Button(Strings.T("🔍 Quét bản cập nhật", "🔍 Scan for Updates"), ButtonKind.Primary);
        var btnUpdateSelected = Button(Strings.T("⬆️ Cập nhật đã chọn", "⬆️ Update Selected"), ButtonKind.Primary, enabled: false);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var chkIncludeBeta = new CheckBox
        {
            Text = Strings.T("Gồm cả bản beta/preview", "Include beta/preview versions"),
            AutoSize = true,
            Font = Theme.FontSmall,
            Margin = new Padding(8, 8, 0, 4),
        };
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { btnScan, btnUpdateSelected, btnStop, chkIncludeBeta });

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        int busySeconds = 0;
        busyTimer.Tick += (_, _) =>
        {
            busySeconds++;
            barBusy.Value = (barBusy.Value + 10) % 100;
            lblBusy.Text = Strings.T($"⏳ Đang xử lý... {busySeconds}s", $"⏳ Working... {busySeconds}s");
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
            Font = Theme.FontSmall,
        };
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 6, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Tên", "Name"), ReadOnly = true, FillWeight = 26, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Id", ReadOnly = true, FillWeight = 26, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Phiên bản", "Version"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Bản mới", "Available"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Trạng thái", "Status"), ReadOnly = true, FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            Height = 220,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(4),
            Margin = new Padding(0, 0, 0, 8),
        };
        gridCard.Controls.Add(grid);

        var txtLog = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderStyle = BorderStyle.None,
            Font = new System.Drawing.Font("Consolas", 9f),
        };
        var logCard = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        logCard.Controls.Add(txtLog);

        void AppendLog(string line)
        {
            if (txtLog.IsDisposed) return;
            txtLog.AppendText(line + Environment.NewLine);
        }

        void PopulateGrid(System.Collections.Generic.List<SoftwareUpdateInfo> items)
        {
            grid.Rows.Clear();
            foreach (var u in items)
            {
                int idx = grid.Rows.Add(false, u.Name, u.Id, u.Version, u.Available, Strings.T("Có bản mới", "Update available"));
                grid.Rows[idx].Tag = u;
            }
            btnUpdateSelected.Enabled = items.Count > 0;
        }

        void SafeAppendLog(string line)
        {
            if (root.IsDisposed) return;
            try { root.BeginInvoke(() => { if (!root.IsDisposed) AppendLog(line); }); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        root.Disposed += (_, _) => { cts?.Cancel(); cts?.Dispose(); cts = null; };

        btnScan.Click += async (_, _) =>
        {
            btnScan.Enabled = false;
            btnUpdateSelected.Enabled = false;
            btnStop.Enabled = true;
            grid.Rows.Clear();
            txtLog.Clear();
            cts?.Cancel();
            cts?.Dispose();
            var myCts = new CancellationTokenSource();
            cts = myCts;
            StartBusy(Strings.T("⏳ Đang quét bản cập nhật...", "⏳ Scanning for updates..."));

            try
            {
                var results = await Task.Run(() => SoftwareUpdateService.ScanUpgrades(SafeAppendLog, myCts.Token, chkIncludeBeta.Checked));
                if (root.IsDisposed) return;

                PopulateGrid(results);
                AppendLog("");
                AppendLog(results.Count == 0
                    ? Strings.T("Không có bản cập nhật nào.", "No updates available.")
                    : Strings.T($"Tìm thấy {results.Count} phần mềm có bản cập nhật.", $"Found {results.Count} app(s) with updates."));
            }
            catch (OperationCanceledException)
            {
                if (!root.IsDisposed)
                    AppendLog(Strings.T("Đã hủy quét.", "Scan cancelled."));
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi quét (cần cài winget): {ex.Message}", $"Error scanning (winget may not be installed): {ex.Message}"), "Software Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnUpdateSelected.Enabled = grid.Rows.Count > 0;
                    btnStop.Enabled = false;
                    StopBusy();
                }
                if (cts == myCts) cts = null;
                myCts.Dispose();
            }
        };

        btnStop.Click += (_, _) => cts?.Cancel();

        btnUpdateSelected.Click += async (_, _) =>
        {
            var rows = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[colCheck.Index].Value is true && r.Tag is SoftwareUpdateInfo)
                .ToList();
            if (rows.Count == 0)
            {
                MessageBox.Show(Strings.T("Vui lòng chọn ít nhất 1 phần mềm.", "Please select at least one app."), "Software Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                Strings.T($"Cập nhật {rows.Count} phần mềm đã chọn qua winget?", $"Update {rows.Count} selected app(s) via winget?"),
                "Software Update", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;

            btnScan.Enabled = false;
            btnUpdateSelected.Enabled = false;
            btnStop.Enabled = true;
            cts?.Cancel();
            cts?.Dispose();
            var myCts = new CancellationTokenSource();
            cts = myCts;
            StartBusy(Strings.T("⏳ Đang cập nhật...", "⏳ Updating..."));

            try
            {
                foreach (var row in rows)
                {
                    if (myCts.IsCancellationRequested) break;
                    var u = (SoftwareUpdateInfo)row.Tag!;
                    row.Cells[5].Value = Strings.T("Đang cập nhật...", "Updating...");
                    AppendLog($"=== winget upgrade --id {u.Id} ===");

                    var upgradeResult = await Task.Run(() => SoftwareUpdateService.UpgradePackage(
                        u.Id, u.Version, SafeAppendLog, myCts.Token));

                    if (root.IsDisposed) return;

                    string status = upgradeResult.Success
                        ? (upgradeResult.RebootRequired ? Strings.T("Đã cập nhật (cần khởi động lại)", "Updated (restart required)") : Strings.T("Đã cập nhật", "Updated"))
                        : Strings.T("Lỗi", "Error");
                    row.Cells[5].Value = status;
                    AppDataService.WriteLog("SoftwareUpdate", "UpgradePackage", $"{u.Id} success={upgradeResult.Success} reboot={upgradeResult.RebootRequired}");
                }
            }
            catch (Exception ex)
            {
                if (!root.IsDisposed)
                    MessageBox.Show(Strings.T($"Lỗi khi cập nhật: {ex.Message}", $"Error updating: {ex.Message}"), "Software Update", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    btnScan.Enabled = true;
                    btnUpdateSelected.Enabled = grid.Rows.Count > 0;
                    btnStop.Enabled = false;
                    StopBusy();
                }
                if (cts == myCts) cts = null;
                myCts.Dispose();
            }
        };

        root.Controls.Add(logCard);
        root.Controls.Add(gridCard);
        root.Controls.Add(toolbar);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(lblStatus);
        return root;
    }
}
