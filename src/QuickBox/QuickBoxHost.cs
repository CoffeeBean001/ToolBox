// 快捷收纳盒（原 QuickBox）的宿主：把 WPF 界面挂进 VbeComplete 的 WinForms 主循环。
//
// · 原 QuickBox 的全局热键仍然是自己注册的 Ctrl+X；独立进程、独立托盘、独立开机自启
//   合并后统一由这里接管：
//     - 热键在隐藏的 WinForms 消息窗口上注册（无需先创建 WPF 窗口，启动即可用）；
//     - 不单独占用托盘：收纳盒只由 Ctrl+X 唤出，托盘仍是 VbeComplete 自己的那一枚；
//     - 开机自启共用 VbeComplete 自己的 AutoStart；
//     - WPF 窗口按需创建，隐藏后照旧回收工作集。
// · 数据目录沿用 %AppData%\QuickBox（data.json / data\icons），老用户数据直接可见。

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using QuickBox.Models;
using QuickBox.Services;

namespace VbeComplete
{
    internal sealed class QuickBoxHost : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HotkeyId = 0x5142;
        private const uint MOD_CONTROL = 0x0002;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_X = 0x58;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        /// <summary>设置窗口里的「退出程序」回调，由 VbeComplete.App 注入。</summary>
        internal static Action ExitRequested { get; set; }

        /// <summary>收纳盒显示之前先收掉 VbeComplete 自己的候选窗（由 App 注入）。</summary>
        internal Action BeforeToggle { get; set; }

        private System.Windows.Application _wpf;
        private HotkeyWindow _hotkeyWin;
        private QuickBox.MainWindow _window;
        private System.Windows.Threading.Dispatcher _windowDispatcher;
        private IntPtr _windowHwnd;       // 收纳盒主窗口句柄（钩子线程只读它，别碰 WPF 对象）
        private volatile bool _windowShown;
        private bool _hotkeyRegistered;
        private bool _disposed;

        public bool HotkeyFailed => !_hotkeyRegistered;

