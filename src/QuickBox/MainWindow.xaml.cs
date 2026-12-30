#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using QuickBox.Models;
using QuickBox.Services;
using QuickBox.Views;

namespace QuickBox
{
    public partial class MainWindow : Window
    {
        private AppData _data;
        private readonly ObservableCollection<ShortcutItem> _tiles;
        private readonly ICollectionView _view;

        private string _filter = string.Empty;
        private string? _currentGroupId;          // null = 收纳盒主界面；非 null = 正在查看某个分组
        private bool _syncingSearch;
        private bool _positionRestored;
        private bool _hotkeyFailed;
        private bool _exiting;
        private DispatcherTimer? _toastTimer;
        private DispatcherTimer? _trimTimer;

        public MainWindow(AppData data, bool hotkeyFailed = false)
        {
            InitializeComponent();

            _data = data;
            _hotkeyFailed = hotkeyFailed;
            _tiles = new ObservableCollection<ShortcutItem>();
            _view = CollectionViewSource.GetDefaultView(_tiles);
            _view.Filter = FilterTile;
            ItemsList.ItemsSource = _view;

            LogoImage.Source = IconService.LoadBitmap("app.png", 128);
            EmptyImage.Source = IconService.LoadBitmap("icons/inbox.png", 128)
                                ?? IconService.LoadBitmap("app.png", 128);
            // 窗口显示在任务栏时用的图标（收纳盒打开期间在任务栏出现，收起后消失）
            var windowIcon = IconService.LoadBitmap("app.png", 64);
            if (windowIcon != null) Icon = windowIcon;

            Loaded += OnLoaded;
            Closing += OnClosing;
            Closed += OnClosed;

            RebuildTiles();
            UpdateHeader();
        }

        /// <summary>Ctrl+X 被别的程序占用时，在窗口底部提示一次。</summary>
        internal void ShowHotkeyFailedHint()
        {
            if (_hotkeyFailed)
                ShowToast("快捷键 Ctrl+X 已被别的程序占用，收纳盒暂时打不开");
        }

        #region 显示 / 隐藏

