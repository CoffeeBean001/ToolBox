#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace QuickBox.Services
{
    /// <summary>扫描到的一个已安装应用：Name 是展示名，Target 是可直接启动的 exe 或开始菜单快捷方式。</summary>
    public sealed class InstalledApp
    {
        public string Name { get; set; } = string.Empty;
        public string Target { get; set; } = string.Empty;
        /// <summary>用于去重的真实 exe 路径（快捷方式会解析出目标；UWP 等解析不到时为空）</summary>
        public string? ResolvedPath { get; set; }
        public string Source { get; set; } = string.Empty;
        public string? Version { get; set; }
        public string? Publisher { get; set; }
    }

    /// <summary>
    /// 列出本机已安装的应用程序：
    /// · 开始菜单里的 .lnk 快捷方式（含 UWP 商店应用）—— 名字最干净，目标可靠；
    /// · 卸载注册表（HKLM / HKCU，64 与 32 位视图）里的 DisplayIcon / InstallLocation，补上没建快捷方式的程序。
    /// 按「名称归一化」与「解析后的 exe 路径」双重去重；卸载器、帮助文档、更新器等噪声会被过滤。
    /// </summary>
    public static class InstalledAppScanner
    {
        private static readonly Regex TrailingArch = new(
            @"\s*\((?:x64|x86|64-bit|32-bit|64 位|32 位)\)\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // 注册表里的 DisplayName 常带三段版本号（如 "Qoder CN 0.6.11"），去重时忽略它
        private static readonly Regex TrailingVersion = new(
            @"\s+v?\d+\.\d+\.\d+(?:\.\d+)*\s*$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex NameNoise = new(@"[\s\-_·.,，。()（）\[\]【】]+", RegexOptions.Compiled);

        private static readonly string WindowsDir =
            (Environment.GetFolderPath(Environment.SpecialFolder.Windows) ?? @"C:\Windows").TrimEnd('\\') + "\\";

        private static readonly string[] NoiseExeWords =
        {
            "unins", "uninstall", "setup", "installer", "update", "updater", "upgrade",
            "repair", "crash", "report", "helper", "service", "vcredist", "dxsetup",
            "dotnet", "msiexec", "rundll32", "elevate", "notification", "telemetry",
            "diagnostic", "etw", "wow_helper", "vc_redist", "officeclicktorun", "onedrive.app",
            "odcli", "vswhere", "appvcleaner"
        };

        private static readonly string[] IgnoredStartMenuDirs =
        {
            "Administrative Tools", "System Tools", "管理工具", "系统工具"
        };

        private static readonly string[] IgnoredShortcutWords =
        {
            "uninstall", "卸载", "readme", "read me", "帮助", "help", "website", "官网",
            "用户手册", "manual", "license", "许可", "更新日志", "release notes",
            "feedback", "反馈", "检查更新", "check for update", "repair", "修复",
            "on the web", "在线文档", "文档", "遥测", "telemetry",
            "语言首选项", "language preferences"
        };

        private static readonly string[] NoiseAppNameWords =
        {
            "redistributable", "language pack", "语言包", "hotfix", "security update", "update for"
        };

        public static List<InstalledApp> Scan()
        {
            var result = new List<InstalledApp>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(InstalledApp app)
            {
                if (string.IsNullOrWhiteSpace(app.Name) || string.IsNullOrWhiteSpace(app.Target)) return;
                if (!File.Exists(app.Target)) return;
                if (IsNoiseAppName(app.Name)) return;

                var nameKey = NormalizeName(app.Name);
                if (nameKey.Length == 0 || seenNames.Contains(nameKey)) return;

                string? pathKey = null;
                if (!string.IsNullOrWhiteSpace(app.ResolvedPath))
                {
                    try
                    {
                        var full = Path.GetFullPath(app.ResolvedPath!);
                        if (File.Exists(full)) pathKey = full;
                    }
                    catch { }
                }
                if (pathKey != null && seenPaths.Contains(pathKey)) return;

                seenNames.Add(nameKey);
                if (pathKey != null) seenPaths.Add(pathKey);
                if (pathKey != null) app.ResolvedPath = pathKey;
                result.Add(app);
            }

            ScanStartMenu(TryAdd);
            ScanRegistry(TryAdd);

            result.Sort((a, b) => string.Compare(a.Name, b.Name, CultureInfo.CurrentCulture, CompareOptions.IgnoreCase));
            return result;
        }

        // ==================================================================
        // 开始菜单快捷方式
        // ==================================================================

        private static void ScanStartMenu(Action<InstalledApp> add)
        {
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs"),
            };

            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                foreach (var file in EnumerateLnkSafe(root))
                {
                    try
                    {
                        if (IsInIgnoredStartMenuDir(root, file)) continue;
                        var name = Path.GetFileNameWithoutExtension(file).Trim();
                        if (name.Length == 0 || IsIgnoredShortcut(name)) continue;

                        var resolved = ResolveShortcutTarget(file);
                        if (!string.IsNullOrWhiteSpace(resolved))
                        {
                            // 快捷方式解析出卸载器 / 更新器之类就跳过
                            if (resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                if (IsNoiseExePath(resolved)) continue;
                            }
                            else
                            {
                                resolved = null; // 指向文件夹 / 文档等：保留 .lnk 本身，但不参与 exe 去重
                            }
                        }

                        add(new InstalledApp
                        {
                            Name = name,
                            Target = file,
                            ResolvedPath = resolved,
                            Source = "开始菜单",
                        });
                    }
                    catch { }
                }
            }
        }

        /// <summary>「管理工具 / 系统工具」这类系统自带目录里的快捷方式不算用户安装的应用。</summary>
        private static bool IsInIgnoredStartMenuDir(string root, string lnkFile)
        {
            try
            {
                var rel = Path.GetRelativePath(root, lnkFile);
                var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                foreach (var part in parts)
                {
                    foreach (var ignored in IgnoredStartMenuDirs)
                        if (string.Equals(part, ignored, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static IEnumerable<string> EnumerateLnkSafe(string root)
        {
            var files = new List<string>();
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir, "*.lnk")) files.Add(f);
                }
                catch { }
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(dir)) stack.Push(d);
                }
                catch { }
            }
            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static bool IsIgnoredShortcut(string name)
        {
            var lower = name.ToLowerInvariant();
            foreach (var word in IgnoredShortcutWords)
                if (lower.Contains(word)) return true;
            return false;
        }

        /// <summary>用 WScript.Shell 解析 .lnk 的目标路径；失败返回 null（UWP 快捷方式通常为空）。</summary>
        private static string? ResolveShortcutTarget(string lnkPath)
        {
            object? shell = null;
            object? shortcut = null;
            try
            {
                var type = Type.GetTypeFromProgID("WScript.Shell");
                if (type == null) return null;
                shell = Activator.CreateInstance(type);
                if (shell == null) return null;
                shortcut = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell,
                    new object[] { lnkPath });
                if (shortcut == null) return null;
                var target = shortcut.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null,
                    shortcut, null) as string;
                return string.IsNullOrWhiteSpace(target) ? null : target.Trim();
            }
            catch { return null; }
            finally
            {
                if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
            }
        }

        // ==================================================================
        // 卸载注册表
        // ==================================================================

        private static void ScanRegistry(Action<InstalledApp> add)
        {
            var targets = new[]
            {
                (RegistryHive.LocalMachine, RegistryView.Registry64),
                (RegistryHive.LocalMachine, RegistryView.Registry32),
                (RegistryHive.CurrentUser, RegistryView.Registry64),
                (RegistryHive.CurrentUser, RegistryView.Registry32),
            };

            foreach (var (hive, view) in targets)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                    using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                    if (uninstall == null) continue;

                    foreach (var subName in uninstall.GetSubKeyNames())
                    {
                        try
                        {
                            using var key = uninstall.OpenSubKey(subName);
                            if (key == null) continue;

                            var displayName = ReadStr(key, "DisplayName");
                            if (string.IsNullOrWhiteSpace(displayName)) continue;
                            if (ReadInt(key, "SystemComponent") == 1) continue;
                            if (!string.IsNullOrWhiteSpace(ReadStr(key, "ParentKeyName"))) continue;

                            var releaseType = ReadStr(key, "ReleaseType") ?? string.Empty;
                            if (releaseType.IndexOf("Update", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                releaseType.IndexOf("Hotfix", StringComparison.OrdinalIgnoreCase) >= 0)
                                continue;

                            var name = displayName.Trim();
                            if (IsNoiseAppName(name)) continue;

                            var displayIcon = ReadStr(key, "DisplayIcon");
                            var installLocation = ReadStr(key, "InstallLocation");
                            var exe = ResolveRegistryExe(displayIcon, installLocation, name);
                            if (string.IsNullOrWhiteSpace(exe)) continue;

                            add(new InstalledApp
                            {
                                Name = name,
                                Target = exe,
                                ResolvedPath = exe,
                                Source = "注册表",
                                Version = ReadStr(key, "DisplayVersion")?.Trim(),
                                Publisher = ReadStr(key, "Publisher")?.Trim(),
                            });
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        private static string? ResolveRegistryExe(string? displayIcon, string? installLocation, string displayName)
        {
            var iconDirs = new List<string>();

            foreach (var raw in IconCandidates(displayIcon))
            {
                if (raw.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(raw))
                {
                    // DisplayIcon 明确指向一个 exe：能启动就用它；是卸载器 / 更新器之类就整个跳过，
                    // 不要再去 InstallLocation 里乱翻（会把 Office 的 appvcleaner、OneDrive 的组件翻出来）
                    return IsUsableExe(raw) ? Path.GetFullPath(raw) : null;
                }
                try
                {
                    if (File.Exists(raw))
                    {
                        var dir = Path.GetDirectoryName(raw);
                        if (!string.IsNullOrEmpty(dir)) iconDirs.Add(dir);
                    }
                }
                catch { }
            }

            var installDir = CleanDir(installLocation);
            if (installDir != null) iconDirs.Insert(0, installDir);

            foreach (var dir in iconDirs)
            {
                var exe = FindExeInDir(dir, displayName);
                if (exe != null) return exe;
            }
            return null;
        }

        private static IEnumerable<string> IconCandidates(string? displayIcon)
        {
            if (string.IsNullOrWhiteSpace(displayIcon)) yield break;
            var raw = displayIcon.Trim();

            // "C:\...\app.exe,0" / "C:\...\app.ico,-101"
            int comma = raw.LastIndexOf(',');
            if (comma > 2 && raw.Substring(comma + 1).Trim().TrimStart('-').All(char.IsDigit))
                raw = raw.Substring(0, comma).Trim();

            raw = raw.Trim('"').Trim();
            if (raw.Length == 0) yield break;
            try { raw = Environment.ExpandEnvironmentVariables(raw); } catch { }
            yield return raw;
        }

        private static string? CleanDir(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return null;
            try
            {
                var d = Environment.ExpandEnvironmentVariables(dir.Trim().Trim('"').Trim());
                return Directory.Exists(d) ? d : null;
            }
            catch { return null; }
        }

        private static string? FindExeInDir(string dir, string displayName)
        {
            try
            {
                if (!Directory.Exists(dir)) return null;

                var candidates = new List<(string path, int score, int nameLen)>();
                var nameNorm = NormalizeName(displayName);
                var dirNorm = NormalizeName(Path.GetFileName(dir.TrimEnd('\\')));

                foreach (var file in Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                {
                    if (!IsUsableExe(file)) continue;
                    var stem = Path.GetFileNameWithoutExtension(file);
                    var stemNorm = NormalizeName(stem);
                    int score = 0;
                    if (nameNorm.Length > 0 && (nameNorm.Contains(stemNorm) || stemNorm.Contains(nameNorm))) score += 4;
                    if (dirNorm.Length > 0 && (dirNorm.Contains(stemNorm) || stemNorm.Contains(dirNorm))) score += 2;
                    candidates.Add((Path.GetFullPath(file), score, stem.Length));
                }

                if (candidates.Count == 0) return null;
                return candidates
                    .OrderByDescending(c => c.score)
                    .ThenBy(c => c.nameLen)
                    .ThenBy(c => c.path, StringComparer.OrdinalIgnoreCase)
                    .First().path;
            }
            catch { return null; }
        }

        // ==================================================================
        // 过滤与归一化
        // ==================================================================

        private static bool IsNoiseAppName(string name)
        {
            var lower = name.ToLowerInvariant();
            if (lower.StartsWith("update for") || lower.StartsWith("security update") ||
                lower.StartsWith("hotfix for")) return true;
            if (lower.Contains("desktop runtime") || lower.Contains("asp.net core") ||
                lower.Contains(".net runtime") || lower.Contains("targeting pack") ||
                lower.Contains("hosting bundle")) return true;
            foreach (var word in NoiseAppNameWords)
                if (lower.Contains(word)) return true;
            return false;
        }

        private static bool IsNoiseExePath(string path)
        {
            try
            {
                var lower = Path.GetFullPath(path).ToLowerInvariant();
                if (lower.Contains("\\windows\\installer\\") || lower.Contains("\\$patchcache$\\") ||
                    lower.Contains("\\package cache\\")) return true;
                if (lower.StartsWith(WindowsDir.ToLowerInvariant()) &&
                    (lower.Contains("\\system32\\") || lower.Contains("\\syswow64\\"))) return true;
                return IsNoiseExeName(Path.GetFileNameWithoutExtension(lower));
            }
            catch { return true; }
        }

        private static bool IsUsableExe(string path)
        {
            try
            {
                if (!Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return false;
                if (!File.Exists(path)) return false;
                return !IsNoiseExePath(path);
            }
            catch { return false; }
        }

        private static bool IsNoiseExeName(string stem)
        {
            var s = stem.ToLowerInvariant();
            foreach (var word in NoiseExeWords)
                if (s.Contains(word)) return true;
            return false;
        }

        private static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            var s = name.Trim();
            s = TrailingVersion.Replace(s, string.Empty);
            s = TrailingArch.Replace(s, string.Empty);
            return NameNoise.Replace(s, string.Empty).ToLowerInvariant();
        }

        private static string? ReadStr(RegistryKey key, string name)
        {
            try { return key.GetValue(name) as string; } catch { return null; }
        }

        private static int ReadInt(RegistryKey key, string name)
        {
            try
            {
                var v = key.GetValue(name);
                if (v == null) return 0;
                return Convert.ToInt32(v, CultureInfo.InvariantCulture);
            }
            catch { return 0; }
        }
    }
}
