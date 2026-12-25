using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Input;

namespace DailyNote
{
    public partial class App : Application
    {
        private static Mutex singleInstanceMutex;
        private const string MutexName = @"Local\DailyNoteWPF_SingleInstance_9F3C2A_TEST";
        private const string WindowTitle = "每日速记";

        protected override void OnStartup(StartupEventArgs e)
        {
            // ---- 单实例检测 ----
            bool createdNew;
            singleInstanceMutex = new Mutex(false, MutexName, out createdNew);
            bool ownsMutex = false;
            try { ownsMutex = singleInstanceMutex.WaitOne(0, false); } catch { }
            if (!ownsMutex)
            {
                // 已有实例在运行：激活它的窗口后，直接退出本进程。
                // 注意此处不能调用 Shutdown()（WPF 尚未初始化完成会崩溃）。
                ActivateExistingWindow();
                Environment.Exit(0);
                return;
            }

            base.OnStartup(e);

            // 全局消除键盘焦点虚线框（黑色虚线）。用类级处理器统一命中所有控件，
            // 之后新增的按钮/文本框/列表项也会自动生效，无需逐个设置 FocusVisualStyle。
            EventManager.RegisterClassHandler(
                typeof(UIElement),
                UIElement.GotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(OnGotKeyboardFocus),
                true);

            // 崩溃日志兜底：未捕获异常写入数据目录的 crash.log，便于定位闪退原因。
            DispatcherUnhandledException += (s, ex) =>
            {
                try { LogCrash(ex.Exception.ToString()); } catch { }
                ex.Handled = false;
            };
            AppDomain.CurrentDomain.UnhandledException += (s, ex) =>
            {
                try { LogCrash(ex.ExceptionObject == null ? "unknown" : ex.ExceptionObject.ToString()); } catch { }
            };

            var main = new MainWindow();
            MainWindow = main;
            main.Show();
        }

        /// <summary>任何控件获得键盘焦点时清掉默认焦点虚线（黑色虚线框）。</summary>
        private static void OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var fe = e.NewFocus as FrameworkElement;
            if (fe != null) fe.FocusVisualStyle = null;
        }

        private static void LogCrash(string detail)
        {
            string dir = Store.GetDataFolder(Store.Load());
            string path = System.IO.Path.Combine(dir, "crash.log");
            string text = "===== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " =====\n"
                          + detail + "\n\n";
            System.IO.File.AppendAllText(path, text, new System.Text.UTF8Encoding(false));
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (singleInstanceMutex != null)
            {
                try { singleInstanceMutex.ReleaseMutex(); } catch { }
                singleInstanceMutex.Dispose();
                singleInstanceMutex = null;
            }
            base.OnExit(e);
        }

        private static void ActivateExistingWindow()
        {
            try
            {
                IntPtr hwnd = FindWindow(null, WindowTitle);
                if (hwnd == IntPtr.Zero) return;
                // 通知已有实例自己恢复显示（可能隐藏在托盘里）
                PostMessage(hwnd, 0x0400 + 120, IntPtr.Zero, IntPtr.Zero);
                if (IsIconic(hwnd)) ShowWindow(hwnd, 9); // SW_RESTORE
                SetForegroundWindow(hwnd);
                BringWindowToTop(hwnd);
                ShowWindow(hwnd, 5); // SW_SHOW
            }
            catch { }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool BringWindowToTop(IntPtr hWnd);
    }
}