        /// <summary>必须在 UI 线程、WinForms Application.Run 之前调用一次。</summary>
        public void Initialize()
        {
            AppPaths.MigrateLegacyData();
            AppPaths.EnsureDirs();
            CleanupLegacyAutoStart();

            // 这里只建 WPF Application 与主题资源，不进入 WPF 自己的 Run 循环：
            // WinForms 的 Application.Run 会泵同一线程的消息，WPF Dispatcher 照常工作。
            _wpf = new System.Windows.Application
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown,
            };
            // 必须逐个并进 Application.Resources（不能包一层带 Source 的字典再加载）：
            // Controls.xaml 里的 {StaticResource TextBrush} 等要沿父级字典找到 Colors.xaml，
            // 包一层的话加载时父级还没挂上，StaticResource 解析成 UnsetValue，控件一画就抛。
            _wpf.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/VbeComplete;component/QuickBox/Themes/Colors.xaml", UriKind.Absolute)
            });
            _wpf.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/VbeComplete;component/QuickBox/Themes/Controls.xaml", UriKind.Absolute)
            });
            _wpf.DispatcherUnhandledException += (s, e) =>
            {
                AppPaths.Log("未处理异常: " + e.Exception);
                e.Handled = true;
            };

            _hotkeyWin = new HotkeyWindow(this);
            _hotkeyWin.CreateHandle(new System.Windows.Forms.CreateParams
            {
                Caption = "VbeComplete.QuickBox.Hotkey"
            });
            _hotkeyRegistered = RegisterHotKey(_hotkeyWin.Handle, HotkeyId, MOD_CONTROL | MOD_NOREPEAT, VK_X);
            if (!_hotkeyRegistered)
            {
                int err = Marshal.GetLastWin32Error();
                AppPaths.Log("Ctrl+X 热键注册失败，Win32 错误码: " + err);
            }
        }

        /// <summary>唤出 / 收起收纳盒（Ctrl+X 用）。</summary>
        public void Toggle()
        {
            if (_disposed) return;
            try { BeforeToggle?.Invoke(); } catch { }
            try
            {
                EnsureWindow();
                if (_window.IsVisible)
                {
                    // 窗口已开着但不在前台（被别的程序盖住了）：Ctrl+X 把它提回来，而不是收起
                    if (_window.IsActive) _window.HideToBackground();
                    else _window.BringToFront();
                }
                else
                {
                    _window.ShowFromBackground();
                    RememberWindowHandle();
                    if (HotkeyFailed) _window.ShowHotkeyFailedHint();
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("打开收纳盒失败: " + ex);
            }
        }

        /// <summary>主界面改过收纳数据后，让已经建好的收纳盒窗口重读；还没建则等下次唤出自然读新的。</summary>
        public void ReloadData()
        {
            if (_disposed) return;
            try { _window?.ReloadFromStore(); }
            catch (Exception ex) { AppPaths.Log("刷新收纳盒失败: " + ex.Message); }
        }

        /// <summary>只显示（不切换）。</summary>
        public void Show()
        {
            if (_disposed) return;
            try { BeforeToggle?.Invoke(); } catch { }
            try
            {
                EnsureWindow();
                _window.ShowFromBackground();
                RememberWindowHandle();
                if (HotkeyFailed) _window.ShowHotkeyFailedHint();
            }
            catch (Exception ex)
            {
                AppPaths.Log("显示收纳盒失败: " + ex);
            }
        }

        /// <summary>
        /// 记下主窗口的 Win32 句柄 / Dispatcher（UI 线程调用）。
        /// 钩子线程靠句柄判断「Esc 是不是按在收纳盒主窗口上」；句柄不能在那里现取，
        /// 跨线程碰 WPF 对象（WindowInteropHelper 等）会抛。
        /// </summary>
        private void RememberWindowHandle()
        {
            try
            {
                if (_window == null) return;
                _windowDispatcher = _window.Dispatcher;
                _windowHwnd = new System.Windows.Interop.WindowInteropHelper(_window).Handle;
            }
            catch { }
        }

        /// <summary>
        /// 钩子线程调用（不碰任何 WPF 对象，只读 IntPtr + 纯 Win32）：
        /// 主窗口正显示且在前台、按的是裸 Esc ⇒ 转回 UI 线程执行「返回主界面 / 隐藏」。
        ///
        /// 为什么要在钩子里兜这一下：合并进 VbeComplete 后窗口跑在 WinForms 的消息循环上，
        /// 中文输入法或消息泵会把发往 WPF 窗口的 Esc keydown 吃掉（WndProc 只收得到 keyup），
        /// WPF 的 PreviewKeyDown 一次都不会触发；只有走系统级钩子才不依赖它。
        /// 弹窗（新建分组 / 重命名等）是独立的前台窗口，句柄对不上，不会误吞它们的 Esc。
        /// </summary>
        internal bool HandleEscapeFromHook()
        {
            if (_disposed || !_windowShown) return false;
            IntPtr hwnd = _windowHwnd;
            if (hwnd == IntPtr.Zero) return false;
            if (GetForegroundWindow() != hwnd) return false;
            var disp = _windowDispatcher;
            if (disp == null) return false;
            try
            {
                disp.BeginInvoke(new Action(() =>
                {
                    try { _window?.HandleEscape(); } catch { }
                }));
                return true;
            }
            catch { return false; }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        private void EnsureWindow()
        {
            if (_window != null) return;
            var data = Store.Load();
            _window = new QuickBox.MainWindow(data, HotkeyFailed);
            // 窗口一隐藏就置 false；主窗口是否可见以 WPF 的 IsVisible 为准（UI 线程写）。
            _window.IsVisibleChanged += (_, _) =>
            {
                try { _windowShown = _window != null && _window.IsVisible; } catch { }
            };
        }

        /// <summary>旧版独立 QuickBox 写进注册表的 "QuickBox" 自启项清掉，免得开机启动两份。</summary>
        private static void CleanupLegacyAutoStart()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    var value = key.GetValue("QuickBox") as string;
                    if (string.IsNullOrWhiteSpace(value)) return;
                    if (value.IndexOf("QuickBox.exe", StringComparison.OrdinalIgnoreCase) >= 0)
                        key.DeleteValue("QuickBox", false);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_hotkeyWindowHandleValid())
                    UnregisterHotKey(_hotkeyWin.Handle, HotkeyId);
            }
            catch { }
            try
            {
                if (_window != null)
                {
                    _window.AllowExit();
                    _window.Close();
                }
            }
            catch { }
            try { _hotkeyWin?.DestroyHandle(); } catch { }
            _windowShown = false;
            _windowHwnd = IntPtr.Zero;
            _windowDispatcher = null;
            _window = null;
            _hotkeyWin = null;
            _wpf = null;
        }

        private bool _hotkeyWindowHandleValid()
        {
            return _hotkeyWin != null && _hotkeyWin.Handle != IntPtr.Zero;
        }

        private sealed class HotkeyWindow : System.Windows.Forms.NativeWindow
        {
            private readonly QuickBoxHost _host;

            public HotkeyWindow(QuickBoxHost host) { _host = host; }

            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
                {
                    _host.Toggle();
                    return;
                }
                base.WndProc(ref m);
            }
        }
    }
}
