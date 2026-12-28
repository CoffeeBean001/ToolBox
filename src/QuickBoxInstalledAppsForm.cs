// 「识别本机已安装应用」选择框（收纳盒主界面板块与 Ctrl+X 小窗共用）：
// 扫描开始菜单快捷方式 + 卸载注册表，列出应用（默认勾选尚未收纳的），
// 可以搜索筛选、全选 / 全不选，并选择导入到哪个分组；点导入后直接把项目加进传进来的 AppData。
// 本窗口只负责往 data.Items 里追加，不负责落盘 —— 调用方在关闭后统一 Save / 刷新。

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using QuickBox.Models;
using QuickBox.Services;

namespace VbeComplete
{
    internal sealed class InstalledAppsForm : Form
    {
        private sealed class AppRow
        {
            public InstalledApp App;
            public bool AlreadyAdded;
            public bool Checked;
            public int ImageIndex;
            public string SearchText;
        }

        private sealed class GroupOption
        {
            public string Id;
            public string Name;
            public override string ToString() => Name;
        }

        private readonly AppData _data;
        private readonly string _defaultGroupId;
        private readonly Font _uiFont;
        private readonly Font _boldFont;
        private readonly Font _descFont;

        private readonly Label _countLabel;
        private readonly TextBox _search;
        private readonly ListView _list;
        private readonly ImageList _images;
        private readonly ComboBox _groupCombo;
        private readonly Button _importBtn;
        private readonly Button _cancelBtn;

        private readonly List<AppRow> _allRows = new List<AppRow>();
        private readonly List<AppRow> _visibleRows = new List<AppRow>();
        private string _filter = string.Empty;
        private bool _syncing;
        private bool _importing;

        public int ScannedCount { get; private set; }
        public int AddedCount { get; private set; }
        public int SkippedCount { get; private set; }
        public List<string> AddedIds { get; private set; } = new List<string>();

        public InstalledAppsForm(AppData data, string defaultGroupId)
        {
            _data = data;
            _defaultGroupId = defaultGroupId;

            Text = "识别本机已安装应用";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            BackColor = UiTheme.Body;
            ClientSize = new Size(760, 580);
            MinimumSize = new Size(560, 440);
            KeyPreview = true;

            _uiFont = new Font("Microsoft YaHei UI", 9f);
            _boldFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
            _descFont = new Font("Microsoft YaHei UI", 8.25f);
            Font = _uiFont;

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiTheme.Body,
                Padding = new Padding(14, 12, 14, 12),
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // ---- 标题 / 计数 ----
            var head = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                BackColor = UiTheme.Body,
                Margin = new Padding(0, 0, 0, 4),
            };
            var title = UiTheme.Label("识别本机已安装应用", UiTheme.Text, _boldFont);
            title.Margin = new Padding(0, 0, 14, 0);
            _countLabel = UiTheme.Label("正在识别本机已安装的应用…", UiTheme.Muted, _descFont);
            _countLabel.Margin = new Padding(0, 8, 0, 0);
            head.Controls.Add(title);
            head.Controls.Add(_countLabel);
            root.Controls.Add(head, 0, 0);

            // ---- 搜索 / 全选 ----
            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = true,
                BackColor = UiTheme.Body,
                Margin = new Padding(0, 2, 0, 6),
            };
            var searchLabel = UiTheme.Label("搜索", UiTheme.Muted, _descFont);
            searchLabel.Margin = new Padding(0, 9, 6, 0);
            _search = new TextBox
            {
                Width = 210,
                PlaceholderText = "应用名称…",
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.Card,
                ForeColor = UiTheme.Text,
                Margin = new Padding(0, 4, 12, 4),
            };
            _search.TextChanged += (s, e) =>
            {
                _filter = _search.Text.Trim();
                ApplyFilter();
            };
            var selectAll = UiTheme.Plain("全选", 62);
            selectAll.Margin = new Padding(0, 2, 6, 4);
            selectAll.Click += (s, e) => SetVisibleChecked(true);
            var selectNone = UiTheme.Plain("全不选", 70);
            selectNone.Margin = new Padding(0, 2, 0, 4);
            selectNone.Click += (s, e) => SetVisibleChecked(false);
            toolbar.Controls.Add(searchLabel);
            toolbar.Controls.Add(_search);
            toolbar.Controls.Add(selectAll);
            toolbar.Controls.Add(selectNone);
            root.Controls.Add(toolbar, 0, 1);

