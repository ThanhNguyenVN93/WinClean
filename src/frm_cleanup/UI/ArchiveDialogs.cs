using frm_cleanup.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace frm_cleanup.UI;

public sealed class PasswordPromptForm : Form
{
    private readonly TextBox _txtPwd;
    private readonly CheckBox _chkSave;
    public string Password => _txtPwd.Text;
    public bool SaveToStore => _chkSave.Checked;

    public PasswordPromptForm(string title, string prompt)
    {
        Text = title;
        Size = new Size(420, 210);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;

        var lbl = new Label
        {
            Text = prompt,
            Location = new Point(16, 16),
            Size = new Size(370, 36),
            ForeColor = Theme.TitleText,
            UseMnemonic = false
        };

        _txtPwd = new TextBox
        {
            Location = new Point(16, 56),
            Size = new Size(310, 25),
            UseSystemPasswordChar = true,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText
        };

        var chkShow = new CheckBox
        {
            Text = Strings.T("Hiện", "Show"),
            Location = new Point(332, 58),
            AutoSize = true,
            ForeColor = Theme.DescText
        };
        chkShow.CheckedChanged += (_, _) => _txtPwd.UseSystemPasswordChar = !chkShow.Checked;

        _chkSave = new CheckBox
        {
            Text = Strings.T("Lưu vào danh sách mật khẩu quen dùng (DPAPI)", "Save to frequent passwords (DPAPI)"),
            Location = new Point(16, 92),
            AutoSize = true,
            Checked = true,
            ForeColor = Theme.DescText
        };

        var btnOk = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(216, 128),
            Size = new Size(80, 30),
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };
        btnOk.FlatAppearance.BorderSize = 0;

        var btnCancel = new Button
        {
            Text = Strings.T("Hủy", "Cancel"),
            DialogResult = DialogResult.Cancel,
            Location = new Point(304, 128),
            Size = new Size(80, 30),
            BackColor = Theme.BtnBg,
            ForeColor = Theme.BtnText,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };

        AcceptButton = btnOk;
        CancelButton = btnCancel;
        Controls.AddRange(new Control[] { lbl, _txtPwd, chkShow, _chkSave, btnOk, btnCancel });
    }
}

public sealed class PasswordManagerForm : Form
{
    private readonly ListBox _lst;
    private readonly TextBox _txtNew;
    private readonly List<string> _passwords;

    public PasswordManagerForm()
    {
        Text = Strings.T("🔑 Quản lý mật khẩu hay dùng (DPAPI)", "🔑 Frequent Passwords Manager (DPAPI)");
        Size = new Size(460, 360);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;

        var lbl = new Label
        {
            Text = Strings.T("Danh sách mật khẩu được mã hóa an toàn theo tài khoản Windows.\nỨng dụng sẽ tự động thử các mật khẩu này khi mở Archive.",
                "Passwords are encrypted per Windows user via DPAPI.\nWinClean will auto-try these when opening encrypted archives."),
            Location = new Point(16, 12),
            Size = new Size(412, 36),
            ForeColor = Theme.DescText,
            UseMnemonic = false
        };

        _passwords = PasswordStore.LoadPasswords();
        _lst = new ListBox
        {
            Location = new Point(16, 54),
            Size = new Size(412, 180),
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText
        };
        RefreshList(masked: true);

        var chkReveal = new CheckBox
        {
            Text = Strings.T("Hiện mật khẩu", "Reveal passwords"),
            Location = new Point(16, 240),
            AutoSize = true,
            ForeColor = Theme.DescText
        };
        chkReveal.CheckedChanged += (_, _) => RefreshList(!chkReveal.Checked);

        _txtNew = new TextBox
        {
            Location = new Point(16, 272),
            Size = new Size(240, 26),
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            PlaceholderText = Strings.T("Nhập mật khẩu mới...", "New password...")
        };

        var btnAdd = new Button
        {
            Text = Strings.T("+ Thêm", "+ Add"),
            Location = new Point(264, 270),
            Size = new Size(76, 28),
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };
        btnAdd.FlatAppearance.BorderSize = 0;
        btnAdd.Click += (_, _) =>
        {
            string p = _txtNew.Text;
            if (string.IsNullOrEmpty(p)) return;
            if (!_passwords.Contains(p))
            {
                _passwords.Insert(0, p);
                PasswordStore.SavePasswords(_passwords);
                RefreshList(!chkReveal.Checked);
            }
            _txtNew.Clear();
        };

        var btnDel = new Button
        {
            Text = Strings.T("Xóa", "Remove"),
            Location = new Point(348, 270),
            Size = new Size(80, 28),
            BackColor = Theme.Danger,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };
        btnDel.FlatAppearance.BorderSize = 0;
        btnDel.Click += (_, _) =>
        {
            int idx = _lst.SelectedIndex;
            if (idx >= 0 && idx < _passwords.Count)
            {
                _passwords.RemoveAt(idx);
                PasswordStore.SavePasswords(_passwords);
                RefreshList(!chkReveal.Checked);
            }
        };

        Controls.AddRange(new Control[] { lbl, _lst, chkReveal, _txtNew, btnAdd, btnDel });
    }

