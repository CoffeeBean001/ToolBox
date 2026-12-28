#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuickBox.Models;

namespace QuickBox.Services
{
    /// <summary>
    /// 图标加载：全部来自磁盘（exe 旁边的 icons\ 图标库，或用户数据目录 data\icons\），
    /// 不再把 500 个内置图标打进 exe —— 与原版 QuickBox 的目录结构一致。
    /// </summary>
    public static class IconService
    {
        private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".ico", ".bmp", ".gif" };

        public static bool IsSupportedImage(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return Array.IndexOf(ImageExtensions, ext) >= 0;
        }

        public static BitmapImage? LoadBitmap(string? storedPath, int decodeWidth = 128)
        {
            if (string.IsNullOrWhiteSpace(storedPath)) return null;
            var full = AppPaths.Resolve(storedPath);
            if (!File.Exists(full)) return null;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                bmp.UriSource = new Uri(full, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>按类型给一个默认图标（来自图标库）。</summary>
        public static BitmapImage? DefaultIcon(ItemKind kind)
        {
            string name = kind switch
            {
                ItemKind.Folder => "folder.png",
                ItemKind.Group => "folder.png",
                ItemKind.App => "window.png",
                _ => "file-earmark.png"
            };
            return LoadBitmap("icons/" + name) ?? LoadBitmap("app.png");
        }

        /// <summary>
        /// 分组卡片的预览图：圆角浅蓝底 + 2×2 小图标，像手机桌面上的文件夹。
        /// 分组为空时中间放一个文件夹图标。
        /// </summary>
        public static BitmapImage? CreateGroupPreview(IEnumerable<BitmapImage?> icons)
        {
            try
            {
                const int size = 128;
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    var bg = new SolidColorBrush(Color.FromRgb(0xEE, 0xF3, 0xFB));
                    var stroke = new SolidColorBrush(Color.FromRgb(0xD4, 0xDF, 0xF0));
                    bg.Freeze();
                    stroke.Freeze();
                    dc.DrawRoundedRectangle(bg, new Pen(stroke, 2), new Rect(1, 1, size - 2, size - 2), 30, 30);

                    var list = icons == null
                        ? new List<BitmapImage?>()
                        : icons.Where(i => i != null).Take(4).ToList();

                    if (list.Count == 0)
                    {
                        var folder = LoadBitmap("icons/folder.png", 128);
                        if (folder != null) dc.DrawImage(folder, new Rect(32, 32, 64, 64));
                    }
                    else
                    {
                        const double pad = 18, gap = 10;
                        double cell = (size - pad * 2 - gap) / 2;
                        for (int i = 0; i < list.Count; i++)
                        {
                            int row = i / 2, col = i % 2;
                            var rect = new Rect(pad + col * (cell + gap), pad + row * (cell + gap), cell, cell);
                            dc.PushClip(new RectangleGeometry(rect, 9, 9));
                            dc.DrawImage(list[i]!, rect);
                            dc.Pop();
                        }
                    }
                }

                var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv);
                rtb.Freeze();

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                ms.Position = 0;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch (Exception ex)
            {
                AppPaths.Log("生成分组预览图失败: " + ex.Message);
                return null;
            }
        }

        /// <summary>从目标文件/文件夹提取图标，保存为 png，返回存储路径（相对数据目录）。</summary>
        public static string? CreateFromTarget(string target)
        {
            AppPaths.EnsureDirs();
            var rel = "data/icons/" + HashKey(target) + ".png";
            var full = AppPaths.Resolve(rel);
            if (File.Exists(full)) return rel;

            var src = ShellIcon.Get(target, 256);
            if (src == null) return null;

            try
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(src));
                using var fs = File.Create(full);
                encoder.Save(fs);
                return rel;
            }
            catch (Exception ex)
            {
                AppPaths.Log("保存提取图标失败: " + target + " -> " + ex.Message);
                return null;
            }
        }

        /// <summary>把外部图片复制进 data/icons，返回存储路径。</summary>
        public static string? ImportImage(string sourceFile)
        {
            try
            {
                AppPaths.EnsureDirs();
                var ext = Path.GetExtension(sourceFile).ToLowerInvariant();
                if (!IsSupportedImage(sourceFile)) ext = ".png";
                var rel = "data/icons/import_" + HashKey(sourceFile) + ext;
                var full = AppPaths.Resolve(rel);
                if (!File.Exists(full)) File.Copy(sourceFile, full, true);
                return rel;
            }
            catch (Exception ex)
            {
                AppPaths.Log("导入图标失败: " + sourceFile + " -> " + ex.Message);
                return null;
            }
        }

        /// <summary>把用户选定的图标文件“落库”：图标库内直接引用，外部图片复制进 data/icons，其它则尝试提取图标。</summary>
        public static string? StoreIcon(string sourceFile)
        {
            if (string.IsNullOrWhiteSpace(sourceFile) || !File.Exists(sourceFile)) return null;

            var full = Path.GetFullPath(sourceFile);
            try
            {
                var iconsRoot = Path.GetFullPath(AppPaths.IconsDir) + Path.DirectorySeparatorChar;
                if (full.StartsWith(iconsRoot, StringComparison.OrdinalIgnoreCase))
                    return AppPaths.ToStoredPath(full);
            }
            catch { }

            if (IsSupportedImage(full)) return ImportImage(full);
            return CreateFromTarget(full);
        }

        private static string HashKey(string target)
        {
            string stamp = "0";
            try
            {
                var fi = new FileInfo(target);
                if (fi.Exists) stamp = fi.LastWriteTimeUtc.Ticks.ToString();
                else if (Directory.Exists(target)) stamp = "dir";
            }
            catch { }

            var raw = target.ToLowerInvariant() + "|" + stamp;
            var bytes = MD5.HashData(Encoding.UTF8.GetBytes(raw));
            var sb = new StringBuilder();
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString()[..16];
        }
    }
}
