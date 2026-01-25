using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace VirtualKeyboard;

public class App : Application
{
    private const string UniqueAppId = "VirtualKeyboard_SingleInstance_5E8D7C6B-4A3F-2E1D-0C9B-8A7F6E5D4C3B";

    // 全局互斥体（确保单实例，GUID 建议替换为自己的唯一值）
    private static Mutex _appMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 1. 检查单实例
        bool isNewInstance;
        _appMutex = new Mutex(true, UniqueAppId, out isNewInstance);

        if (!isNewInstance)
        {
            // 激活已有实例窗口
            ActivateExistingInstance();
            Current.Shutdown();
            return;
        }

        // 2. 设置退出模式：仅手动调用 Shutdown() 才退出程序
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // 3. 启动主窗口
        base.OnStartup(e);
        var mainWindow = new MainWindow();
        mainWindow.Show();
    }

    /// <summary>
    ///     激活已运行的程序窗口（纯WPF+P/Invoke实现，无Windows Form依赖）
    /// </summary>
    private void ActivateExistingInstance()
    {
        var currentProcess = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(currentProcess.ProcessName))
            if (process.Id != currentProcess.Id && process.MainWindowHandle != IntPtr.Zero)
            {
                // 调用Windows API显示并激活窗口
                User32.ShowWindow(process.MainWindowHandle, User32.SW_RESTORE);
                User32.SetForegroundWindow(process.MainWindowHandle);
                break;
            }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 释放互斥体
        _appMutex?.ReleaseMutex();
        _appMutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    ///     Windows API 导入（窗口激活）
    /// </summary>
    private static class User32
    {
        public const int SW_RESTORE = 9;

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr hWnd);
    }
}