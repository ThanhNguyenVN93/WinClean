using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabFileEncrypter
{
    public static Action<string>? RequestAddTarget;

    public static Panel Build()
    {
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };
        var items = new List<string>();
        CancellationTokenSource? cts = null;

        var lblWarning = new Label
        {
            Dock = DockStyle.Top,
            Text = Strings.T(
                $"⚠️ CẢNH BÁO: File mã hoá sẽ có đuôi \"{FileEncrypterService.Extension}\" và file gốc sẽ bị xoá. QUÊN MẬT KHẨU = MẤT FILE VĨNH VIỄN, không ai khôi phục được, kể cả WinClean.",
                $"⚠️ WARNING: Encrypted files get a \"{FileEncrypterService.Extension}\" extension and the original is deleted. FORGETTING THE PASSWORD = PERMANENT DATA LOSS — nobody, not even WinClean, can recover it."),
            Font = Theme.FontBase,
            ForeColor = Theme.Danger,
            AutoSize = false,
            Height = 54,
            AutoEllipsis = false,
            Padding = new Padding(0, 4, 0, 8),
        };

        var btnAddFile = Button(Strings.T("📄 Thêm file", "📄 Add File"));
        var btnAddFolder = Button(Strings.T("📁 Thêm thư mục", "📁 Add Folder"));
        var btnRemoveSelected = Button(Strings.T("✖ Bỏ khỏi danh sách", "✖ Remove"));
        var addBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        addBar.Controls.AddRange(new Control[] { btnAddFile, btnAddFolder, btnRemoveSelected });

        var rdoEncrypt = new RadioButton { Text = Strings.T("🔒 Mã hoá", "🔒 Encrypt"), AutoSize = true, Checked = true, Font = Theme.FontSmall, ForeColor = Theme.TitleText, Margin = new Padding(0, 6, 16, 0) };
        var rdoDecrypt = new RadioButton { Text = Strings.T("🔓 Giải mã", "🔓 Decrypt"), AutoSize = true, Font = Theme.FontSmall, ForeColor = Theme.TitleText, Margin = new Padding(0, 6, 0, 0) };
        var modeBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 4) };
        modeBar.Controls.AddRange(new Control[] { rdoEncrypt, rdoDecrypt });

        var txtPassword = new Guna2TextBox
        {
            Width = 220,
            PasswordChar = '●',
            PlaceholderText = Strings.T("Mật khẩu...", "Password..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var txtPasswordConfirm = new Guna2TextBox
        {
            Width = 220,
            PasswordChar = '●',
            PlaceholderText = Strings.T("Nhập lại mật khẩu...", "Confirm password..."),
            ForeColor = Theme.TitleText,
            FillColor = Theme.CardBg,
            BorderColor = Theme.CardBorder,
        };
        var chkShowPassword = new CheckBox { Text = Strings.T("Hiện mật khẩu", "Show password"), AutoSize = true, Font = Theme.FontSmall, ForeColor = Theme.TitleText, Margin = new Padding(8, 6, 0, 0) };
        chkShowPassword.CheckedChanged += (_, _) =>
        {
            char ch = chkShowPassword.Checked ? '\0' : '●';
            txtPassword.PasswordChar = ch;
            txtPasswordConfirm.PasswordChar = ch;
        };

        var passwordBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        passwordBar.Controls.AddRange(new Control[] { txtPassword, txtPasswordConfirm, chkShowPassword });

        void UpdatePasswordConfirmVisibility()
        {
            txtPasswordConfirm.Visible = rdoEncrypt.Checked; // giải mã không cần nhập lại
        }
        rdoEncrypt.CheckedChanged += (_, _) => UpdatePasswordConfirmVisibility();
        UpdatePasswordConfirmVisibility();

        var chkConfirmUnderstand = new CheckBox
        {
            Text = Strings.T("Tôi hiểu quên mật khẩu là mất file vĩnh viễn", "I understand forgetting the password means permanent data loss"),
            AutoSize = true,
            Font = Theme.FontSmall,
            ForeColor = Theme.Danger,
            Margin = new Padding(0, 6, 0, 0),
        };

        var btnStart = Button(Strings.T("🔒 Bắt đầu", "🔒 Start"), ButtonKind.Danger, enabled: false);
        var btnStop = Button(Strings.T("⛔ Dừng", "⛔ Stop"), ButtonKind.Danger, enabled: false);
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        toolbar.Controls.AddRange(new Control[] { btnStart, btnStop });

        var optionsPanel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Padding = new Padding(0, 0, 0, 8) };
        optionsPanel.Controls.Add(chkConfirmUnderstand);

        var grid = new DataGridView
        {
            Dock = DockStyle.Top,
            Height = 160,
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
        var colCheck = new DataGridViewCheckBoxColumn { HeaderText = "", FillWeight = 8, Resizable = DataGridViewTriState.False };
        grid.Columns.Add(colCheck);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Đường dẫn", "Path"), ReadOnly = true, FillWeight = 72, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Loại", "Type"), ReadOnly = true, FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.DataError += (_, e) => e.ThrowException = false;

        var gridCard = new Guna2Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6),
        };
        gridCard.Controls.Add(grid);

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

        void RefreshGrid()
        {
            grid.Rows.Clear();
            foreach (var path in items)
            {
                bool isDir = Directory.Exists(path);
                int idx = grid.Rows.Add(false, path, isDir ? Strings.T("Thư mục", "Folder") : Strings.T("File", "File"));
                grid.Rows[idx].Tag = path;
            }
        }

        void UpdateStartEnabled()
        {
            btnStart.Enabled = items.Count > 0 && chkConfirmUnderstand.Checked;
        }

        RequestAddTarget = path =>
        {
            if (root.IsDisposed || string.IsNullOrWhiteSpace(path)) return;
            if (File.Exists(path) || Directory.Exists(path))
            {
                if (!items.Contains(path)) items.Add(path);
                if (path.EndsWith(FileEncrypterService.Extension, StringComparison.OrdinalIgnoreCase))
                    rdoDecrypt.Checked = true;
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        chkConfirmUnderstand.CheckedChanged += (_, _) => UpdateStartEnabled();

        btnAddFile.Click += (_, _) =>
        {
            string filter = rdoDecrypt.Checked
                ? Strings.T($"File đã mã hoá (*{FileEncrypterService.Extension})|*{FileEncrypterService.Extension}|Tất cả file (*.*)|*.*", $"Encrypted files (*{FileEncrypterService.Extension})|*{FileEncrypterService.Extension}|All files (*.*)|*.*")
                : Strings.T("Tất cả file (*.*)|*.*", "All files (*.*)|*.*");
            using var ofd = new OpenFileDialog { Title = Strings.T("Chọn file", "Pick file(s)"), Multiselect = true, Filter = filter };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                foreach (var f in ofd.FileNames)
                    if (!items.Contains(f)) items.Add(f);
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        btnAddFolder.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = Strings.T("Chọn thư mục", "Pick a folder") };
            if (fbd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                if (!items.Contains(fbd.SelectedPath)) items.Add(fbd.SelectedPath);
                RefreshGrid();
                UpdateStartEnabled();
            }
        };

        btnRemoveSelected.Click += (_, _) =>
        {
            var toRemove = grid.Rows.Cast<DataGridViewRow>()
                .Where(r => r.Cells[0].Value is true && r.Tag is string)
                .Select(r => (string)r.Tag!)
                .ToList();
            foreach (var path in toRemove) items.Remove(path);
            RefreshGrid();
            UpdateStartEnabled();
        };

        void AppendLog(string line)
        {
            if (txtLog.IsDisposed) return;
            txtLog.AppendText(line + Environment.NewLine);
        }

        btnStart.Click += async (_, _) =>
        {
            if (items.Count == 0) return;
            bool encrypt = rdoEncrypt.Checked;
            string password = txtPassword.Text;

            if (string.IsNullOrEmpty(password))
            {
                MessageBox.Show(Strings.T("Vui lòng nhập mật khẩu.", "Please enter a password."), "File Encrypter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (encrypt && password != txtPasswordConfirm.Text)
            {
                MessageBox.Show(Strings.T("Mật khẩu nhập lại không khớp.", "Password confirmation does not match."), "File Encrypter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (encrypt)
            {
                var confirm = MessageBox.Show(
                    Strings.T($"Mã hoá {items.Count} mục đã chọn? File gốc sẽ bị XOÁ sau khi mã hoá xong, chỉ còn file \"{FileEncrypterService.Extension}\". Quên mật khẩu sẽ mất dữ liệu vĩnh viễn.",
                               $"Encrypt {items.Count} selected item(s)? The original files will be DELETED after encryption, leaving only the \"{FileEncrypterService.Extension}\" file. Forgetting the password means permanent data loss."),
                    Strings.T("Xác nhận mã hoá", "Confirm Encryption"), MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (confirm != DialogResult.Yes) return;
            }

            btnStart.Enabled = false;
            btnStop.Enabled = true;
            btnAddFile.Enabled = false;
            btnAddFolder.Enabled = false;
            btnRemoveSelected.Enabled = false;
            txtLog.Clear();
            cts = new CancellationTokenSource();

            var toProcess = items.ToList();
            int done = 0, failed = 0;

            foreach (var path in toProcess)
            {
                if (cts.IsCancellationRequested) break;
                AppendLog($"=== {path} ===");
                try
                {
                    await Task.Run(() =>
                    {
                        void OnLine(string line) { if (!root.IsDisposed) root.BeginInvoke(() => AppendLog(line)); }

                        if (encrypt)
                        {
                            if (Directory.Exists(path))
                                FileEncrypterService.EncryptFolder(path, password, OnLine, cts.Token);
                            else if (File.Exists(path))
                                FileEncrypterService.EncryptFile(path, password, cts.Token);
                        }
                        else
                        {
                            if (Directory.Exists(path))
                                FileEncrypterService.DecryptFolder(path, password, OnLine, cts.Token);
                            else if (File.Exists(path))
                            {
                                bool ok = FileEncrypterService.DecryptFile(path, password, cts.Token);
                                if (!ok) throw new InvalidOperationException(Strings.T("Sai mật khẩu.", "Wrong password."));
                            }
                        }
                    });
                    done++;
                    AppendLog(Strings.T("  => Hoàn tất.", "  => Done."));
                }
                catch (OperationCanceledException)
                {
                    AppendLog(Strings.T("  => Đã dừng.", "  => Stopped."));
                    break;
                }
                catch (Exception ex)
                {
                    failed++;
                    AppendLog($"  => {Strings.T("Lỗi", "Error")}: {ex.Message}");
                }

                if (root.IsDisposed) return;
                if (encrypt) items.Remove(path); // file gốc đã bị thay bằng .wcenc
            }

            if (root.IsDisposed) return;

            RefreshGrid();
            AppDataService.WriteLog("FileEncrypter", encrypt ? "Encrypt" : "Decrypt", $"{done} ok, {failed} failed");
            AppendLog($"--- {Strings.T("Hoàn tất", "Done")}: {done} {Strings.T("thành công", "succeeded")}, {failed} {Strings.T("lỗi", "failed")} ---");

            btnStart.Enabled = false;
            btnStop.Enabled = false;
            btnAddFile.Enabled = true;
            btnAddFolder.Enabled = true;
            btnRemoveSelected.Enabled = true;
            UpdateStartEnabled();
        };

        btnStop.Click += (_, _) => cts?.Cancel();

        root.Controls.Add(logCard);
        root.Controls.Add(gridCard);
        root.Controls.Add(toolbar);
        root.Controls.Add(optionsPanel);
        root.Controls.Add(passwordBar);
        root.Controls.Add(modeBar);
        root.Controls.Add(addBar);
        root.Controls.Add(lblWarning);
        return root;
    }
}
