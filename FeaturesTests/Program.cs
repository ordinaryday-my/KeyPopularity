using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Core; // 你的KeyboardHook命名空间

namespace KeyboardHookFixedDemo
{
    class Program
    {
        // 用于标记是否退出程序
        private static bool _exitRequested = false;

        static void Main(string[] args)
        {
            try
            {
                // 使用using确保资源释放
                using (var keyboardHook = new KeyboardHook())
                {
                    // 订阅按键事件（添加豁免逻辑）
                    keyboardHook.KeyDown += (sender, e) =>
                    {
                        Console.WriteLine($"[按下] 虚拟键码：{e.Key} | 是否系统键：{e.IsSystemKey}");

                        // 核心修复：ESC键豁免（不屏蔽，让控制台能接收）
                        if (e.Key == KeyboardHook.VirtualKeyCode.Escape)
                        {
                            _exitRequested = true; // 标记退出
                            return; // 不屏蔽ESC键
                        }

                        // 示例：屏蔽A键（其他键正常屏蔽逻辑）
                        if (e.Key == KeyboardHook.VirtualKeyCode.A)
                        {
                            e.SuppressKeyPress = true;
                            Console.WriteLine("A键已被屏蔽");
                        }
                    };

                    keyboardHook.KeyUp += (sender, e) =>
                    {
                        Console.WriteLine($"[释放] 虚拟键码：{e.Key}");
                    };

                    Console.WriteLine("键盘钩子已启动，按ESC键退出...");

                    // 修复：改用Windows消息循环替代Console.ReadKey()
                    // 确保钩子能处理消息，同时响应退出信号
                    var msg = new MSG();
                    while (!_exitRequested)
                    {
                        // 处理Windows消息（钩子依赖这个），超时100ms检查退出标记
                        if (PeekMessage(out msg, IntPtr.Zero, 0, 0, 1))
                        {
                            TranslateMessage(ref msg);
                            DispatchMessage(ref msg);
                        }
                        else
                        {
                            // 短暂休眠，避免CPU占用过高
                            System.Threading.Thread.Sleep(10);
                        }
                    }
                }

                Console.WriteLine("键盘钩子已释放，程序退出");
            }
            catch (Win32Exception ex)
            {
                Console.WriteLine($"程序异常：{ex.Message}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"未知错误：{ex.Message}");
            }

            // 让用户看到退出提示
            Console.WriteLine("按任意键关闭窗口...");
            Console.ReadKey();
        }

        #region 新增Win32 API（用于消息循环）
        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public System.Drawing.Point pt;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgMin, uint wMsgMax, uint wRemoveMsg);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref MSG lpMsg);
        #endregion
    }
}