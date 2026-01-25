using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Core;

/// <summary>
///     .NET 8+ Windows低级键盘钩子实现（修正版）
/// </summary>
public class KeyboardHook : IDisposable
{
    #region 完整的Windows虚拟按键码枚举

    /// <summary>
    ///     Windows虚拟按键码枚举（完整版，完全匹配用户调用的命名）
    ///     参考：https://learn.microsoft.com/en-us/windows/win32/inputdev/virtual-key-codes
    /// </summary>
    public enum VirtualKeyCode : uint
    {
        // 基础控制键（仅保留代码用到的）
        BACK = 0x08, // Backspace
        TAB = 0x09, // Tab
        RETURN = 0x0D, // Enter/Return（核心键，统一用RETURN，代码里映射Enter）
        SHIFT = 0x10, // Shift
        CONTROL = 0x11, // Ctrl
        MENU = 0x12, // Alt
        PAUSE = 0x13, // Pause
        CAPITAL = 0x14, // Caps Lock
        ESCAPE = 0x1B, // Esc
        SPACE = 0x20, // Space
        PRIOR = 0x21, // Page Up
        NEXT = 0x22, // Page Down
        END = 0x23, // End
        HOME = 0x24, // Home
        LEFT = 0x25, // ←
        UP = 0x26, // ↑
        RIGHT = 0x27, // →
        DOWN = 0x28, // ↓
        INSERT = 0x2D, // Insert
        DELETE = 0x2E, // Delete

        // 数字键 (0-9)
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

        // 字母键 (A-Z)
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

        // 系统键
        LWIN = 0x5B, // 左Win
        RWIN = 0x5C, // 右Win（代码未用，但保留核心）
        APPS = 0x5D, // 菜单键

        // 功能键 (F1-F12)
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

        // 数字小键盘（代码未用，删除）

        // 扩展键（仅保留代码用到的左右区分键）
        LSHIFT = 0xA0, // 左Shift
        RSHIFT = 0xA1, // 右Shift
        LCONTROL = 0xA2, // 左Ctrl
        RCONTROL = 0xA3, // 右Ctrl
        LMENU = 0xA4, // 左Alt
        RMENU = 0xA5, // 右Alt

        // 符号键（仅保留代码用到的）
        OEM_1 = 0xBA, // ;:
        OEM_PLUS = 0xBB, // +=
        OEM_COMMA = 0xBC, // ,<
        OEM_MINUS = 0xBD, // -_
        OEM_PERIOD = 0xBE, // .>
        OEM_2 = 0xBF, // /?
        OEM_3 = 0xC0, // `~
        OEM_4 = 0xDB, // [{
        OEM_6 = 0xDD, // ]}
        OEM_7 = 0xDE, // '"
        Backslash = 0xDC, // \|

        // 仅保留你代码中实际调用的别名（无其他冗余）
        Backspace = BACK,
        Tab = TAB,
        Enter = RETURN, // 仅保留这个映射，匹配你代码里的Enter调用
        Escape = ESCAPE,
        Space = SPACE,
        PageUp = PRIOR,
        PageDown = NEXT,
        End = END,
        Home = HOME,
        Left = LEFT,
        Up = UP,
        Right = RIGHT,
        Down = DOWN,
        Insert = INSERT,
        Delete = DELETE,
        CapsLock = CAPITAL,
        LShiftKey = LSHIFT,
        RShiftKey = RSHIFT,
        LControlKey = LCONTROL,
        RControlKey = RCONTROL,
        LMenu = LMENU,
        RMenu = RMENU,
        Grave = OEM_3,
        Minus = OEM_MINUS,
        Equals = OEM_PLUS,
        LeftBracket = OEM_4,
        RightBracket = OEM_6,
        Semicolon = OEM_1,
        Apostrophe = OEM_7,
        Comma = OEM_COMMA,
        Period = OEM_PERIOD,
        Slash = OEM_2,
        OemQuestion = OEM_2,
        LWin = LWIN,
        Apps = APPS
    }

    #endregion

    /// <summary>
    ///     初始化并安装键盘钩子
    /// </summary>
    public KeyboardHook()
    {
        // 保持委托引用，防止GC回收导致钩子失效
        _hookProc = HookCallback;
        InstallHook();
    }

    /// <summary>
    ///     安装钩子（线程安全）
    /// </summary>
    private void InstallHook()
    {
        lock (_lockObj)
        {
            if (_hookId != IntPtr.Zero)
                return; // 防止重复安装

            // 获取当前模块句柄（符合微软文档规范）
            var hModule = GetModuleHandle(null);
            if (hModule == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "获取模块句柄失败");

            // 安装全局低级键盘钩子
            _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hModule, 0);

            // 检查钩子是否安装成功
            if (_hookId == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "安装键盘钩子失败");
        }
    }

    /// <summary>
    ///     钩子回调函数（处理键盘事件）
    /// </summary>
    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var suppressKeyPress = false;

        try
        {
            if (nCode >= 0 && lParam != IntPtr.Zero)
            {
                // 解析键盘事件结构体
                var hookStruct = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                var key = (VirtualKeyCode)hookStruct.vkCode;

                // 判断事件类型
                var isSystemKey = wParam == WM_SYSKEYDOWN || wParam == WM_SYSKEYUP;
                var isKeyDown = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;

                // 构造事件参数
                var args = new KeyEventArgs(key, hookStruct.scanCode, isSystemKey, isKeyDown);

                // 触发事件（线程安全）
                if (isKeyDown)
                    KeyDown?.Invoke(this, args);
                else
                    KeyUp?.Invoke(this, args);

                // 是否屏蔽按键
                suppressKeyPress = args.SuppressKeyPress;
            }
        }
        catch
        {
            // 回调函数中不抛出异常，避免中断钩子链
        }

        // 屏蔽按键则返回1，否则调用下一个钩子
        return suppressKeyPress ? 1 : CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    #region 键盘事件参数类

    /// <summary>
    ///     键盘事件参数类
    /// </summary>
    public class KeyEventArgs : EventArgs
    {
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

        public VirtualKeyCode Key { get; }
        public uint ScanCode { get; }
        public bool IsSystemKey { get; }
        public bool IsKeyDown { get; }
        public bool IsKeyUp => !IsKeyDown;
        public bool Handled { get; set; } = false;
        public bool SuppressKeyPress { get; set; } = false;
    }

    #endregion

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
    private readonly object _lockObj = new();

    // 钩子回调委托（保持引用防止GC）
    private LowLevelKeyboardProc _hookProc;

    // 钩子句柄
    private IntPtr _hookId = IntPtr.Zero;

    // 是否已释放资源
    private bool _disposed;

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
    ///     键盘按键按下事件（注意：事件在非UI线程触发）
    /// </summary>
    public event EventHandler<KeyEventArgs> KeyDown;

    /// <summary>
    ///     键盘按键释放事件（注意：事件在非UI线程触发）
    /// </summary>
    public event EventHandler<KeyEventArgs> KeyUp;

    #endregion

    #region IDisposable 规范实现

    /// <summary>
    ///     释放资源（手动调用）
    /// </summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>
    ///     释放资源（核心方法）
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
                if (!UnhookWindowsHookEx(_hookId)) throw new Win32Exception(Marshal.GetLastWin32Error(), "卸载键盘钩子失败");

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
    ///     析构函数（仅处理非托管资源）
    /// </summary>
    ~KeyboardHook()
    {
        Dispose(false);
    }

    #endregion
}