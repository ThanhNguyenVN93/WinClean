using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFileSplitter
{
    public static Action<string>? RequestTarget;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        CancellationTokenSource? cts = null;

        var lblStatus = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                "Chia 1 file lớn thành nhiều phần nhỏ để dễ chép/gửi, rồi ghép lại đúng thứ tự bằng file manifest \".wcsplit\".",
                "Split a large file into smaller parts for easier copying/sending, then merge them back in order using the \".wcsplit\" manifest file."),
            Font = Theme.FontSmall,
            ForeColor = Theme.MutedText,
            AutoSize = false,
            Height = 36,
            AutoEllipsis = true,
            Padding = new Padding(0, 4, 0, 8),
        };

        var lblBusy = new Label { Dock = DockStyle.Top, Height = 20, Font = Theme.FontSmall, ForeColor = Theme.MutedText, Visible = false };
        var barBusy = ProgressBar(Theme.Primary);
        barBusy.Visible = false;
        var busyTimer = new System.Windows.Forms.Timer { Interval = 300 };
        busyTimer.Tick += (_, _) => barBusy.Value = (barBusy.Value + 10) % 100;
        void StartBusy(string message) { lblBusy.Text = message; lblBusy.Visible = true; barBusy.Value = 0; barBusy.Visible = true; busyTimer.Start(); }
        void StopBusy() { busyTimer.Stop(); lblBusy.Visible = false; barBusy.Visible = false; }
        root.Disposed += (_, _) => busyTimer.Dispose();

        // ===== Khu vực chia file =====
        var lblSplitTitle = new Label { Dock = DockStyle.Top, Text = Strings.T("✂️ Chia file", "✂️ Split a file"), Font = Theme.FontBase, ForeColor = Theme.TitleText, AutoSize = false, Height = 24 };

        var txtSplitFile = new Guna2TextBox { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = Strings.T("Chưa chọn file...", "No file selected..."), ForeColor = Theme.TitleText, FillColor = Theme.CardBg, BorderColor = Theme.CardBorder };
        var btnPickSplitFile = Button(Strings.T("📄 Chọn file", "📄 Pick File"));
        var splitFileBar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(0, 0, 0, 6) };
        btnPickSplitFile.Dock = DockStyle.Right;
        splitFileBar.Controls.Add(txtSplitFile);
        splitFileBar.Controls.Add(btnPickSplitFile);

        var cmbChunkSize = new Guna2ComboBox
        {
            Width = 200,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
        };
        cmbChunkSize.ItemsAppearance.BackColor = Theme.CardBg;
        cmbChunkSize.ItemsAppearance.ForeColor = Theme.TitleText;
        cmbChunkSize.ItemsAppearance.SelectedBackColor = Theme.Primary;
        cmbChunkSize.Items.AddRange(new object[]
        {
            Strings.T("10 MB / phần", "10 MB / part"),
            Strings.T("50 MB / phần", "50 MB / part"),
            Strings.T("100 MB / phần", "100 MB / part"),
            Strings.T("700 MB / phần (CD)", "700 MB / part (CD)"),
            Strings.T("4000 MB / phần (FAT32)", "4000 MB / part (FAT32)"),
        });
        cmbChunkSize.SelectedIndex = 2;
        var btnSplit = Button(Strings.T("✂️ Chia file", "✂️ Split File"), ButtonKind.Primary, enabled: false);
        var splitBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 12) };
        splitBar.Controls.AddRange(new Control[] { cmbChunkSize, btnSplit });

        // ===== Khu vực ghép file =====
        var lblMergeTitle = new Label { Dock = DockStyle.Top, Text = Strings.T("🧩 Ghép file", "🧩 Merge parts"), Font = Theme.FontBase, ForeColor = Theme.TitleText, AutoSize = false, Height = 24, Margin = new Padding(0, 8, 0, 0) };

        var txtManifest = new Guna2TextBox { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = Strings.T($"Chưa chọn file manifest ({FileSplitterService.ManifestExtension})...", $"No manifest file selected ({FileSplitterService.ManifestExtension})..."), ForeColor = Theme.TitleText, FillColor = Theme.CardBg, BorderColor = Theme.CardBorder };
        var btnPickManifest = Button(Strings.T("📄 Chọn manifest", "📄 Pick Manifest"));
        var manifestBar = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(0, 0, 0, 6) };
        btnPickManifest.Dock = DockStyle.Right;
        manifestBar.Controls.Add(txtManifest);
        manifestBar.Controls.Add(btnPickManifest);

        var btnMerge = Button(Strings.T("🧩 Ghép lại", "🧩 Merge"), ButtonKind.Primary, enabled: false);
        var mergeBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 12) };
        mergeBar.Controls.Add(btnMerge);

        RequestTarget = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path)) return;
            if (path.EndsWith(FileSplitterService.ManifestExtension, StringComparison.OrdinalIgnoreCase))
            {
                txtManifest.Text = path;
                btnMerge.Enabled = true;
            }
            else
            {
                txtSplitFile.Text = path;
                btnSplit.Enabled = true;
            }
        };

        var txtLog = new Guna2TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            Font = Theme.FontSmall,
            ScrollBars = ScrollBars.Vertical,
            FillColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            BorderColor = Theme.CardBorder,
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

        string? splitFilePath = null;
        btnPickSplitFile.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = Strings.T("Chọn file để chia", "Pick a file to split") };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                splitFilePath = ofd.FileName;
                txtSplitFile.Text = splitFilePath;
                btnSplit.Enabled = true;
            }
        };

        btnSplit.Click += async (_, _) =>
        {
            if (splitFilePath == null) return;
            long chunkMb = cmbChunkSize.SelectedIndex switch { 0 => 10, 1 => 50, 3 => 700, 4 => 4000, _ => 100 };
            long chunkBytes = chunkMb * 1024L * 1024L;

            btnSplit.Enabled = false;
            btnPickSplitFile.Enabled = false;
            btnMerge.Enabled = false;
            btnPickManifest.Enabled = false;
            txtLog.Clear();
            cts = new CancellationTokenSource();
            StartBusy(Strings.T("⏳ Đang chia file...", "⏳ Splitting file..."));

            try
            {
                string manifestPath = await Task.Run(() => FileSplitterService.SplitFile(
                    splitFilePath, chunkBytes,
                    line => { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); },
                    cts.Token));
                if (root.IsDisposed) return;
                AppendLog(Strings.T($"--- Hoàn tất. Manifest: {manifestPath} ---", $"--- Done. Manifest: {manifestPath} ---"));
                AppDataService.WriteLog("FileSplitter", "Split", splitFilePath);
            }
            catch (OperationCanceledException)
            {
                AppendLog(Strings.T("--- Đã dừng. ---", "--- Stopped. ---"));
            }
            catch (Exception ex)
            {
                AppendLog($"--- {Strings.T("Lỗi", "Error")}: {ex.Message} ---");
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    btnSplit.Enabled = true;
                    btnPickSplitFile.Enabled = true;
                    btnMerge.Enabled = true;
                    btnPickManifest.Enabled = true;
                }
            }
        };

        string? manifestFilePath = null;
        btnPickManifest.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = Strings.T("Chọn file manifest", "Pick a manifest file"), Filter = $"WinClean Split (*{FileSplitterService.ManifestExtension})|*{FileSplitterService.ManifestExtension}" };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                manifestFilePath = ofd.FileName;
                txtManifest.Text = manifestFilePath;
                btnMerge.Enabled = true;
            }
        };

        btnMerge.Click += async (_, _) =>
        {
            if (manifestFilePath == null) return;

            btnSplit.Enabled = false;
            btnPickSplitFile.Enabled = false;
            btnMerge.Enabled = false;
            btnPickManifest.Enabled = false;
            txtLog.Clear();
            cts = new CancellationTokenSource();
            StartBusy(Strings.T("⏳ Đang ghép file...", "⏳ Merging file..."));

            try
            {
                string outPath = await Task.Run(() => FileSplitterService.MergeParts(
                    manifestFilePath,
                    line => { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); },
                    cts.Token));
                if (root.IsDisposed) return;
                AppendLog(Strings.T($"--- Hoàn tất. File ghép: {outPath} ---", $"--- Done. Merged file: {outPath} ---"));
                AppDataService.WriteLog("FileSplitter", "Merge", outPath);
            }
            catch (OperationCanceledException)
            {
                AppendLog(Strings.T("--- Đã dừng. ---", "--- Stopped. ---"));
            }
            catch (Exception ex)
            {
                AppendLog($"--- {Strings.T("Lỗi", "Error")}: {ex.Message} ---");
            }
            finally
            {
                if (!root.IsDisposed)
                {
                    StopBusy();
                    btnSplit.Enabled = true;
                    btnPickSplitFile.Enabled = true;
                    btnMerge.Enabled = true;
                    btnPickManifest.Enabled = true;
                }
            }
        };

        root.Controls.Add(logCard);
        root.Controls.Add(mergeBar);
        root.Controls.Add(manifestBar);
        root.Controls.Add(lblMergeTitle);
        root.Controls.Add(splitBar);
        root.Controls.Add(splitFileBar);
        root.Controls.Add(lblSplitTitle);
        root.Controls.Add(barBusy);
        root.Controls.Add(lblBusy);
        root.Controls.Add(lblStatus);
        return root;
    }
}