    private void RefreshList(bool masked)
    {
        _lst.Items.Clear();
        foreach (var p in _passwords)
            _lst.Items.Add(masked ? new string('•', Math.Max(6, p.Length)) : p);
    }
}

public sealed class InputPromptForm : Form
{
    private readonly TextBox _txt;
    public string InputText => _txt.Text;

    public InputPromptForm(string title, string label, string defaultValue = "")
    {
        Text = title;
        Size = new Size(400, 165);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;

        var lbl = new Label { Text = label, Location = new Point(16, 14), AutoSize = true, ForeColor = Theme.TitleText, UseMnemonic = false };
        _txt = new TextBox
        {
            Text = defaultValue,
            Location = new Point(16, 40),
            Size = new Size(352, 25),
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText
        };
        _txt.SelectAll();

        var btnOk = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(200, 82),
            Size = new Size(80, 28),
            BackColor = Theme.Primary,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };
        btnOk.FlatAppearance.BorderSize = 0;

        var btnCancel = new Button
        {
            Text = Strings.T("Hủy", "Cancel"),
            DialogResult = DialogResult.Cancel,
            Location = new Point(288, 82),
            Size = new Size(80, 28),
            BackColor = Theme.BtnBg,
            ForeColor = Theme.BtnText,
            FlatStyle = FlatStyle.Flat,
            UseMnemonic = false
        };

        AcceptButton = btnOk;
        CancelButton = btnCancel;
        Controls.AddRange(new Control[] { lbl, _txt, btnOk, btnCancel });
    }
}

public sealed class ArchiveEntryPropsForm : Form
{
    public ArchiveEntryPropsForm(ArchiveEntry entry)
    {
        Text = Strings.T("Thuộc tính", "Properties") + " - " + entry.Name;
        Size = new Size(440, 320);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.MainBg;
        ForeColor = Theme.TitleText;

        double ratio = entry.Size > 0 ? (double)entry.PackedSize / entry.Size * 100.0 : 0;
        var rows = new (string K, string V)[]
        {
            (Strings.T("Tên:", "Name:"), entry.Name),
            (Strings.T("Đường dẫn:", "Path:"), entry.FullPath),
            (Strings.T("Loại:", "Type:"), entry.IsDirectory ? Strings.T("Thư mục", "Folder") : Strings.T("Tệp tin", "File")),
            (Strings.T("Kích thước gốc:", "Size:"), $"{entry.Size:N0} bytes"),
            (Strings.T("Kích thước nén:", "Packed Size:"), $"{entry.PackedSize:N0} bytes ({ratio:F1}%)"),
            (Strings.T("Ngày sửa:", "Modified:"), entry.Modified?.ToString("yyyy-MM-dd HH:mm:ss") ?? "-"),
            ("CRC32:", string.IsNullOrEmpty(entry.Crc) ? "-" : entry.Crc),
            (Strings.T("Phương thức:", "Method:"), string.IsNullOrEmpty(entry.Method) ? "-" : entry.Method),
            (Strings.T("Thuộc tính:", "Attributes:"), string.IsNullOrEmpty(entry.Attributes) ? "-" : entry.Attributes),
            (Strings.T("Mã hóa:", "Encrypted:"), entry.Encrypted ? Strings.T("Có", "Yes") : Strings.T("Không", "No")),
        };

        var txt = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BackColor = Theme.CardBg,
            ForeColor = Theme.TitleText,
            Font = new Font("Consolas", 9.5f),
            BorderStyle = BorderStyle.None,
            Text = string.Join(Environment.NewLine, rows.Select(r => $"{r.K,-18} {r.V}"))
        };

        var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14) };
        panel.Controls.Add(txt);
        Controls.Add(panel);
    }
}
