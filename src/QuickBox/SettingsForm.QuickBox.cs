// 主界面「快捷收纳盒」板块（SettingsForm 的 partial）：直接管理 %AppData%\QuickBox\data.json
// 里的收纳项与分组。改动立即 Store.Save + 通知 QuickBoxHost.ReloadData()，不用点底栏的「保存」。
// 收纳盒本体（Ctrl+X 唤出的 WPF 小窗）仍保留原有卡片 / 右键菜单交互，两边改的是同一份数据。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using QuickBox.Models;
using QuickBox.Services;

namespace VbeComplete
{
    internal sealed partial class SettingsForm
    {
        private AppData _qbData;
        private ListView _qbList;
        private ImageList _qbImages;
        private Label _qbStatus;
        private Button _qbOpenBtn, _qbAddApp, _qbAddFolder, _qbAddFile, _qbNewGroup, _qbScanApps;
        private Button _qbUp, _qbDown, _qbRename, _qbArgs, _qbIcon, _qbExtract, _qbRemove;
        private Button _qbJoinGroup, _qbLeaveGroup, _qbDissolveGroup;
        private bool _qbModalOpen;     // 正在弹文件框 / 输入框：期间的 OnActivated 不要去重读库

        private static string QbItemKey(ShortcutItem item) => "I:" + item.Id;
        private static string QbGroupKey(ShortcutGroup group) => "G:" + group.Id;

        // ==================================================================
        // 页面
        // ==================================================================

