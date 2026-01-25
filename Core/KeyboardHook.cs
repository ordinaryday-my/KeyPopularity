using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace Core;

/// <summary>
/// .NET 8+ Windows低级键盘钩子实现（修正版）
/// </summary>
public class KeyboardHook : IDisposable
{
    #region Win32 API 声明（P/Invoke）

    // 钩子类型：低级键盘钩子
    private const int WH_KEYBOARD_LL = 13;

    // 键盘消息类型
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;

    // 钩子回调委托（必须保持引用，防止GC回收）
    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    // 用于同步的锁对象
    private readonly object _lockObj = new object();

    // 钩子回调委托（保持引用防止GC）
    private LowLevelKeyboardProc _hookProc;

    // 钩子句柄
    private IntPtr _hookId = IntPtr.Zero;

    // 是否已释放资源
    private bool _disposed = false;

    // 设置钩子
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    // 卸载钩子
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    // 调用下一个钩子
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    // 获取当前模块句柄
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    // 键盘事件结构体
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode; // 虚拟按键码
        public uint scanCode; // 扫描码
        public uint flags; // 标志位
        public uint time; // 时间戳
        public IntPtr dwExtraInfo; // 额外信息
    }

    #endregion

    #region 公共事件

    /// <summary>
    /// 键盘按键按下事件（注意：事件在非UI线程触发）
    /// </summary>
    public event EventHandler<KeyEventArgs> KeyDown;

    /// <summary>
    /// 键盘按键释放事件（注意：事件在非UI线程触发）
    /// </summary>
    public event EventHandler<KeyEventArgs> KeyUp;

    #endregion

    /// <summary>
    /// 初始化并安装键盘钩子
    /// </summary>
    public KeyboardHook()
    {
        // 保持委托引用，防止GC回收导致钩子失效
        _hookProc = HookCallback;
        InstallHook();
    }

    /// <summary>
    /// 安装钩子（线程安全）
    /// </summary>
    private void InstallHook()
    {
        lock (_lockObj)
        {
            if (_hookId != IntPtr.Zero)
                return; // 防止重复安装

            // 获取当前模块句柄（符合微软文档规范）
            IntPtr hModule = GetModuleHandle(null);
            if (hModule == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "获取模块句柄失败");
            }

            // 安装全局低级键盘钩子
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hModule, 0);

            // 检查钩子是否安装成功
            if (_hookId == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "安装键盘钩子失败");
            }
        }
    }

    /// <summary>
    /// 钩子回调函数（处理键盘事件）
    /// </summary>
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        bool suppressKeyPress = false;

        try
        {
            if (nCode >= 0 && lParam != IntPtr.Zero)
            {
                // 解析键盘事件结构体
                KBDLLHOOKSTRUCT hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                VirtualKeyCode key = (VirtualKeyCode)hookStruct.vkCode;

                // 判断事件类型
                bool isSystemKey = wParam == (IntPtr)WM_SYSKEYDOWN || wParam == (IntPtr)WM_SYSKEYUP;
                bool isKeyDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;

                // 构造事件参数
                var args = new KeyEventArgs(key, hookStruct.scanCode, isSystemKey, isKeyDown);

                // 触发事件（线程安全）
                if (isKeyDown)
                {
                    KeyDown?.Invoke(this, args);
                }
                else
                {
                    KeyUp?.Invoke(this, args);
                }

                // 是否屏蔽按键
                suppressKeyPress = args.SuppressKeyPress;
            }
        }
        catch
        {
            // 回调函数中不抛出异常，避免中断钩子链
        }

        // 屏蔽按键则返回1，否则调用下一个钩子
        return suppressKeyPress ? (IntPtr)1 : CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    #region IDisposable 规范实现

    /// <summary>
    /// 释放资源（手动调用）
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// 释放资源（核心方法）
    /// </summary>
    /// <param name="disposing">true=手动释放（托管+非托管），false=GC回收（仅非托管）</param>
    protected virtual void Dispose(bool disposing)
    {
        lock (_lockObj)
        {
            if (_disposed)
                return;

            // 卸载钩子（非托管资源）
            if (_hookId != IntPtr.Zero)
            {
                if (!UnhookWindowsHookEx(_hookId))
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "卸载键盘钩子失败");
                }

                _hookId = IntPtr.Zero;
            }

            // 释放托管资源（仅在手动调用时处理）
            if (disposing)
            {
                // 移除所有事件订阅，防止内存泄漏
                KeyDown = null;
                KeyUp = null;
                _hookProc = null;
            }

            _disposed = true;
        }
    }

    /// <summary>
    /// 析构函数（仅处理非托管资源）
    /// </summary>
    ~KeyboardHook()
    {
        Dispose(false);
    }

    #endregion

    #region 修正后的枚举和事件参数

    /// <summary>
    /// Windows虚拟按键码枚举（避免与系统Keys冲突）
    /// </summary>
    public enum VirtualKeyCode : uint
    {
        // 保留你原有的枚举值，仅修改枚举名
        LShiftKey = 0xA0,
        RShiftKey = 0xA1,
        LControlKey = 0xA2,
        RControlKey = 0xA3,
        LMenu = 0xA4,
        RMenu = 0xA5,
        LWin = 0x5B,
        RWin = 0x5C,
        Apps = 0x5D,
        A = 0x41,
        B = 0x42,
        C = 0x43,
        D = 0x44,
        E = 0x45,
        F = 0x46,
        G = 0x47,
        H = 0x48,
        I = 0x49,
        J = 0x4A,
        K = 0x4B,
        L = 0x4C,
        M = 0x4D,
        N = 0x4E,
        O = 0x4F,
        P = 0x50,
        Q = 0x51,
        R = 0x52,
        S = 0x53,
        T = 0x54,
        U = 0x55,
        V = 0x56,
        W = 0x57,
        X = 0x58,
        Y = 0x59,
        Z = 0x5A,
        D0 = 0x30,
        D1 = 0x31,
        D2 = 0x32,
        D3 = 0x33,
        D4 = 0x34,
        D5 = 0x35,
        D6 = 0x36,
        D7 = 0x37,
        D8 = 0x38,
        D9 = 0x39,
        NumPad0 = 0x60,
        NumPad1 = 0x61,
        NumPad2 = 0x62,
        NumPad3 = 0x63,
        NumPad4 = 0x64,
        NumPad5 = 0x65,
        NumPad6 = 0x66,
        NumPad7 = 0x67,
        NumPad8 = 0x68,
        NumPad9 = 0x69,
        Multiply = 0x6A,
        Add = 0x6B,
        Subtract = 0x6D,
        Decimal = 0x6E,
        Divide = 0x6F,
        NumpadEnter = 0x9C,
        NumLock = 0x90,
        F1 = 0x70,
        F2 = 0x71,
        F3 = 0x72,
        F4 = 0x73,
        F5 = 0x74,
        F6 = 0x75,
        F7 = 0x76,
        F8 = 0x77,
        F9 = 0x78,
        F10 = 0x79,
        F11 = 0x7A,
        F12 = 0x7B,
        F13 = 0x7C,
        F14 = 0x7D,
        F15 = 0x7E,
        F16 = 0x7F,
        F17 = 0x80,
        F18 = 0x81,
        F19 = 0x82,
        F20 = 0x83,
        F21 = 0x84,
        F22 = 0x85,
        F23 = 0x86,
        F24 = 0x87,
        Left = 0x25,
        Up = 0x26,
        Right = 0x27,
        Down = 0x28,
        Home = 0x24,
        End = 0x23,
        PageUp = 0x21,
        PageDown = 0x22,
        Insert = 0x2D,
        Delete = 0x2E,
        Escape = 0x1B,
        Tab = 0x09,
        Enter = 0x0D,
        Space = 0x20,
        Backspace = 0x08,
        CapsLock = 0x14,
        Shift = 0x10,
        Control = 0x11,
        Alt = 0x12,
        PrintScreen = 0x2C,
        ScrollLock = 0x91,
        Pause = 0x13,
        Minus = 0xBD,
        Equals = 0xBB,
        LeftBracket = 0xDB,
        RightBracket = 0xDD,
        Backslash = 0xDC,
        Semicolon = 0xBA,
        Apostrophe = 0xDE,
        Grave = 0xC0,
        Comma = 0xBC,
        Period = 0xBE,
        Slash = 0xBF,
        VolumeDown = 0xAE,
        VolumeUp = 0xAF,
        VolumeMute = 0xAD,
        MediaPlayPause = 0xB3,
        MediaStop = 0xB2,
        MediaPreviousTrack = 0xB1,
        MediaNextTrack = 0xB0
    }

    /// <summary>
    /// 键盘事件参数类
    /// </summary>
    public class KeyEventArgs : EventArgs
    {
        public VirtualKeyCode Key { get; }
        public uint ScanCode { get; }
        public bool IsSystemKey { get; }
        public bool IsKeyDown { get; }
        public bool IsKeyUp => !IsKeyDown;
        public bool Handled { get; set; } = false;
        public bool SuppressKeyPress { get; set; } = false;

        public KeyEventArgs(VirtualKeyCode key, uint scanCode, bool isSystemKey, bool isKeyDown)
        {
            Key = key;
            ScanCode = scanCode;
            IsSystemKey = isSystemKey;
            IsKeyDown = isKeyDown;
        }

        public KeyEventArgs(VirtualKeyCode key) : this(key, 0, false, true)
        {
        }
    }

    #endregion
}