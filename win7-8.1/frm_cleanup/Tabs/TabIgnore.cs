using frm_cleanup.Core;
using frm_cleanup.UI;
using Guna.UI2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using static frm_cleanup.UI.UiHelpers;

namespace frm_cleanup.Tabs;

internal static class TabIgnore
{
    public static Panel Build()
    {
        var entries = AppDataService.LoadIgnoreList();
        var root = new Panel { AutoScroll = true, BackColor = Theme.MainBg, Padding = new Padding(4) };

        var btnAdd = Button(Strings.T("➕ Thêm thủ công", "➕ Add Manually"), ButtonKind.Primary);
        var btnDelete = Button(Strings.T("✕ Xóa", "✕ Delete"), ButtonKind.Danger);
        var btnExport = Button(Strings.T("• Xuất JSON", "• Export JSON"));
        var btnImport = Button(Strings.T("• Nhập JSON", "• Import JSON"));

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            AutoSize = false,
            Padding = new Padding(0, 0, 0, 8)
        };
        toolbar.Controls.AddRange(new Control[] { btnAdd, btnDelete, btnExport, btnImport });

        var lblInfo = SectionLabel(Strings.T("Danh sách bỏ qua — các registry key được bỏ qua khi quét.", "Ignore List — registry keys skipped during scans."));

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
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Registry Key", "Registry Key"), ReadOnly = true, FillWeight = 60 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Ngày thêm", "Added Date"), ReadOnly = true, FillWeight = 20 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = Strings.T("Lý do", "Reason"), ReadOnly = true, FillWeight = 20 });
        grid.DataError += (_, e) => e.ThrowException = false;

        var card = new Guna2Panel
        {
            Dock = DockStyle.Fill,
            BorderColor = Theme.CardBorder,
            BorderThickness = 1,
            BorderRadius = 7,
            FillColor = Theme.CardBg,
            Padding = new Padding(6)
        };
        card.Controls.Add(grid);

        void RefreshGrid()
        {
            grid.Rows.Clear();
            foreach (var e in entries)
            {
                int rowIdx = grid.Rows.Add(e.Key, e.AddedDate, e.Reason);
                grid.Rows[rowIdx].Tag = e;
            }
        }

        RefreshGrid();
        root.VisibleChanged += (_, _) =>
        {
            if (!root.Visible) return;
            entries = AppDataService.LoadIgnoreList();
            RefreshGrid();
        };

        btnAdd.Click += (_, _) =>
        {
            string input = PromptInput(root.FindForm(), Strings.T("Thêm Registry Key vào danh sách bỏ qua", "Add Registry Key to Ignore List"), Strings.T("Đường dẫn registry (vd: HKCU\\Software\\MyApp):", "Registry path (e.g. HKCU\\Software\\MyApp):"));
            string key = input.Trim();
            if (string.IsNullOrWhiteSpace(key)) return;
            if (entries.Any(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(Strings.T("Registry key này đã có trong danh sách bỏ qua.", "This registry key is already in the ignore list."), "Ignore List", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            entries.Add(new IgnoreEntry { Key = key, AddedDate = DateTime.Now.ToString("yyyy-MM-dd"), Reason = "user" });
            try
            {
                AppDataService.SaveIgnoreList(entries);
                RefreshGrid();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Không thể lưu danh sách bỏ qua: {ex.Message}", $"Could not save ignore list: {ex.Message}"), "Ignore List", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnDelete.Click += (_, _) =>
        {
            if (grid.SelectedRows.Count == 0) return;
            if (grid.SelectedRows[0].Tag is not IgnoreEntry entry) return;

            entries.Remove(entry);
            try
            {
                AppDataService.SaveIgnoreList(entries);
                RefreshGrid();
            }
            catch (Exception ex)
            {
                MessageBox.Show(Strings.T($"Không thể lưu danh sách bỏ qua: {ex.Message}", $"Could not save ignore list: {ex.Message}"), "Ignore List", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        btnExport.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog { Filter = "JSON files (*.json)|*.json", FileName = "ignore_registry.json" };
            if (sfd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                try
                {
                    File.WriteAllText(sfd.FileName, JsonSerializer.Serialize(entries, new JsonSerializerOptions { WriteIndented = true }));
                    MessageBox.Show(Strings.T("Đã xuất danh sách bỏ qua.", "Exported ignore list."), "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(Strings.T($"Xuất thất bại: {ex.Message}", $"Export failed: {ex.Message}"), "Export", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        };

        btnImport.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Filter = "JSON files (*.json)|*.json" };
            if (ofd.ShowDialog(root.FindForm()) == DialogResult.OK)
            {
                try
                {
                    var imported = JsonSerializer.Deserialize<List<IgnoreEntry>>(File.ReadAllText(ofd.FileName));
                    if (imported != null)
                    {
                        var existingKeys = entries.Select(e => e.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
                        foreach (var item in imported)
                        {
                            if (item is null || string.IsNullOrWhiteSpace(item.Key)) continue;
                            string trimmed = item.Key.Trim();
                            if (!existingKeys.Add(trimmed)) continue;

                            entries.Add(new IgnoreEntry
                            {
                                Key = trimmed,
                                AddedDate = string.IsNullOrWhiteSpace(item.AddedDate) ? DateTime.Now.ToString("yyyy-MM-dd") : item.AddedDate,
                                Reason = string.IsNullOrWhiteSpace(item.Reason) ? "imported" : item.Reason
                            });
                        }
                        AppDataService.SaveIgnoreList(entries);
                        RefreshGrid();
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(Strings.T($"Nhập thất bại: {ex.Message}", $"Import failed: {ex.Message}"), "Import", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        };

        root.Controls.Add(card);
        root.Controls.Add(lblInfo);
        root.Controls.Add(toolbar);
        return root;
    }

    private static string PromptInput(IWin32Window? owner, string title, string prompt)
    {
        using var form = new Form
        {
            ClientSize = new Size(406, 114),
            Text = title,
            StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false
        };
        var lbl = new Label { Left = 12, Top = 12, Width = 380, Text = prompt };
        var txt = new TextBox { Left = 12, Top = 36, Width = 380 };
        var ok = new System.Windows.Forms.Button { Text = "OK", Left = 232, Width = 75, Top = 72, DialogResult = DialogResult.OK };
        var cancel = new System.Windows.Forms.Button { Text = "Cancel", Left = 317, Width = 75, Top = 72, DialogResult = DialogResult.Cancel };
        form.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog(owner) == DialogResult.OK ? txt.Text : "";
    }
}