            // ---- 应用列表 ----
            _images = new ImageList
            {
                ColorDepth = ColorDepth.Depth32Bit,
                ImageSize = new Size(24, 24),
                TransparentColor = Color.Transparent,
            };
            _list = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = false,
                CheckBoxes = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.Card,
                ForeColor = UiTheme.Text,
                Font = _uiFont,
                SmallImageList = _images,
                Margin = new Padding(0),
            };
            _list.Columns.Add("应用", 250);
            _list.Columns.Add("版本", 86);
            _list.Columns.Add("来源", 72);
            _list.Columns.Add("状态", 90);
            _list.Columns.Add("位置", 260);
            _list.ItemChecked += (s, e) =>
            {
                if (_syncing) return;
                if (e.Item.Tag is AppRow row) row.Checked = e.Item.Checked;
                UpdateActionState();
            };
            _list.Resize += (s, e) => LayoutColumns();
            root.Controls.Add(_list, 0, 2);

            // ---- 底栏：导入到分组 + 取消 / 导入 ----
            var bottom = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = UiTheme.Body,
                Margin = new Padding(0, 8, 0, 0),
            };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var left = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                WrapContents = false,
                BackColor = UiTheme.Body,
                Margin = new Padding(0, 2, 0, 0),
            };
            var groupLabel = UiTheme.Label("导入到分组：", UiTheme.Muted, _descFont);
            groupLabel.Margin = new Padding(0, 8, 6, 0);
            _groupCombo = new ComboBox
            {
                Width = 200,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiTheme.Card,
                ForeColor = UiTheme.Text,
                Font = _uiFont,
                Margin = new Padding(0, 2, 0, 0),
            };
            _groupCombo.Items.Add(new GroupOption { Id = null, Name = "（不分组，直接放主界面）" });
            int selectedIndex = 0;
            for (int i = 0; i < _data.Groups.Count; i++)
            {
                var g = _data.Groups[i];
                _groupCombo.Items.Add(new GroupOption { Id = g.Id, Name = g.Name });
                if (!string.IsNullOrEmpty(_defaultGroupId) &&
                    string.Equals(g.Id, _defaultGroupId, StringComparison.OrdinalIgnoreCase))
                    selectedIndex = i + 1;
            }
            _groupCombo.SelectedIndex = selectedIndex;
            left.Controls.Add(groupLabel);
            left.Controls.Add(_groupCombo);
            bottom.Controls.Add(left, 0, 0);

            var btns = new FlowLayoutPanel
            {
                AutoSize = true,
                WrapContents = false,
                FlowDirection = FlowDirection.RightToLeft,
                BackColor = UiTheme.Body,
                Margin = new Padding(0),
            };
            _importBtn = UiTheme.Primary("导入选中 (0)");
            _importBtn.Size = new Size(126, 32);
            _importBtn.Margin = new Padding(0, 0, 8, 0);
            _importBtn.Click += Import_Click;
            _cancelBtn = UiTheme.Plain("取消", 86);
            _cancelBtn.Size = new Size(86, 32);
            _cancelBtn.Margin = new Padding(0);
            _cancelBtn.Click += (s, e) => { if (!_importing) { DialogResult = DialogResult.Cancel; Close(); } };
            btns.Controls.Add(_importBtn);
            btns.Controls.Add(_cancelBtn);
            bottom.Controls.Add(btns, 1, 0);
            root.Controls.Add(bottom, 0, 3);

            Controls.Add(root);
            CancelButton = _cancelBtn;

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape && !_importing)
                {
                    DialogResult = DialogResult.Cancel;
                    Close();
                    e.Handled = true;
                }
            };

            Shown += (s, e) =>
            {
                BeginInvoke(new Action(ScanAndFill));
            };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _images?.Dispose();
                _uiFont?.Dispose();
                _boldFont?.Dispose();
                _descFont?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void LayoutColumns()
        {
            if (_list == null || _list.Columns.Count < 5) return;
            int fixedWidth = _list.Columns[0].Width + _list.Columns[1].Width +
                             _list.Columns[2].Width + _list.Columns[3].Width;
            _list.Columns[4].Width = Math.Max(120, _list.ClientSize.Width - fixedWidth - 24);
        }

        // ==================================================================
        // 扫描与填充
        // ==================================================================

        private void ScanAndFill()
        {
            List<InstalledApp> apps;
            try
            {
                apps = InstalledAppScanner.Scan();
            }
            catch (Exception ex)
            {
                AppPaths.Log("扫描已安装应用失败: " + ex);
                apps = new List<InstalledApp>();
            }
            ScannedCount = apps.Count;

            _allRows.Clear();
            var existingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _data.Items)
            {
                if (!string.IsNullOrEmpty(item.Target)) existingTargets.Add(item.Target);
                if (!string.IsNullOrEmpty(item.Name)) existingNames.Add(item.Name.Trim());
            }

            _syncing = true;
            Cursor = Cursors.WaitCursor;
            _list.BeginUpdate();
            _images.Images.Clear();
            try
            {
                foreach (var app in apps)
                {
                    bool added = existingTargets.Contains(app.Target) || existingNames.Contains(app.Name.Trim());
                    _images.Images.Add(LoadAppIcon(app.Target));
                    _allRows.Add(new AppRow
                    {
                        App = app,
                        AlreadyAdded = added,
                        Checked = !added,
                        ImageIndex = _images.Images.Count - 1,
                        SearchText = app.Name + " " + (app.Publisher ?? "") + " " + app.Target,
                    });
                }
            }
            finally
            {
                _list.EndUpdate();
                Cursor = Cursors.Default;
                _syncing = false;
            }

            LayoutColumns();
            ApplyFilter();
        }

        private static Bitmap LoadAppIcon(string target)
        {
            try
            {
                using (var icon = Icon.ExtractAssociatedIcon(target))
                {
                    if (icon != null)
                    {
                        using (var bmp = icon.ToBitmap())
                            return new Bitmap(bmp, new Size(24, 24));
                    }
                }
            }
            catch { }
            try
            {
                using (var bmp = SystemIcons.Application.ToBitmap())
                    return new Bitmap(bmp, new Size(24, 24));
            }
            catch { return new Bitmap(24, 24); }
        }

        // ==================================================================
        // 筛选 / 勾选
        // ==================================================================

        private void ApplyFilter()
        {
            _visibleRows.Clear();
            foreach (var row in _allRows)
            {
                if (_filter.Length > 0 &&
                    row.SearchText.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _visibleRows.Add(row);
            }

            _syncing = true;
            _list.BeginUpdate();
            try
            {
                _list.Items.Clear();
                foreach (var row in _visibleRows)
                {
                    var lvi = new ListViewItem(row.App.Name ?? string.Empty, row.ImageIndex) { Tag = row };
                    lvi.SubItems.Add(row.App.Version ?? string.Empty);
                    lvi.SubItems.Add(row.App.Source ?? string.Empty);
                    lvi.SubItems.Add(row.AlreadyAdded ? "已在收纳盒" : string.Empty);
                    lvi.SubItems.Add(row.App.Target ?? string.Empty);
                    if (row.AlreadyAdded) lvi.ForeColor = UiTheme.Muted;
                    _list.Items.Add(lvi);
                    lvi.Checked = row.Checked;
                }
            }
            finally
            {
                _list.EndUpdate();
                _syncing = false;
            }
            UpdateActionState();
        }

        private void SetVisibleChecked(bool value)
        {
            foreach (var row in _visibleRows) row.Checked = value;
            _syncing = true;
            _list.BeginUpdate();
            try
            {
                foreach (ListViewItem lvi in _list.Items)
                {
                    if (lvi.Tag is AppRow row) lvi.Checked = row.Checked;
                }
            }
            finally
            {
                _list.EndUpdate();
                _syncing = false;
            }
            UpdateActionState();
        }

        private void UpdateActionState()
        {
            int checkedVisible = _visibleRows.Count(r => r.Checked);
            _importBtn.Text = "导入选中 (" + checkedVisible + ")";
            _importBtn.Enabled = checkedVisible > 0 && !_importing;
            if (ScannedCount == 0)
                _countLabel.Text = "没有识别到已安装的应用程序";
            else
                _countLabel.Text = "共识别 " + ScannedCount + " 个应用" +
                                   (_filter.Length > 0 ? " · 当前显示 " + _visibleRows.Count + " 个" : string.Empty) +
                                   " · 已选 " + checkedVisible + " 个";
        }

        // ==================================================================
        // 导入
        // ==================================================================

        private void Import_Click(object sender, EventArgs e)
        {
            if (_importing) return;
            var toImport = _visibleRows.Where(r => r.Checked).ToList();
            if (toImport.Count == 0) return;

            var groupId = (_groupCombo.SelectedItem as GroupOption)?.Id;
            if (!string.IsNullOrEmpty(groupId) &&
                _data.Groups.All(g => !string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase)))
                groupId = null;

            var existingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in _data.Items)
            {
                if (!string.IsNullOrEmpty(item.Target)) existingTargets.Add(item.Target);
                if (!string.IsNullOrEmpty(item.Name)) existingNames.Add(item.Name.Trim());
            }

            _importing = true;
            _importBtn.Enabled = false;
            _cancelBtn.Enabled = false;
            _groupCombo.Enabled = false;
            _search.Enabled = false;
            Cursor = Cursors.WaitCursor;

            int added = 0, skipped = 0;
            var addedIds = new List<string>();
            try
            {
                for (int i = 0; i < toImport.Count; i++)
                {
                    var app = toImport[i].App;
                    _countLabel.Text = "正在导入 " + (i + 1) + " / " + toImport.Count + "：" + app.Name;
                    _countLabel.Refresh();
                    Application.DoEvents();

                    if (existingTargets.Contains(app.Target) || existingNames.Contains(app.Name.Trim()))
                    {
                        skipped++;
                        continue;
                    }

                    var item = new ShortcutItem
                    {
                        Name = app.Name,
                        Target = app.Target,
                        Kind = ItemKind.App,
                        Icon = IconService.CreateFromTarget(app.Target),
                        GroupId = string.IsNullOrEmpty(groupId) ? null : groupId,
                    };
                    _data.Items.Add(item);
                    existingTargets.Add(app.Target);
                    existingNames.Add(app.Name.Trim());
                    addedIds.Add(item.Id);
                    added++;
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("导入本机应用失败: " + ex);
            }
            finally
            {
                Cursor = Cursors.Default;
                _importing = false;
            }

            AddedCount = added;
            SkippedCount = skipped;
            AddedIds = addedIds;
            if (added == 0)
            {
                _importBtn.Enabled = true;
                _cancelBtn.Enabled = true;
                _groupCombo.Enabled = true;
                _search.Enabled = true;
                UpdateActionState();
                InfoBox.Show("导入本机应用", skipped > 0
                    ? "选中的应用都已经在收纳盒里了。"
                    : "没有导入任何应用。");
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