        public void ShowFirstTime()
        {
            Show();
            RestorePosition();
            Activate();
            RebuildTiles();
            UpdateHeader();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                SearchBox.Focus();
                if (_hotkeyFailed) ShowToast("快捷键 Ctrl+X 被占用，注册失败");
            }), DispatcherPriority.ApplicationIdle);
        }

        public void Toggle()
        {
            if (IsVisible) HideToBackground();
            else ShowFromBackground();
        }

        public void ShowFromBackground()
        {
            if (!IsVisible)
            {
                RestorePosition();
                Show();
            }

            BringToFront();

            PlayShowAnimation();

            // 每次唤出都回到主界面，并清掉上次的搜索 / 分组状态
            _currentGroupId = null;
            _syncingSearch = true;
            SearchBox.Text = string.Empty;
            _syncingSearch = false;
            _filter = string.Empty;
            RebuildTiles();
            UpdateHeader();

            Dispatcher.BeginInvoke(new Action(() =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }), DispatcherPriority.Input);
        }

        /// <summary>
        /// 把窗口提到所有普通窗口前面（不改 Topmost，不长期置顶）。
        /// 用户按 Ctrl+X 或点主界面「打开收纳盒」时调用。
        /// </summary>
        public void BringToFront()
        {
            try
            {
                Activate();
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
                Focus();
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public void HideToBackground()
        {
            if (!IsVisible) return;
            SavePosition();
            Hide();
            ScheduleMemoryTrim();
        }

        /// <summary>隐藏后稍等一下再回收工作集，避免刚收起来就把页面又换回来。</summary>
        private void ScheduleMemoryTrim()
        {
            _trimTimer?.Stop();
            _trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _trimTimer.Tick += (_, _) =>
            {
                _trimTimer!.Stop();
                if (!IsVisible) MemoryTrim.Trim();
            };
            _trimTimer.Start();
        }

        private void PlayShowAnimation()
        {
            var tt = new System.Windows.Media.TranslateTransform(0, 12);
            Shell.RenderTransform = tt;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Shell.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            tt.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_positionRestored)
            {
                _positionRestored = true;
                RestorePosition();
            }
            RefreshUi();
            UpdateHeader();
        }

        private void OnClosing(object? sender, CancelEventArgs e)
        {
            if (_exiting) return;      // 真正退出
            e.Cancel = true;           // 关闭按钮 = 隐藏，退出走设置里的「退出程序」
            HideToBackground();
        }

        /// <summary>允许本次真正关闭（退出程序时调用）。</summary>
        public void AllowExit()
        {
            _exiting = true;
            SavePosition();
        }

        private void OnClosed(object? sender, EventArgs e)
        {
        }

        private void RestorePosition()
        {
            if (_data.Settings.LastX is not double x || _data.Settings.LastY is not double y)
            {
                Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
                Top = (SystemParameters.PrimaryScreenHeight - Height) / 2;
            }
            else
            {
                Left = x;
                Top = y;
            }
            ClampToScreen();
        }

        private void ClampToScreen()
        {
            var virtualLeft = SystemParameters.VirtualScreenLeft;
            var virtualTop = SystemParameters.VirtualScreenTop;
            var virtualWidth = SystemParameters.VirtualScreenWidth;
            var virtualHeight = SystemParameters.VirtualScreenHeight;

            if (double.IsNaN(Left) || Left < virtualLeft) Left = virtualLeft + 40;
            if (double.IsNaN(Top) || Top < virtualTop) Top = virtualTop + 40;
            if (Left + Width > virtualLeft + virtualWidth) Left = virtualLeft + virtualWidth - Width - 40;
            if (Top + Height > virtualTop + virtualHeight) Top = virtualTop + virtualHeight - Height - 40;
        }

        private void SavePosition()
        {
            if (double.IsNaN(Left) || double.IsNaN(Top)) return;
            _data.Settings.LastX = Left;
            _data.Settings.LastY = Top;
            Save();
        }

        #endregion

        #region 界面刷新 / 分组导航

        private ShortcutGroup? CurrentGroup =>
            _currentGroupId == null ? null : _data.Groups.FirstOrDefault(g => g.Id == _currentGroupId);

        private static bool IsInGroup(ShortcutItem item, string? groupId)
            => groupId != null && string.Equals(item.GroupId, groupId, StringComparison.OrdinalIgnoreCase);

        private static bool SameGroup(ShortcutItem a, ShortcutItem b)
            => string.Equals(a.GroupId ?? string.Empty, b.GroupId ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        private static void EnsureItemIcon(ShortcutItem item)
        {
            if (item.IconSource == null)
                item.IconSource = IconService.LoadBitmap(item.Icon) ?? IconService.DefaultIcon(item.Kind);
        }

        private ShortcutItem CreateGroupTile(ShortcutGroup group)
        {
            var previews = new List<BitmapImage?>();
            int count = 0;
            foreach (var item in _data.Items)
            {
                if (!IsInGroup(item, group.Id)) continue;
                count++;
                if (previews.Count < 4)
                {
                    EnsureItemIcon(item);
                    previews.Add(item.IconSource);
                }
            }

            return new ShortcutItem
            {
                Id = group.Id,
                Name = group.Name,
                Kind = ItemKind.Group,
                Target = string.Empty,
                IconSource = IconService.CreateGroupPreview(previews) ?? IconService.DefaultIcon(ItemKind.Group),
                ChildCount = count,
            };
        }

        private bool FilterTile(object obj)
        {
            if (obj is not ShortcutItem tile) return false;
            if (_filter.Length == 0) return true;
            if (tile.Kind == ItemKind.Group)
                return tile.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase);
            return tile.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase)
                   || tile.Target.Contains(_filter, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>按「当前在哪个视图 + 搜索词」重建卡片集合。</summary>
        private void RebuildTiles()
        {
            _tiles.Clear();

            if (_currentGroupId != null)
            {
                foreach (var item in _data.Items)
                {
                    if (!IsInGroup(item, _currentGroupId)) continue;
                    EnsureItemIcon(item);
                    _tiles.Add(item);
                }
            }
            else if (_filter.Length > 0)
            {
                // 主界面搜索：分组里的项目也一起找，不用先点进分组
                foreach (var item in _data.Items)
                {
                    EnsureItemIcon(item);
                    _tiles.Add(item);
                }
            }
            else
            {
                foreach (var group in _data.Groups)
                    _tiles.Add(CreateGroupTile(group));
                foreach (var item in _data.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item.GroupId)) continue;
                    EnsureItemIcon(item);
                    _tiles.Add(item);
                }
            }

            _view.Refresh();
            RefreshUi();
        }

        private void RefreshUi()
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            var group = CurrentGroup;
            if (group != null)
            {
                int inGroup = _data.Items.Count(i => IsInGroup(i, group.Id));
                if (_filter.Length > 0)
                    CountText.Text = $"分组「{group.Name}」· {inGroup} 个项目 · 匹配 {_view.Cast<object>().Count()} 个";
                else
                    CountText.Text = $"分组「{group.Name}」· {inGroup} 个项目";

                bool empty = inGroup == 0 && _filter.Length == 0;
                EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                if (empty)
                {
                    EmptyTitle.Text = "这个分组还是空的";
                    EmptyHint.Text = "点右上角「添加」或把文件拖进来，就会放进这个分组";
                }
                return;
            }

            int total = _data.Items.Count;
            int groups = _data.Groups.Count;
            if (total == 0 && groups == 0)
                CountText.Text = "空空如也";
            else if (_filter.Length > 0)
                CountText.Text = $"共 {total} 个项目 · 匹配 {_view.Cast<object>().Count()} 个";
            else
                CountText.Text = $"共 {total} 个项目 · {groups} 个分组";

            bool rootEmpty = total == 0 && groups == 0;
            EmptyState.Visibility = rootEmpty ? Visibility.Visible : Visibility.Collapsed;
            if (rootEmpty)
            {
                EmptyTitle.Text = "还没有收纳任何东西";
                EmptyHint.Text = "点右上角「添加」，或直接把文件 / 文件夹拖进来";
            }
        }

        private void UpdateHeader()
        {
            var group = CurrentGroup;
            TitleText.Text = group?.Name ?? "快捷收纳盒";
            BackButton.Visibility = group != null ? Visibility.Visible : Visibility.Collapsed;
            SubTitle.Text = group != null ? "Esc 返回 · Ctrl + X 隐藏" : "Ctrl + X 唤醒 / 隐藏";
        }

        private void SelectTile(string id)
        {
            foreach (var tile in _tiles)
            {
                if (!string.Equals(tile.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                ItemsList.SelectedItem = tile;
                ItemsList.ScrollIntoView(tile);
                break;
            }
        }

        private void EnterGroup(string groupId)
        {
            if (_data.Groups.All(g => g.Id != groupId)) return;
            _currentGroupId = groupId;
            _syncingSearch = true;
            SearchBox.Text = string.Empty;
            _syncingSearch = false;
            _filter = string.Empty;
            RebuildTiles();
            UpdateHeader();
            ItemsList.SelectedItem = null;
            Dispatcher.BeginInvoke(new Action(() => { try { SearchBox.Focus(); } catch { } }), DispatcherPriority.Input);
        }

        private void GoRoot()
        {
            _currentGroupId = null;
            _syncingSearch = true;
            SearchBox.Text = string.Empty;
            _syncingSearch = false;
            _filter = string.Empty;
            RebuildTiles();
            UpdateHeader();
        }

        /// <summary>主界面「快捷收纳盒」板块改了 data.json 后调用：重读数据并刷新卡片。</summary>
        public void ReloadFromStore()
        {
            _data = Store.Load();
            if (_currentGroupId != null && _data.Groups.All(g => g.Id != _currentGroupId))
                _currentGroupId = null;
            RebuildTiles();
            UpdateHeader();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingSearch) return;
            _filter = SearchBox.Text.Trim();
            RebuildTiles();
            if (_filter.Length > 0) ItemsList.SelectedIndex = _view.IsEmpty ? -1 : 0;
        }

        internal void ShowToast(string message)
        {
            ToastText.Text = message;
            Toast.Visibility = Visibility.Visible;
            Toast.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));

            _toastTimer?.Stop();
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
            _toastTimer.Tick += (_, _) =>
            {
                _toastTimer!.Stop();
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(220));
                fade.Completed += (_, _) => Toast.Visibility = Visibility.Collapsed;
                Toast.BeginAnimation(OpacityProperty, fade);
            };
            _toastTimer.Start();
        }

        #endregion

        #region 增删改 / 分组

        private void Save()
        {
            Store.Save(_data);
        }

        private IEnumerable<ShortcutItem> GroupSiblings(ShortcutItem item)
            => _data.Items.Where(i => SameGroup(i, item));

        private void AddPaths(IEnumerable<string> paths)
        {
            var targetGroupId = _currentGroupId;      // 在分组里添加就直接放进这个分组
            var added = 0;
            foreach (var raw in paths)
            {
                var path = raw?.Trim();
                if (string.IsNullOrEmpty(path)) continue;
                if (!File.Exists(path) && !Directory.Exists(path)) continue;
                if (_data.Items.Any(i => string.Equals(i.Target, path, StringComparison.OrdinalIgnoreCase)))
                {
                    ShowToast("已经在收纳里了：" + Path.GetFileName(path));
                    continue;
                }

                var kind = Directory.Exists(path)
                    ? ItemKind.Folder
                    : (IsAppLike(path) ? ItemKind.App : ItemKind.File);

                var name = SuggestName(path, kind);
                if (string.IsNullOrWhiteSpace(name)) name = path;

                var icon = IconService.CreateFromTarget(path);
                var item = new ShortcutItem
                {
                    Name = name,
                    Target = path,
                    Kind = kind,
                    Icon = icon,
                    GroupId = targetGroupId,
                };
                item.IconSource = IconService.LoadBitmap(icon) ?? IconService.DefaultIcon(kind);
                _data.Items.Add(item);
                added++;
            }

            if (added > 0)
            {
                Save();
                RebuildTiles();
                var group = CurrentGroup;
                ShowToast(group != null ? $"已收纳 {added} 个项目到「{group.Name}」" : $"已收纳 {added} 个项目");
            }
        }

        /// <summary>尽量给一个好认的名字：文件夹用资源管理器显示名，程序用文件描述，其余用文件名。</summary>
        private static string SuggestName(string path, ItemKind kind)
        {
            if (kind == ItemKind.Folder)
            {
                var display = ShellIcon.GetDisplayName(path);
                if (!string.IsNullOrWhiteSpace(display)) return display!.Trim();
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

        private static bool IsAppLike(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext is ".exe" or ".lnk" or ".bat" or ".cmd" or ".msi" or ".url";
        }

        private void AddApp_Click()
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择要收纳的应用程序",
                Filter = "程序 (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|所有文件 (*.*)|*.*",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
        }

        private void AddFolder_Click()
        {
            var dialog = new OpenFolderDialog
            {
                Title = "选择要收纳的文件夹",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == true) AddPaths(dialog.FolderNames);
        }

        private void AddFile_Click()
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择要收纳的文件",
                Filter = "所有文件 (*.*)|*.*",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) == true) AddPaths(dialog.FileNames);
        }

        private void Remove(ShortcutItem item)
        {
            if (item.Kind == ItemKind.Group) return;
            _data.Items.Remove(item);
            Save();
            RebuildTiles();
            ShowToast("已从收纳中移除（原文件未删除）");
        }

        private string MakeUniqueGroupName(string name)
        {
            if (_data.Groups.All(g => !string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
                return name;
            for (int n = 2; ; n++)
            {
                var candidate = name + " " + n;
                if (_data.Groups.All(g => !string.Equals(g.Name, candidate, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            }
        }

        /// <summary>弹输入框问名字，创建并加进 _data.Groups（不保存，由调用方 Save）。</summary>
        private ShortcutGroup? PromptForNewGroup(string title)
        {
            using (Modal())
            {
                var dialog = new InputDialog(title, "分组名称", string.Empty) { Owner = this };
                if (dialog.ShowDialog() != true) return null;
                var name = dialog.Value.Trim();
                if (name.Length == 0) return null;
                var group = new ShortcutGroup { Name = MakeUniqueGroupName(name) };
                _data.Groups.Add(group);
                return group;
            }
        }

        private void CreateGroupAndShow()
        {
            var group = PromptForNewGroup("新建分组");
            if (group == null) return;

            _currentGroupId = null;
            _syncingSearch = true;
            SearchBox.Text = string.Empty;
            _syncingSearch = false;
            _filter = string.Empty;

            Save();
            RebuildTiles();
            UpdateHeader();
            SelectTile(group.Id);
            ShowToast("已新建分组「" + group.Name + "」");
        }

        private void RenameGroup(ShortcutGroup group)
        {
            using (Modal())
            {
                var dialog = new InputDialog("重命名分组", "分组名称", group.Name) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                var name = dialog.Value.Trim();
                if (name.Length == 0) return;
                group.Name = name;
                Save();
                RebuildTiles();
                UpdateHeader();
                SelectTile(group.Id);
            }
        }

        private void DissolveGroup(ShortcutGroup group)
        {
            bool hasItems = _data.Items.Any(i => IsInGroup(i, group.Id));
            if (hasItems)
            {
                using (Modal())
                {
                    var result = MessageBox.Show(this,
                        $"解散分组「{group.Name}」？\n\n分组里的项目会回到收纳盒主界面，不会被删除。",
                        "快捷收纳盒", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (result != MessageBoxResult.Yes) return;
                }
            }

            foreach (var item in _data.Items)
                if (IsInGroup(item, group.Id)) item.GroupId = null;
            _data.Groups.Remove(group);
            if (_currentGroupId == group.Id) _currentGroupId = null;

            Save();
            RebuildTiles();
            UpdateHeader();
            ShowToast("已解散分组「" + group.Name + "」");
        }

        private void MoveGroup(ShortcutGroup group, int delta)
        {
            int i = _data.Groups.IndexOf(group);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= _data.Groups.Count) return;
            _data.Groups.RemoveAt(i);
            _data.Groups.Insert(j, group);
            Save();
            RebuildTiles();
            SelectTile(group.Id);
        }

        private void MoveItem(ShortcutItem item, int delta)
        {
            var siblings = GroupSiblings(item).ToList();
            int i = siblings.IndexOf(item);
            int j = i + delta;
            if (i < 0 || j < 0 || j >= siblings.Count) return;

            var other = siblings[j];
            _data.Items.Remove(item);
            int otherIndex = _data.Items.IndexOf(other);
            _data.Items.Insert(delta < 0 ? otherIndex : otherIndex + 1, item);

            Save();
            RebuildTiles();
            SelectTile(item.Id);
        }

        private void MoveItemToGroup(ShortcutItem item, string groupId)
        {
            item.GroupId = groupId;
            Save();
            RebuildTiles();
            var group = _data.Groups.FirstOrDefault(g => g.Id == groupId);
            ShowToast("已放入分组「" + (group?.Name ?? "") + "」");
        }

        private void MoveItemToNewGroup(ShortcutItem item)
        {
            var group = PromptForNewGroup("新建分组并放入");
            if (group == null) return;
            item.GroupId = group.Id;
            Save();
            RebuildTiles();
            UpdateHeader();
            ShowToast("已新建分组「" + group.Name + "」并放入「" + item.Name + "」");
        }

        #endregion

        #region 打开

        private void OpenItem(ShortcutItem item)
        {
            if (item.Kind == ItemKind.Group)
            {
                EnterGroup(item.Id);
                return;
            }

            if (string.IsNullOrWhiteSpace(item.Target)) return;

            if (!File.Exists(item.Target) && !Directory.Exists(item.Target))
            {
                using (Modal())
                {
                    var result = MessageBox.Show(this,
                        $"找不到目标：\n{item.Target}\n\n是否把它从收纳中移除？", "快捷收纳盒",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning);
                    if (result == MessageBoxResult.Yes) Remove(item);
                }
                return;
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = item.Target,
                    UseShellExecute = true
                };
                if (!string.IsNullOrWhiteSpace(item.Arguments))
                    psi.Arguments = item.Arguments;
                if (item.Kind != ItemKind.Folder)
                {
                    var dir = Path.GetDirectoryName(item.Target);
                    if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
                }

                Process.Start(psi);
            }
            catch (Exception ex)
            {
                AppPaths.Log("打开失败: " + item.Target + " -> " + ex.Message);
                ShowToast("打开失败：" + ex.Message);
            }
        }

        private void RunAsAdmin(ShortcutItem item)
        {
            if (item.Kind == ItemKind.Group) return;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = item.Target,
                    UseShellExecute = true,
                    Verb = "runas"
                };
                if (!string.IsNullOrWhiteSpace(item.Arguments)) psi.Arguments = item.Arguments;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowToast("无法以管理员身份运行：" + ex.Message);
            }
        }

        private void LocateItem(ShortcutItem item)
        {
            if (item.Kind == ItemKind.Group) return;
            try
            {
                if (Directory.Exists(item.Target))
                    Process.Start("explorer.exe", "\"" + item.Target + "\"");
                else
                    Process.Start("explorer.exe", "/select,\"" + item.Target + "\"");
            }
            catch (Exception ex)
            {
                ShowToast("打开位置失败：" + ex.Message);
            }
        }

        #endregion

        #region 窗口事件

        private IDisposable Modal() => new DialogScope(this);

        private sealed class DialogScope : IDisposable
        {
            private readonly MainWindow _owner;
            public DialogScope(MainWindow owner)
            {
                _owner = owner;
            }
            public void Dispose()
            {
                try { if (_owner.IsVisible) _owner.Activate(); } catch { }
            }
        }

        private void Root_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
            => DragHelper.Handle(this, e);

        /// <summary>
        /// Esc 的统一动作：在分组里先回到主界面，在主界面则隐藏。
        /// 主窗口的 Esc 可能来自三个地方：WPF 自己的 PreviewKeyDown；输入法把键
        /// 标成 Key.ImeProcessed 时（此时 Key 是 ImeProcessed，真正按的是 ImeProcessedKey）；
        /// 以及 WinForms 消息循环下 keydown 送不进 WPF 时，由宿主的全局键盘钩子兜底调用。
        /// </summary>
        internal void HandleEscape()
        {
            if (!IsVisible) return;
            if (_dragActive) { EndDrag(); return; }   // 拖拽中先取消拖拽
            if (_currentGroupId != null) GoRoot();
            else HideToBackground();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 输入法处于中文/组字状态时，Esc 会以 Key.ImeProcessed 的形式送进来
            Key key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey
                    : e.Key == Key.System ? e.SystemKey
                    : e.Key;
            if (key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
            }
        }

        private void ItemsList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && ItemsList.SelectedItem is ShortcutItem item)
            {
                OpenItem(item);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && ItemsList.SelectedIndex < 0 && !_view.IsEmpty)
            {
                ItemsList.SelectedIndex = 0;
                e.Handled = true;
            }
        }

        private void Tile_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is ListBoxItem { DataContext: ShortcutItem item })
            {
                e.Handled = true;
                OpenItem(item);
            }
        }

        #region 拖拽排序

        private enum DropKind { None, Reorder, IntoGroup }

        private ShortcutItem? _dragTile;
        private Point _dragStart;
        private bool _dragActive;
        private DropKind _dropKind;
        private ShortcutItem? _dropTarget;
        private bool _dropAfter;
        private ScrollViewer? _listScroll;

        private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
        {
            while (node != null)
            {
                if (node is T match) return match;
                node = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D
                    ? System.Windows.Media.VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return null;
        }

        private static T? FindVisualChild<T>(DependencyObject? node) where T : DependencyObject
        {
            if (node == null) return null;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
                if (child is T match) return match;
                var found = FindVisualChild<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        private bool CanDrag(ShortcutItem tile)
        {
            if (_currentGroupId != null)
                return _data.Items.Count(i => IsInGroup(i, _currentGroupId)) > 1;
            if (tile.Kind == ItemKind.Group)
                return _data.Groups.Count > 1;
            int ungrouped = _data.Items.Count(i => string.IsNullOrWhiteSpace(i.GroupId));
            return ungrouped > 1 || _data.Groups.Count > 0;      // 单个项目也允许拖到分组卡片上
        }

        private void ItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragTile = null;
            _dragActive = false;
            if (_filter.Length > 0) return;                     // 搜索状态下不拖拽排序
            if (e.OriginalSource is not DependencyObject src) return;
            var container = FindAncestor<ListBoxItem>(src);
            if (container?.DataContext is ShortcutItem tile)
            {
                _dragTile = tile;
                _dragStart = e.GetPosition(ItemsList);
            }
        }

        private void ItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragTile == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                EndDrag();
                return;
            }

            var pos = e.GetPosition(ItemsList);
            if (!_dragActive)
            {
                if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
                    return;
                if (!CanDrag(_dragTile))
                {
                    _dragTile = null;
                    return;
                }

                _dragActive = true;
                _dropKind = DropKind.None;
                _dropTarget = null;
                _listScroll ??= FindVisualChild<ScrollViewer>(ItemsList);
                ItemsList.CaptureMouse();
                ItemsList.Cursor = Cursors.SizeAll;
                ItemsList.SelectedItem = _dragTile;
                BeginGhost(_dragTile);
            }

            e.Handled = true;
            UpdateDropFeedback(pos);
        }

        private void ItemsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragTile == null) return;
            if (!_dragActive)
            {
                _dragTile = null;       // 普通点击，不是拖拽
                return;
            }

            UpdateDropFeedback(e.GetPosition(ItemsList));
            e.Handled = true;

            var tile = _dragTile;
            var target = _dropTarget;
            var kind = _dropKind;
            bool after = _dropAfter;
            EndDrag();
            ApplyDrop(tile, target, kind, after);
        }

        private void BeginGhost(ShortcutItem tile)
        {
            GhostIcon.Source = tile.IconSource;
            GhostName.Text = tile.Name;
            DragGhost.Visibility = Visibility.Visible;
        }

        private void EndDrag()
        {
            try { if (ItemsList.IsMouseCaptured) ItemsList.ReleaseMouseCapture(); } catch { }
            ItemsList.Cursor = null;
            DropLine.Visibility = Visibility.Collapsed;
            DropGroupBox.Visibility = Visibility.Collapsed;
            DragGhost.Visibility = Visibility.Collapsed;
            _dragTile = null;
            _dragActive = false;
            _dropKind = DropKind.None;
            _dropTarget = null;
            _dropAfter = false;
        }

        private void UpdateDropFeedback(Point posInList)
        {
            _dropKind = DropKind.None;
            _dropTarget = null;
            _dropAfter = false;
            DropLine.Visibility = Visibility.Collapsed;
            DropGroupBox.Visibility = Visibility.Collapsed;

            if (_dragTile == null) return;

            // 图标虚影跟随鼠标
            var layerPos = ItemsList.TranslatePoint(posInList, DragLayer);
            Canvas.SetLeft(DragGhost, layerPos.X - DragGhost.Width / 2);
            Canvas.SetTop(DragGhost, layerPos.Y - DragGhost.Height / 2);

            // 靠近列表上下边缘时自动滚动
            if (_listScroll != null)
            {
                if (posInList.Y < 28 && _listScroll.VerticalOffset > 0)
                    _listScroll.ScrollToVerticalOffset(Math.Max(0, _listScroll.VerticalOffset - 24));
                else if (posInList.Y > ItemsList.ActualHeight - 28)
                    _listScroll.ScrollToVerticalOffset(_listScroll.VerticalOffset + 24);
            }

            var hit = ItemsList.InputHitTest(posInList) as DependencyObject;
            var container = hit == null ? null : FindAncestor<ListBoxItem>(hit);
            if (container?.DataContext is not ShortcutItem target || ReferenceEquals(target, _dragTile))
                return;

            bool dragIsGroup = _dragTile.Kind == ItemKind.Group;
            bool targetIsGroup = target.Kind == ItemKind.Group;

            if (dragIsGroup != targetIsGroup)
            {
                // 主界面里把项目拖到分组卡片上：放进这个分组
                if (!dragIsGroup && targetIsGroup && _currentGroupId == null)
                {
                    _dropKind = DropKind.IntoGroup;
                    _dropTarget = target;
                    var box = container.TransformToAncestor(ItemsList)
                        .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
                    var boxTopLeft = ItemsList.TranslatePoint(new Point(box.Left, box.Top), DragLayer);
                    Canvas.SetLeft(DropGroupBox, boxTopLeft.X - 2);
                    Canvas.SetTop(DropGroupBox, boxTopLeft.Y - 2);
                    DropGroupBox.Width = box.Width + 4;
                    DropGroupBox.Height = box.Height + 4;
                    DropGroupBox.Visibility = Visibility.Visible;
                }
                return;
            }

            // 同类之间排序：按悬停卡片左右半区决定插在前面还是后面
            var bounds = container.TransformToAncestor(ItemsList)
                .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
            bool after = posInList.X > bounds.Left + bounds.Width / 2;
            _dropKind = DropKind.Reorder;
            _dropTarget = target;
            _dropAfter = after;

            var topLeft = ItemsList.TranslatePoint(new Point(bounds.Left, bounds.Top), DragLayer);
            double lineX = ItemsList.TranslatePoint(new Point(after ? bounds.Right : bounds.Left, bounds.Top), DragLayer).X;
            const double inset = 6;
            DropLine.Height = Math.Max(24, bounds.Height - inset * 2);
            Canvas.SetLeft(DropLine, lineX - DropLine.Width / 2);
            Canvas.SetTop(DropLine, topLeft.Y + inset);
            DropLine.Visibility = Visibility.Visible;
        }

        private void ApplyDrop(ShortcutItem tile, ShortcutItem? target, DropKind kind, bool after)
        {
            if (target == null || kind == DropKind.None) return;

            if (kind == DropKind.IntoGroup)
            {
                MoveTileIntoGroup(tile, target);
                return;
            }

            if (ReferenceEquals(tile, target)) return;

            if (tile.Kind == ItemKind.Group)
            {
                if (target.Kind != ItemKind.Group) return;
                var group = GroupOf(tile);
                var targetGroup = GroupOf(target);
                if (group == null || targetGroup == null || ReferenceEquals(group, targetGroup)) return;
                if (!MoveBeforeOrAfter(_data.Groups, group, targetGroup, after)) return;
            }
            else
            {
                if (target.Kind == ItemKind.Group)
                {
                    MoveTileIntoGroup(tile, target);     // 松手前拖出卡片边缘的兜底：仍按放入分组处理
                    return;
                }
                if (!MoveBeforeOrAfter(_data.Items, tile, target, after)) return;
            }

            Save();
            RebuildTiles();
            SelectTile(tile.Id);
        }

        private void MoveTileIntoGroup(ShortcutItem tile, ShortcutItem groupTile)
        {
            if (tile.Kind == ItemKind.Group || groupTile.Kind != ItemKind.Group) return;
            var group = GroupOf(groupTile);
            if (group == null) return;
            if (string.Equals(tile.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)) return;
            tile.GroupId = group.Id;
            Save();
            RebuildTiles();
            ShowToast("已放入分组「" + group.Name + "」");
        }

        private static bool MoveBeforeOrAfter<T>(List<T> list, T moving, T target, bool after) where T : class
        {
            if (ReferenceEquals(moving, target)) return false;
            int from = list.IndexOf(moving);
            if (from < 0) return false;
            list.RemoveAt(from);
            int ti = list.IndexOf(target);
            if (ti < 0)
            {
                list.Insert(Math.Min(from, list.Count), moving);
                return false;
            }
            list.Insert(after ? ti + 1 : ti, moving);
            return true;
        }

        #endregion

        private void Root_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                DropHint.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Root_DragLeave(object sender, DragEventArgs e)
        {
            DropHint.Visibility = Visibility.Collapsed;
        }

        private void Root_Drop(object sender, DragEventArgs e)
        {
            DropHint.Visibility = Visibility.Collapsed;
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
                AddPaths(files);
            e.Handled = true;
        }

        #endregion

        #region 顶栏按钮

        private void AddButton_Click(object sender, RoutedEventArgs e)
        {
            if (AddButton.ContextMenu == null) return;
            AddButton.ContextMenu.PlacementTarget = AddButton;
            AddButton.ContextMenu.Placement = PlacementMode.Bottom;
            AddButton.ContextMenu.IsOpen = true;
        }

        private void MenuAddApp_Click(object sender, RoutedEventArgs e)
        {
            using (Modal()) AddApp_Click();
        }

        private void MenuAddFolder_Click(object sender, RoutedEventArgs e)
        {
            using (Modal()) AddFolder_Click();
        }

        private void MenuAddFile_Click(object sender, RoutedEventArgs e)
        {
            using (Modal()) AddFile_Click();
        }

        private void MenuNewGroup_Click(object sender, RoutedEventArgs e) => CreateGroupAndShow();

        private void NewGroupButton_Click(object sender, RoutedEventArgs e) => CreateGroupAndShow();

        private void BackButton_Click(object sender, RoutedEventArgs e) => GoRoot();

        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            public IntPtr Handle { get; }
            public Win32Owner(IntPtr handle) { Handle = handle; }
        }

        private void MenuInstalledApps_Click(object sender, RoutedEventArgs e)
        {
            using (Modal())
            {
                VbeComplete.InstalledAppsForm? form = null;
                try
                {
                    var helper = new WindowInteropHelper(this);
                    var owner = new Win32Owner(helper.Handle);
                    form = new VbeComplete.InstalledAppsForm(_data, _currentGroupId);
                    var result = form.ShowDialog(owner);
                    int added = form.AddedCount;
                    int skipped = form.SkippedCount;
                    if (result == System.Windows.Forms.DialogResult.OK && added > 0)
                    {
                        Save();
                        RebuildTiles();
                        UpdateHeader();
                        ShowToast("已导入 " + added + " 个本机应用" + (skipped > 0 ? "（跳过 " + skipped + " 个已在收纳中）" : ""));
                    }
                }
                catch (Exception ex)
                {
                    AppPaths.Log("识别本机应用失败: " + ex);
                    ShowToast("识别本机应用失败：" + ex.Message);
                }
                finally
                {
                    try { form?.Dispose(); } catch { }
                }
            }
        }

        private void MenuOpenIcons_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                AppPaths.EnsureDirs();
                Process.Start("explorer.exe", "\"" + AppPaths.IconsDir + "\"");
            }
            catch (Exception ex) { ShowToast("打开图标库失败：" + ex.Message); }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

        public void OpenSettings()
        {
            using (Modal())
            {
                var window = new SettingsWindow(_data.Settings) { Owner = this };
                if (window.ShowDialog() == true)
                {
                    Save();
                    ShowToast("设置已保存");
                }
            }
        }

        private void HideButton_Click(object sender, RoutedEventArgs e) => HideToBackground();

        #endregion

        #region 卡片右键菜单

        private static ShortcutItem? ItemOf(object sender)
        {
            if (sender is MenuItem mi)
            {
                if (mi.DataContext is ShortcutItem item) return item;
                if (mi.Parent is ContextMenu cm && cm.PlacementTarget is FrameworkElement fe)
                    return fe.DataContext as ShortcutItem;
            }
            return null;
        }

        private ShortcutGroup? GroupOf(ShortcutItem tile)
            => _data.Groups.FirstOrDefault(g => g.Id == tile.Id);

        private void ItemMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is not ContextMenu menu) return;

            var tile = (menu.PlacementTarget as FrameworkElement)?.DataContext as ShortcutItem;

            // 移除上次动态插入的映射菜单项
            for (int i = menu.Items.Count - 1; i >= 0; i--)
                if (menu.Items[i] is MenuItem dynMi && (dynMi.Tag as string) == "dyn")
                    menu.Items.RemoveAt(i);

            bool isGroup = tile != null && tile.Kind == ItemKind.Group;
            bool inGroup = tile != null && !isGroup && !string.IsNullOrWhiteSpace(tile.GroupId);

            foreach (var obj in menu.Items)
            {
                if (obj is MenuItem mi)
                {
                    string tag = mi.Tag as string ?? string.Empty;
                    bool visible = true;
                    if (tag == "admin") visible = tile != null && !isGroup && tile.Kind == ItemKind.App;
                    else if (tag == "itemOnly") visible = tile != null && !isGroup;
                    else if (tag == "groupOnly") visible = isGroup;
                    else if (tag == "ungroupOnly") visible = inGroup;
                    mi.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                }
                else if (obj is Separator sp)
                {
                    string tag = sp.Tag as string ?? string.Empty;
                    bool visible = true;
                    if (tag == "itemOnly") visible = tile != null && !isGroup;
                    else if (tag == "groupOnly") visible = isGroup;
                    else if (tag == "moveSep") visible = tile != null && !isGroup;
                    sp.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                }
            }

            if (tile != null && !isGroup)
            {
                int moveSepIndex = -1;
                for (int i = 0; i < menu.Items.Count; i++)
                {
                    if (menu.Items[i] is Separator sp && (sp.Tag as string) == "moveSep")
                    {
                        moveSepIndex = i;
                        break;
                    }
                }
                if (moveSepIndex >= 0)
                {
                    int insertAt = moveSepIndex + 1;
                    foreach (var group in _data.Groups)
                    {
                        if (string.Equals(tile.GroupId, group.Id, StringComparison.OrdinalIgnoreCase)) continue;
                        var capturedGroup = group;
                        var mi = new MenuItem
                        {
                            Header = "移入分组「" + group.Name + "」",
                            Tag = "dyn",
                        };
                        mi.Click += (_, _) => MoveItemToGroup(tile, capturedGroup.Id);
                        menu.Items.Insert(insertAt++, mi);
                    }

                    var newGroupItem = new MenuItem { Header = "新建分组并放入…", Tag = "dyn" };
                    newGroupItem.Click += (_, _) => MoveItemToNewGroup(tile);
                    menu.Items.Insert(insertAt++, newGroupItem);
                }
            }
        }

        private void MenuOpen_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is { } item) OpenItem(item);
        }

        private void MenuRunAsAdmin_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is { } item) RunAsAdmin(item);
        }

        private void MenuLocate_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is { } item) LocateItem(item);
        }

        private void MenuChangeIcon_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } item || item.Kind == ItemKind.Group) return;
            using (Modal())
            {
                var picker = new IconPickerWindow(item.Icon) { Owner = this };
                if (picker.ShowDialog() != true || string.IsNullOrEmpty(picker.SelectedFile)) return;

                var stored = IconService.StoreIcon(picker.SelectedFile!);
                if (stored == null)
                {
                    ShowToast("这个图标无法使用，换一个试试");
                    return;
                }

                item.Icon = stored;
                item.IconSource = IconService.LoadBitmap(stored) ?? IconService.DefaultIcon(item.Kind);
                Save();
                ShowToast("图标已更新");
            }
        }

        private void MenuExtractIcon_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } item || item.Kind == ItemKind.Group) return;
            using (Modal())
            {
                var dialog = new OpenFileDialog
                {
                    Title = "选择要提取图标的文件",
                    Filter = "程序与图标 (*.exe;*.dll;*.lnk;*.ico)|*.exe;*.dll;*.lnk;*.ico|所有文件 (*.*)|*.*"
                };
                if (dialog.ShowDialog(this) != true) return;

                var stored = IconService.StoreIcon(dialog.FileName);
                if (stored == null)
                {
                    ShowToast("没能从这个文件里提取到图标");
                    return;
                }
                item.Icon = stored;
                item.IconSource = IconService.LoadBitmap(stored) ?? IconService.DefaultIcon(item.Kind);
                Save();
                ShowToast("图标已更新");
            }
        }

        private void MenuRename_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } tile) return;

            if (tile.Kind == ItemKind.Group)
            {
                var group = GroupOf(tile);
                if (group != null) RenameGroup(group);
                return;
            }

            using (Modal())
            {
                var dialog = new InputDialog("重命名", "显示名称", tile.Name) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                var name = dialog.Value.Trim();
                if (name.Length == 0) return;
                tile.Name = name;
                Save();
                RebuildTiles();
                SelectTile(tile.Id);
            }
        }

        private void MenuArguments_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } item || item.Kind == ItemKind.Group) return;
            using (Modal())
            {
                var dialog = new InputDialog("启动参数", "留空表示不带参数", item.Arguments ?? string.Empty) { Owner = this };
                if (dialog.ShowDialog() != true) return;
                item.Arguments = string.IsNullOrWhiteSpace(dialog.Value) ? null : dialog.Value.Trim();
                Save();
                ShowToast("启动参数已保存");
            }
        }

        private void MenuMoveUp_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } tile) return;
            if (tile.Kind == ItemKind.Group)
            {
                var group = GroupOf(tile);
                if (group != null) MoveGroup(group, -1);
            }
            else MoveItem(tile, -1);
        }

        private void MenuMoveDown_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } tile) return;
            if (tile.Kind == ItemKind.Group)
            {
                var group = GroupOf(tile);
                if (group != null) MoveGroup(group, +1);
            }
            else MoveItem(tile, +1);
        }

        private void MenuUngroup_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } item || item.Kind == ItemKind.Group) return;
            if (string.IsNullOrWhiteSpace(item.GroupId)) return;
            item.GroupId = null;
            Save();
            RebuildTiles();
            ShowToast("已移出分组，项目回到主界面");
        }

        private void MenuDissolveGroup_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is not { } tile || tile.Kind != ItemKind.Group) return;
            var group = GroupOf(tile);
            if (group != null) DissolveGroup(group);
        }

        private void MenuRemove_Click(object sender, RoutedEventArgs e)
        {
            if (ItemOf(sender) is { } item && item.Kind != ItemKind.Group) Remove(item);
        }

        #endregion
    }
}
