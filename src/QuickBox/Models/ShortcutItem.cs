#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace QuickBox.Models
{
    public enum ItemKind
    {
        App,
        Folder,
        File,
        /// <summary>界面上的分组卡片（只在内存里生成，不写进 data.json 的 Items）</summary>
        Group
    }

    public class ShortcutItem : INotifyPropertyChanged
    {
        private string _name = string.Empty;
        private string? _icon;
        private BitmapImage? _iconSource;
        private int _childCount;

        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; Raise(); } }
        }

        /// <summary>目标路径（exe / 文件夹 / 任意文件）</summary>
        public string Target { get; set; } = string.Empty;

        public string? Arguments { get; set; }

        public ItemKind Kind { get; set; } = ItemKind.File;

        /// <summary>所属分组 Id；null / 空 = 直接在收纳盒主界面（未分组）</summary>
        public string? GroupId { get; set; }

        /// <summary>图标路径（相对程序目录，或以 icons/ 开头）</summary>
        public string? Icon
        {
            get => _icon;
            set { if (_icon != value) { _icon = value; Raise(); } }
        }

        public string? Note { get; set; }

        /// <summary>界面上显示的位图。换图标后必须触发变更通知，卡片才会立刻重画。</summary>
        [JsonIgnore]
        public BitmapImage? IconSource
        {
            get => _iconSource;
            set { if (!ReferenceEquals(_iconSource, value)) { _iconSource = value; Raise(); } }
        }

        /// <summary>分组卡片里显示的项目数（只用于界面）</summary>
        [JsonIgnore]
        public int ChildCount
        {
            get => _childCount;
            set { if (_childCount != value) { _childCount = value; Raise(); } }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Raise([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>收纳盒里的分组（像手机桌面上的文件夹）：只存名字，成员关系记在 ShortcutItem.GroupId 上。</summary>
    public class ShortcutGroup : INotifyPropertyChanged
    {
        private string _name = string.Empty;

        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        public string Name
        {
            get => _name;
            set { if (_name != value) { _name = value; Raise(); } }
        }

        public string? Note { get; set; }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Raise([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class AppSettings
    {
        public double? LastX { get; set; }
        public double? LastY { get; set; }
    }

    public class AppData
    {
        public List<ShortcutItem> Items { get; set; } = new();

        /// <summary>分组（顺序即主界面上的排列顺序）</summary>
        public List<ShortcutGroup> Groups { get; set; } = new();

        public AppSettings Settings { get; set; } = new();
    }
}