        private Panel BuildQuickBoxPage()
        {
            var grid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                BackColor = UiTheme.Body,
                Padding = new Padding(20, 10, 20, 12),
                Margin = new Padding(0),
            };
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 说明
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 顶部按钮
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));   // 列表
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 项目操作
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 分组操作
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 选项
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // 状态 / 路径

            var intro = UiTheme.Label(
                "常用软件 / 文件夹 / 文件都可以收进来；分组就像手机桌面上的文件夹，把同类项目收在一起。按 Ctrl+X 随时唤出收纳盒；下面的改动会立即保存，下次唤出即生效。",
                UiTheme.Muted, _descFont, true);
            intro.MaximumSize = new Size(680, 0);
            intro.Margin = new Padding(0, 2, 0, 10);
            grid.Controls.Add(intro, 0, 0);

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                BackColor = UiTheme.Body, Margin = new Padding(0, 0, 0, 6),
            };
            _qbOpenBtn = UiTheme.Primary("打开收纳盒 (Ctrl+X)");
            _qbOpenBtn.Size = new Size(176, 32);
            _qbOpenBtn.Margin = new Padding(0, 2, 14, 4);
            _qbOpenBtn.Click += (s, e) => { try { _onOpenQuickBox?.Invoke(); } catch { } };
            _qbAddApp = UiTheme.Plain("添加应用…", 98);
            _qbAddFolder = UiTheme.Plain("添加文件夹…", 110);
            _qbAddFile = UiTheme.Plain("添加文件…", 98);
            _qbNewGroup = UiTheme.Plain("新建分组…", 100);
            _qbScanApps = UiTheme.Plain("识别本机应用…", 128);
            foreach (var b in new[] { _qbAddApp, _qbAddFolder, _qbAddFile, _qbNewGroup, _qbScanApps })
            {
                b.Margin = new Padding(0, 2, 8, 4);
                toolbar.Controls.Add(b);
            }
            _qbAddApp.Click += QbAddApp_Click;
            _qbAddFolder.Click += QbAddFolder_Click;
            _qbAddFile.Click += QbAddFile_Click;
            _qbNewGroup.Click += QbNewGroup_Click;
            _qbScanApps.Click += QbScanApps_Click;
            toolbar.Controls.Add(_qbOpenBtn);
            toolbar.Controls.SetChildIndex(_qbOpenBtn, 0);
            grid.Controls.Add(toolbar, 0, 1);

            _qbImages = new ImageList
            {
                ColorDepth = ColorDepth.Depth32Bit,
                ImageSize = new Size(24, 24),
                TransparentColor = Color.Transparent,
            };
            _qbList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                MultiSelect = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = UiTheme.Card,
                ForeColor = UiTheme.Text,
                Font = _uiFont,
                SmallImageList = _qbImages,
                Margin = new Padding(0),
            };
            _qbList.Columns.Add("名称", 160);
            _qbList.Columns.Add("分组", 96);
            _qbList.Columns.Add("类型", 56);
            _qbList.Columns.Add("目标", 236);
            _qbList.Columns.Add("启动参数", 96);
            _qbList.SelectedIndexChanged += (s, e) => UpdateQbButtons();
            _qbList.Resize += (s, e) => LayoutQbColumns();
            grid.Controls.Add(_qbList, 0, 2);

            // ---- 项目操作 ----
            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                BackColor = UiTheme.Body, Margin = new Padding(0, 8, 0, 0),
            };
            _qbUp = UiTheme.Plain("上移", 62);
            _qbDown = UiTheme.Plain("下移", 62);
            _qbRename = UiTheme.Plain("重命名…", 88);
            _qbArgs = UiTheme.Plain("启动参数…", 96);
            _qbIcon = UiTheme.Plain("更换图标…", 98);
            _qbExtract = UiTheme.Plain("提取图标…", 98);
            _qbRemove = UiTheme.Plain("移除", 62);
            foreach (var b in new[] { _qbUp, _qbDown, _qbRename, _qbArgs, _qbIcon, _qbExtract, _qbRemove })
            {
                b.Margin = new Padding(0, 0, 6, 4);
                actions.Controls.Add(b);
            }
            _qbUp.Click += (s, e) => MoveQb(-1);
            _qbDown.Click += (s, e) => MoveQb(+1);
            _qbRename.Click += QbRename_Click;
            _qbArgs.Click += QbArgs_Click;
            _qbIcon.Click += QbIcon_Click;
            _qbExtract.Click += QbExtract_Click;
            _qbRemove.Click += QbRemove_Click;
            grid.Controls.Add(actions, 0, 3);

            // ---- 分组操作 ----
            var groupBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                BackColor = UiTheme.Body, Margin = new Padding(0, 2, 0, 0),
            };
            var groupLabel = UiTheme.Label("分组：", UiTheme.Muted, _descFont);
            groupLabel.Margin = new Padding(0, 8, 6, 0);
            _qbJoinGroup = UiTheme.Plain("加入分组…", 100);
            _qbLeaveGroup = UiTheme.Plain("移出分组", 88);
            _qbDissolveGroup = UiTheme.Plain("解散分组", 88);
            foreach (var b in new[] { _qbJoinGroup, _qbLeaveGroup, _qbDissolveGroup })
            {
                b.Margin = new Padding(0, 0, 6, 4);
                groupBar.Controls.Add(b);
            }
            _qbJoinGroup.Click += QbJoinGroup_Click;
            _qbLeaveGroup.Click += QbLeaveGroup_Click;
            _qbDissolveGroup.Click += QbDissolveGroup_Click;
            groupBar.Controls.Add(groupLabel);
            groupBar.Controls.SetChildIndex(groupLabel, 0);
            grid.Controls.Add(groupBar, 0, 4);

            var options = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, WrapContents = true,
                BackColor = UiTheme.Body, Margin = new Padding(0, 4, 0, 0),
            };
            var hint = UiTheme.Label("开机自启跟随 VbeComplete 托盘的全局设置", UiTheme.Muted, _descFont);
            hint.Margin = new Padding(0, 7, 0, 0);
            options.Controls.Add(hint);
            grid.Controls.Add(options, 0, 5);

            _qbStatus = UiTheme.Label("", UiTheme.Muted, _descFont, true);
            _qbStatus.MaximumSize = new Size(700, 0);
            _qbStatus.Margin = new Padding(0, 8, 0, 0);
            grid.Controls.Add(_qbStatus, 0, 6);

            return grid;
        }

        private void LayoutQbColumns()
        {
            if (_qbList == null || _qbList.Columns.Count < 5) return;
            int fixedWidth = _qbList.Columns[0].Width + _qbList.Columns[1].Width +
                             _qbList.Columns[2].Width + _qbList.Columns[4].Width;
            int target = Math.Max(140, _qbList.ClientSize.Width - fixedWidth - 6);
            _qbList.Columns[3].Width = target;
        }

        /// <summary>窗口重新激活时（例如刚从收纳盒小窗里加完东西回来）重读数据，尽量保住选中项。</summary>
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_currentPage == QuickBoxPage && !_qbModalOpen && _qbList != null)
                LoadQuickBoxFromStore();
        }

        // ==================================================================
        // 读 / 写
        // ==================================================================

        private List<string> CaptureQbSelectionKeys()
        {
            var keys = new List<string>();
            if (_qbList == null) return keys;
            foreach (ListViewItem row in _qbList.SelectedItems)
            {
                if (row.Tag is ShortcutItem item) keys.Add(QbItemKey(item));
                else if (row.Tag is ShortcutGroup group) keys.Add(QbGroupKey(group));
            }
            return keys;
        }

        private void LoadQuickBoxFromStore()
        {
            var keep = _qbData == null ? null : CaptureQbSelectionKeys();
            _qbData = Store.Load();
            RebuildQuickBoxList(keep);
        }

        private void RebuildQuickBoxList(ICollection<string> selectKeys)
        {
            if (_qbList == null || _qbData == null) return;
            var keys = selectKeys == null
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(selectKeys, StringComparer.OrdinalIgnoreCase);

            _qbList.BeginUpdate();
            _qbList.Items.Clear();
            _qbImages.Images.Clear();

            // 分组行排在前面（加粗）
            foreach (var group in _qbData.Groups)
            {
                _qbImages.Images.Add(LoadQbFileIcon("icons/folder.png", 24));
                int count = _qbData.Items.Count(i =>
                    string.Equals(i.GroupId, group.Id, StringComparison.OrdinalIgnoreCase));
                var row = new ListViewItem(group.Name ?? string.Empty, _qbImages.Images.Count - 1)
                {
                    Tag = group,
                    Font = _boldFont,
                };
                row.SubItems.Add(string.Empty);
                row.SubItems.Add("分组");
                row.SubItems.Add("共 " + count + " 个项目");
                row.SubItems.Add(string.Empty);
                _qbList.Items.Add(row);
                if (keys.Contains(QbGroupKey(group))) row.Selected = true;
            }

            foreach (var item in _qbData.Items)
            {
                _qbImages.Images.Add(LoadQbIcon(item, 24));
                var row = new ListViewItem(item.Name ?? string.Empty, _qbImages.Images.Count - 1)
                {
                    Tag = item,
                };
                var group = string.IsNullOrWhiteSpace(item.GroupId)
                    ? null
                    : _qbData.Groups.FirstOrDefault(g =>
                        string.Equals(g.Id, item.GroupId, StringComparison.OrdinalIgnoreCase));
                row.SubItems.Add(group != null ? group.Name : "未分组");
                row.SubItems.Add(item.Kind switch
                {
                    ItemKind.App => "应用",
                    ItemKind.Folder => "文件夹",
                    _ => "文件",
                });
                row.SubItems.Add(item.Target ?? string.Empty);
                row.SubItems.Add(item.Arguments ?? string.Empty);
                _qbList.Items.Add(row);
                if (keys.Contains(QbItemKey(item))) row.Selected = true;
            }
            _qbList.EndUpdate();

            UpdateQbButtons();
            SetQbSummary();
            if (_qbList.SelectedItems.Count > 0)
                _qbList.SelectedItems[0].EnsureVisible();
        }

        private void SetQbSummary(string prefix = null)
        {
            if (_qbStatus == null || _qbData == null) return;
            string head = _qbData.Items.Count == 0 && _qbData.Groups.Count == 0
                ? "还没有收纳项，点上面的按钮添加应用 / 文件夹 / 文件，或点「识别本机应用…」批量导入。"
                : "共 " + _qbData.Items.Count + " 个项目 · " + _qbData.Groups.Count + " 个分组";
            string text = head + " · 数据保存在：" + AppPaths.DataFile;
            if (!string.IsNullOrEmpty(prefix)) text = prefix + "  " + text;
            _qbStatus.Text = text;
        }

        private static Image LoadQbIcon(ShortcutItem item, int size)
        {
            string rel = item.Icon;
            if (string.IsNullOrWhiteSpace(rel))
            {
                rel = item.Kind switch
                {
                    ItemKind.Folder => "icons/folder.png",
                    ItemKind.App => "icons/window.png",
                    _ => "icons/file-earmark.png",
                };
            }
            return LoadQbFileIcon(rel, size);
        }

        private static Image LoadQbFileIcon(string rel, int size)
        {
            try
            {
                var full = AppPaths.Resolve(rel);
                if (!string.IsNullOrEmpty(full) && File.Exists(full))
                {
                    using (var fs = new FileStream(full, FileMode.Open, FileAccess.Read,
                               FileShare.ReadWrite | FileShare.Delete))
                    using (var src = Image.FromStream(fs))
                        return new Bitmap(src, new Size(size, size));
                }
            }
            catch { }
            try { return new Bitmap(SystemIcons.Application.ToBitmap(), new Size(size, size)); }
            catch { return new Bitmap(size, size); }
        }

        private List<ShortcutItem> SelectedQbItems()
        {
            var list = new List<ShortcutItem>();
            if (_qbList == null) return list;
            foreach (ListViewItem row in _qbList.SelectedItems)
                if (row.Tag is ShortcutItem item) list.Add(item);
            return list;
        }

        private ShortcutItem SelectedQbItem() => SelectedQbItems().FirstOrDefault();

        private ShortcutGroup SelectedQbGroup()
        {
            if (_qbList == null) return null;
            foreach (ListViewItem row in _qbList.SelectedItems)
                if (row.Tag is ShortcutGroup group) return group;
            return null;
        }

        private void UpdateQbButtons()
        {
            if (_qbUp == null || _qbData == null) return;
            var group = SelectedQbGroup();
            var items = SelectedQbItems();
            bool groupMode = group != null;
            bool singleItem = !groupMode && items.Count == 1;
            bool anyItem = !groupMode && items.Count > 0;

            _qbUp.Enabled = false;
            _qbDown.Enabled = false;
            if (groupMode)
            {
                int gi = _qbData.Groups.IndexOf(group);
                _qbUp.Enabled = gi > 0;
                _qbDown.Enabled = gi >= 0 && gi < _qbData.Groups.Count - 1;
            }
            else if (singleItem)
            {
                var item = items[0];
                var siblings = _qbData.Items.Where(i => string.Equals(i.GroupId ?? string.Empty,
                    item.GroupId ?? string.Empty, StringComparison.OrdinalIgnoreCase)).ToList();
                int idx = siblings.IndexOf(item);
                _qbUp.Enabled = idx > 0;
                _qbDown.Enabled = idx >= 0 && idx < siblings.Count - 1;
            }

            _qbRename.Enabled = groupMode || singleItem;
            _qbArgs.Enabled = singleItem;
            _qbIcon.Enabled = singleItem;
            _qbExtract.Enabled = singleItem;
            _qbRemove.Enabled = anyItem;
            _qbJoinGroup.Enabled = anyItem;
            _qbLeaveGroup.Enabled = anyItem && items.Any(i => !string.IsNullOrWhiteSpace(i.GroupId));
            _qbDissolveGroup.Enabled = groupMode;
        }

        /// <summary>落盘 → 通知已建好的收纳盒窗口重读 → 重画列表并保持选中。</summary>
        private void CommitQuickBox(ICollection<string> selectKeys, string prefix = null)
        {
            Store.Save(_qbData);
            try { _onQuickBoxChanged?.Invoke(); } catch { }
            RebuildQuickBoxList(selectKeys);
            SetQbSummary(prefix);
        }

        // ==================================================================
        // 添加 / 导入 / 分组
        // ==================================================================

        private void QbAddApp_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "选择要收纳的应用程序",
                Filter = "程序 (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|所有文件 (*.*)|*.*",
                Multiselect = true,
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddQbPaths(dlg.FileNames);
            }
        }

        private void QbAddFolder_Click(object sender, EventArgs e)
        {
            using (var dlg = new FolderBrowserDialog
            {
                Description = "选择要收纳的文件夹",
                ShowNewFolderButton = false,
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddQbPaths(new[] { dlg.SelectedPath });
            }
        }

        private void QbAddFile_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "选择要收纳的文件",
                Filter = "所有文件 (*.*)|*.*",
                Multiselect = true,
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) AddQbPaths(dlg.FileNames);
            }
        }

        private void AddQbPaths(IEnumerable<string> paths)
        {
            if (_qbData == null) return;
            int added = 0;
            var addedKeys = new List<string>();
            var duplicates = new List<string>();
            foreach (var raw in paths)
            {
                var path = raw == null ? null : raw.Trim();
                if (string.IsNullOrEmpty(path)) continue;
                if (!File.Exists(path) && !Directory.Exists(path)) continue;
                if (_qbData.Items.Any(i => string.Equals(i.Target, path, StringComparison.OrdinalIgnoreCase)))
                {
                    duplicates.Add(Path.GetFileName(path));
                    continue;
                }

                var kind = Directory.Exists(path)
                    ? ItemKind.Folder
                    : (IsAppLikeItem(path) ? ItemKind.App : ItemKind.File);
                var name = SuggestShortcutName(path, kind);
                if (string.IsNullOrWhiteSpace(name)) name = path;

                var item = new ShortcutItem
                {
                    Name = name,
                    Target = path,
                    Kind = kind,
                    Icon = IconService.CreateFromTarget(path),
                };
                _qbData.Items.Add(item);
                addedKeys.Add(QbItemKey(item));
                added++;
            }

            if (added > 0) CommitQuickBox(addedKeys, "已添加 " + added + " 项。");
            if (duplicates.Count > 0)
                InfoBox.Show("已经在收纳里了", string.Join("\r\n", duplicates));
        }

        private static bool IsAppLikeItem(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".exe" or ".lnk" or ".bat" or ".cmd" or ".msi" or ".url";
        }

        private static string SuggestShortcutName(string path, ItemKind kind)
        {
            if (kind == ItemKind.Folder)
            {
                var display = ShellIcon.GetDisplayName(path);
                if (!string.IsNullOrWhiteSpace(display)) return display.Trim();
                return new DirectoryInfo(path).Name;
            }

            try
            {
                var desc = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(desc))
                {
                    desc = desc.Trim();
                    if (desc.Length <= 12) return desc;
                }
            }
            catch { }

            var name = Path.GetFileNameWithoutExtension(path);
            return string.IsNullOrWhiteSpace(name) ? path : name;
        }

        private string MakeUniqueQbGroupName(string name)
        {
            if (_qbData.Groups.All(g => !string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
                return name;
            for (int n = 2; ; n++)
            {
                var candidate = name + " " + n;
                if (_qbData.Groups.All(g => !string.Equals(g.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            }
        }

        private void QbNewGroup_Click(object sender, EventArgs e)
        {
            if (_qbData == null) return;
            var text = QbPrompt("新建分组", "分组名称（例如：办公、设计、常用工具）", string.Empty);
            if (text == null) return;
            text = text.Trim();
            if (text.Length == 0) return;

            var group = new ShortcutGroup { Name = MakeUniqueQbGroupName(text) };
            _qbData.Groups.Add(group);
            CommitQuickBox(new[] { QbGroupKey(group) },
                "已新建分组「" + group.Name + "」。选中项目后点「加入分组…」就能放进来。");
        }

        private void QbScanApps_Click(object sender, EventArgs e)
        {
            if (_qbData == null) return;
            var defaultGroupId = SelectedQbGroup()?.Id;

            bool prevModal = _qbModalOpen;
            _qbModalOpen = true;
            InfoBox.ModalOpen = true;
            try
            {
                using (var dlg = new InstalledAppsForm(_qbData, defaultGroupId))
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK || dlg.AddedCount <= 0) return;
                    var keys = dlg.AddedIds.Select(id => "I:" + id).ToList();
                    string msg = "已从本机应用导入 " + dlg.AddedCount + " 项";
                    if (dlg.SkippedCount > 0) msg += "（跳过 " + dlg.SkippedCount + " 个已在收纳中）";
                    CommitQuickBox(keys, msg + "。");
                }
            }
            finally
            {
                InfoBox.ModalOpen = false;
                _qbModalOpen = prevModal;
            }
        }

        // ==================================================================
        // 项目 / 分组操作
        // ==================================================================

        private void MoveQb(int delta)
        {
            if (_qbData == null) return;
            var group = SelectedQbGroup();
            if (group != null)
            {
                int gi = _qbData.Groups.IndexOf(group);
                int gj = gi + delta;
                if (gi < 0 || gj < 0 || gj >= _qbData.Groups.Count) return;
                _qbData.Groups.RemoveAt(gi);
                _qbData.Groups.Insert(gj, group);
                CommitQuickBox(new[] { QbGroupKey(group) }, delta < 0 ? "分组已上移。" : "分组已下移。");
                return;
            }

            var item = SelectedQbItem();
            if (item == null) return;
            var siblings = _qbData.Items.Where(x => string.Equals(x.GroupId ?? string.Empty,
                item.GroupId ?? string.Empty, StringComparison.OrdinalIgnoreCase)).ToList();
            int i = siblings.IndexOf(item);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= siblings.Count) return;

            var other = siblings[j];
            _qbData.Items.Remove(item);
            int otherIndex = _qbData.Items.IndexOf(other);
            _qbData.Items.Insert(delta < 0 ? otherIndex : otherIndex + 1, item);
            CommitQuickBox(new[] { QbItemKey(item) }, delta < 0 ? "已上移。" : "已下移。");
        }

        private void QbRename_Click(object sender, EventArgs e)
        {
            var group = SelectedQbGroup();
            if (group != null)
            {
                var text = QbPrompt("重命名分组", "分组名称", group.Name);
                if (text == null) return;
                text = text.Trim();
                if (text.Length == 0) return;
                group.Name = text;
                CommitQuickBox(new[] { QbGroupKey(group) }, "分组已重命名。");
                return;
            }

            var item = SelectedQbItem();
            if (item == null) return;
            var name = QbPrompt("重命名", "显示名称", item.Name);
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;
            item.Name = name;
            CommitQuickBox(new[] { QbItemKey(item) }, "已重命名。");
        }

        private void QbArgs_Click(object sender, EventArgs e)
        {
            var item = SelectedQbItem();
            if (item == null) return;
            var text = QbPrompt("启动参数", "启动时附加的参数（留空表示不带参数）", item.Arguments ?? string.Empty);
            if (text == null) return;
            item.Arguments = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            CommitQuickBox(new[] { QbItemKey(item) }, "已更新启动参数。");
        }

        private void QbIcon_Click(object sender, EventArgs e)
        {
            var item = SelectedQbItem();
            if (item == null) return;

            string picked = null;
            bool prev = _qbModalOpen;
            _qbModalOpen = true;
            InfoBox.ModalOpen = true;
            try
            {
                using (var dlg = new QuickBoxIconPickerForm(item.Icon))
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) picked = dlg.SelectedFile;
                }
            }
            finally
            {
                InfoBox.ModalOpen = false;
                _qbModalOpen = prev;
            }

            if (string.IsNullOrEmpty(picked)) return;
            var stored = IconService.StoreIcon(picked);
            if (string.IsNullOrEmpty(stored))
            {
                InfoBox.Show("更换图标失败", "没能把这张图片用作图标。");
                return;
            }
            item.Icon = stored;
            CommitQuickBox(new[] { QbItemKey(item) }, "已更换图标。");
        }

        private void QbExtract_Click(object sender, EventArgs e)
        {
            var item = SelectedQbItem();
            if (item == null) return;

            string file = null;
            bool prev = _qbModalOpen;
            _qbModalOpen = true;
            try
            {
                using (var dlg = new OpenFileDialog
                {
                    Title = "选择要提取图标的程序或图片",
                    Filter = "程序或图片 (*.exe;*.dll;*.ico;*.png;*.jpg;*.jpeg;*.bmp)|*.exe;*.dll;*.ico;*.png;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*",
                })
                {
                    if (dlg.ShowDialog(this) == DialogResult.OK) file = dlg.FileName;
                }
            }
            finally { _qbModalOpen = prev; }

            if (string.IsNullOrEmpty(file)) return;
            var stored = IconService.StoreIcon(file);
            if (string.IsNullOrEmpty(stored))
            {
                InfoBox.Show("提取图标失败", "没能从这个文件里提取到图标。");
                return;
            }
            item.Icon = stored;
            CommitQuickBox(new[] { QbItemKey(item) }, "已提取并更换图标。");
        }

        private void QbRemove_Click(object sender, EventArgs e)
        {
            var items = SelectedQbItems();
            if (items.Count == 0 || _qbData == null) return;

            bool prev = _qbModalOpen;
            _qbModalOpen = true;
            DialogResult ok;
            try
            {
                string text = items.Count == 1
                    ? "确定把「" + items[0].Name + "」从收纳盒移除吗？\r\n\r\n只删除收纳项，不会删除它指向的文件。"
                    : "确定把选中的 " + items.Count + " 项从收纳盒移除吗？\r\n\r\n只删除收纳项，不会删除它们指向的文件。";
                ok = InfoBox.Confirm(text, "移除收纳项");
            }
            finally { _qbModalOpen = prev; }
            if (ok != DialogResult.OK) return;

            int firstIndex = int.MaxValue;
            foreach (var item in items)
            {
                int idx = _qbData.Items.IndexOf(item);
                if (idx >= 0 && idx < firstIndex) firstIndex = idx;
                _qbData.Items.Remove(item);
            }
            ShortcutItem next = null;
            if (_qbData.Items.Count > 0 && firstIndex != int.MaxValue)
                next = _qbData.Items[Math.Min(firstIndex, _qbData.Items.Count - 1)];
            CommitQuickBox(next == null ? null : new[] { QbItemKey(next) },
                items.Count == 1 ? "已移除，指向的文件未删除。" : "已移除 " + items.Count + " 项，指向的文件未删除。");
        }

        private void QbJoinGroup_Click(object sender, EventArgs e)
        {
            var items = SelectedQbItems();
            if (items.Count == 0 || _qbData == null) return;

            string groupId = QbPickGroup(items.Count);
            if (string.IsNullOrEmpty(groupId)) return;

            foreach (var item in items) item.GroupId = groupId;
            var group = _qbData.Groups.FirstOrDefault(g =>
                string.Equals(g.Id, groupId, StringComparison.OrdinalIgnoreCase));
            var keys = items.Select(QbItemKey).ToList();
            CommitQuickBox(keys, "已把 " + items.Count + " 项加入分组「" + (group?.Name ?? "") + "」。");
        }

        /// <summary>选一个分组；没有分组时直接问名字新建。</summary>
        private string QbPickGroup(int itemCount)
        {
            if (_qbData.Groups.Count == 0)
            {
                var name = QbPrompt("新建分组", "还没有分组，给这个新分组起个名字：", string.Empty);
                if (name == null) return null;
                name = name.Trim();
                if (name.Length == 0) return null;
                var group = new ShortcutGroup { Name = MakeUniqueQbGroupName(name) };
                _qbData.Groups.Add(group);
                return group.Id;
            }

            int beforeGroups = _qbData.Groups.Count;
            string chosen = null;
            bool prevModal = _qbModalOpen;
            _qbModalOpen = true;
            InfoBox.ModalOpen = true;
            try
            {
                using (var form = new Form
                {
                    Text = "加入分组",
                    StartPosition = FormStartPosition.CenterParent,
                    FormBorderStyle = FormBorderStyle.FixedDialog,
                    MaximizeBox = false,
                    MinimizeBox = false,
                    ShowInTaskbar = false,
                    BackColor = UiTheme.Body,
                    Font = _uiFont,
                    ClientSize = new Size(360, 304),
                })
                {
                    var label = UiTheme.Label("把选中的 " + itemCount + " 个项目加入哪个分组？", UiTheme.Text, _uiFont);
                    label.AutoSize = true;
                    label.Location = new Point(18, 16);

                    var lb = new ListBox
                    {
                        Location = new Point(18, 48),
                        Size = new Size(324, 174),
                        BorderStyle = BorderStyle.FixedSingle,
                        BackColor = UiTheme.Card,
                        ForeColor = UiTheme.Text,
                        Font = _uiFont,
                        IntegralHeight = false,
                    };
                    Action fill = () =>
                    {
                        lb.BeginUpdate();
                        lb.Items.Clear();
                        foreach (var g in _qbData.Groups) lb.Items.Add(g.Name);
                        lb.EndUpdate();
                        if (lb.Items.Count > 0) lb.SelectedIndex = lb.Items.Count - 1;
                    };
                    fill();

                    var newBtn = UiTheme.Plain("新建分组…", 104);
                    newBtn.Location = new Point(18, 238);
                    newBtn.Click += (s, e) =>
                    {
                        var newName = PromptText("新建分组", "分组名称", string.Empty);
                        InfoBox.ModalOpen = true;       // 上面 PromptText 结束时会复位，这里还在模态框里
                        if (newName == null) return;
                        newName = newName.Trim();
                        if (newName.Length == 0) return;
                        var group = new ShortcutGroup { Name = MakeUniqueQbGroupName(newName) };
                        _qbData.Groups.Add(group);
                        fill();
                        lb.SelectedIndex = lb.Items.Count - 1;
                    };

                    var ok = UiTheme.Primary("确定");
                    ok.Size = new Size(86, 30);
                    ok.Location = new Point(160, 238);
                    var cancel = UiTheme.Plain("取消", 86);
                    cancel.Size = new Size(86, 30);
                    cancel.Location = new Point(256, 238);
                    cancel.DialogResult = DialogResult.Cancel;
                    form.AcceptButton = ok;
                    form.CancelButton = cancel;

                    ok.Click += (s, e) =>
                    {
                        if (lb.SelectedIndex < 0) return;
                        form.DialogResult = DialogResult.OK;
                    };
                    lb.DoubleClick += (s, e) =>
                    {
                        if (lb.SelectedIndex < 0) return;
                        form.DialogResult = DialogResult.OK;
                    };

                    form.Controls.AddRange(new Control[] { label, lb, newBtn, ok, cancel });
                    form.Shown += (s, e) => lb.Focus();

                    if (form.ShowDialog(this) == DialogResult.OK &&
                        lb.SelectedIndex >= 0 && lb.SelectedIndex < _qbData.Groups.Count)
                        chosen = _qbData.Groups[lb.SelectedIndex].Id;
                }
            }
            finally
            {
                // 在对话框里新建了分组但最后取消了：把这些未保存的新分组撤回，保持数据一致
                if (chosen == null)
                {
                    while (_qbData.Groups.Count > beforeGroups)
                        _qbData.Groups.RemoveAt(_qbData.Groups.Count - 1);
                }
                InfoBox.ModalOpen = false;
                _qbModalOpen = prevModal;
            }
            return chosen;
        }

        private void QbLeaveGroup_Click(object sender, EventArgs e)
        {
            var items = SelectedQbItems();
            if (items.Count == 0 || _qbData == null) return;
            int moved = 0;
            var keys = new List<string>();
            foreach (var item in items)
            {
                if (!string.IsNullOrWhiteSpace(item.GroupId))
                {
                    item.GroupId = null;
                    moved++;
                }
                keys.Add(QbItemKey(item));
            }
            if (moved == 0) return;
            CommitQuickBox(keys, "已把 " + moved + " 项移出分组。");
        }

        private void QbDissolveGroup_Click(object sender, EventArgs e)
        {
            var group = SelectedQbGroup();
            if (group == null || _qbData == null) return;

            int count = _qbData.Items.Count(i =>
                string.Equals(i.GroupId, group.Id, StringComparison.OrdinalIgnoreCase));
            if (count > 0)
            {
                bool prev = _qbModalOpen;
                _qbModalOpen = true;
                DialogResult ok;
                try
                {
                    ok = InfoBox.Confirm(
                        "解散分组「" + group.Name + "」？\r\n\r\n分组里的 " + count + " 个项目会回到主界面（未分组），不会被删除。",
                        "解散分组");
                }
                finally { _qbModalOpen = prev; }
                if (ok != DialogResult.OK) return;
            }

            var keys = new List<string>();
            foreach (var item in _qbData.Items)
            {
                if (string.Equals(item.GroupId, group.Id, StringComparison.OrdinalIgnoreCase))
                {
                    item.GroupId = null;
                    keys.Add(QbItemKey(item));
                }
            }
            _qbData.Groups.Remove(group);
            CommitQuickBox(keys, "已解散分组「" + group.Name + "」，项目回到主界面。");
        }

        // ==================================================================
        // 小工具
        // ==================================================================

        private string QbPrompt(string title, string label, string initial)
        {
            bool prev = _qbModalOpen;
            _qbModalOpen = true;
            try { return PromptText(title, label, initial); }
            finally { _qbModalOpen = prev; }
        }

        private string PromptText(string title, string label, string initial)
        {
            using (var form = new Form
            {
                Text = title,
                StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                BackColor = UiTheme.Body,
                Font = _uiFont,
                ClientSize = new Size(430, 152),
            })
            {
                var lb = UiTheme.Label(label, UiTheme.Text, _uiFont);
                lb.AutoSize = true;
                lb.MaximumSize = new Size(394, 0);
                lb.Location = new Point(18, 16);
                var tb = new TextBox
                {
                    Text = initial ?? string.Empty,
                    Location = new Point(18, 50),
                    Width = 394,
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = UiTheme.Card,
                    ForeColor = UiTheme.Text,
                };
                var ok = UiTheme.Primary("确定");
                ok.Size = new Size(86, 30);
                ok.Location = new Point(230, 104);
                var cancel = UiTheme.Plain("取消", 86);
                cancel.Size = new Size(86, 30);
                cancel.Location = new Point(326, 104);
                cancel.DialogResult = DialogResult.Cancel;
                form.AcceptButton = ok;
                form.CancelButton = cancel;
                string result = null;
                ok.Click += (s, e) => { result = tb.Text; form.DialogResult = DialogResult.OK; };
                form.Controls.AddRange(new Control[] { lb, tb, ok, cancel });
                form.Shown += (s, e) => { tb.Focus(); tb.SelectAll(); };

                InfoBox.ModalOpen = true;
                try
                {
                    return form.ShowDialog(this) == DialogResult.OK ? result : null;
                }
                finally { InfoBox.ModalOpen = false; }
            }
        }
    }
}
