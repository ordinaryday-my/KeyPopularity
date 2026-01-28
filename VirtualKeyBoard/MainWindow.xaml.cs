using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Interop;
using Core;
using VirtualKeyBoard;
using System.IO;

namespace VirtualKeyboard;

// ReSharper disable once ClassWithVirtualMembersNeverInherited.Global
public partial class MainWindow : INotifyPropertyChanged
{
    // 常量定义
    private const int WmUser = 0x400;
    private const int WmLButtonDblClick = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private readonly Lock _saveLock = new(); // 保存锁（防止并发写入）
    private readonly WindowInteropHelper? _windowHelper; // 窗口句柄助手
    private Dictionary<string, KeyboardHook.VirtualKeyCode> _buttonToVirtualKeyMap = [];

    private bool _isTrayIconAdded; // 标记托盘是否已添加

    // 键盘钩子实例
    private KeyboardHook _keyboardHook = new();

    // 存储所有按键的映射（虚拟键码 → MKeyInfo）
    private readonly Dictionary<KeyboardHook.VirtualKeyCode, MKeyInfo> _keyMap = [];
    private CancellationTokenSource? _saveCts; // 取消令牌（用于终止循环）

    private Task? _saveDataTask;
    private ulong _totalPressCount;
    private NotifyIconData _trayIconData; // 托盘图标数据结构

    // 托盘相关P/Invoke变量
    private IntPtr _trayIconHandle; // 托盘图标句柄
    
    // 新增：存储托盘Icon实例（避免句柄失效，.NET 7无CloneHandle）
    private System.Drawing.Icon? _trayIconInstance;

    public MainWindow()
    {
        try
        {
            InitializeComponent();

            // 1. 优先初始化 windowHelper（逻辑更清晰，避免后续引用时未初始化）
            _windowHelper = new WindowInteropHelper(this);

            // 2. 原有业务逻辑（保留）
            InitKeyMap();
            InitButtonsNameToDictEntryDict();
            BindKeyControls();
            LoadSavedData();
            BindButtonsColor();
            InitKeysTable();
            InitKeyboardHook();

            // 3. 统一绑定一次性 Loaded 事件（合并所有延迟初始化逻辑）
            // 核心：只绑定一次，执行后解绑，避免重复触发
            RoutedEventHandler? loadedHandler = null;
            loadedHandler = (s, e) =>
            {
                // 执行窗口加载后的所有逻辑：初始化托盘 + 绑定 WndProc 钩子
                MainWindow_Loaded(s, e);

                // 绑定 WndProc 钩子（句柄此时已就绪）
                if (_windowHelper != null && _windowHelper.Handle != IntPtr.Zero)
                {
                    var hwndSource = HwndSource.FromHwnd(_windowHelper.Handle);
                    if (hwndSource != null) hwndSource.AddHook(WndProc);
                    // 可选：记录钩子注册成功，方便后续解绑
                    // _hwndSource = hwndSource;
                }

                // 执行后解绑，确保只触发一次
                Loaded -= loadedHandler;
            };
            Loaded += loadedHandler;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"构造函数初始化失败：{ex.Message}\n详细信息：{ex.StackTrace}",
                "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public ulong TotalPressCount
    {
        get => _totalPressCount;
        private set => SetField(ref _totalPressCount, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void InitKeysTable()
    {
        foreach (var key in _keyMap.Values)
        {
            key.SetOtherKeys(_keyMap.Values);
        }
    }

    /// <summary>
    ///     启动周期性保存任务（窗口加载时调用）
    /// </summary>
    private void StartPeriodicSave()
    {
        // 先停止已有任务（防止重复启动）
        StopPeriodicSave();

        // 创建新的取消令牌
        _saveCts = new CancellationTokenSource();
        // 启动异步任务（不阻塞UI）
        _saveDataTask = SaveDataPeriodically(_saveCts.Token);
    }

    /// <summary>
    ///     停止周期性保存任务（程序退出时调用）
    /// </summary>
    private void StopPeriodicSave()
    {
        if (_saveCts != null)
            try
            {
                // 发送取消信号
                _saveCts.Cancel();
            }
            catch
            {
                // 忽略取消异常
            }
            finally
            {
                // 释放资源
                _saveCts.Dispose();
                _saveCts = null;
            }

        // 等待任务完成（避免程序退出时还在保存）
        if (_saveDataTask is { IsCompleted: false })
        {
            try
            {
                _saveDataTask.Wait(1000); // 最多等待1秒
            }
            catch
            {
                // 忽略等待异常
            }

            _saveDataTask = null;
        }
    }

    private async Task SaveDataPeriodically(CancellationToken token)
    {
        try
        {
            while (token.IsCancellationRequested == false)
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(5), token);
                    SaveCurrentData();
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // 单个保存失败，记录异常但不终止循环
                    Dispatcher.Invoke(() =>
                    {
                        MessageBox.Show($"热键记录自动保存失败：{ex.Message}", "提示",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                    // 失败后仍继续循环（避免单次错误导致永久停止）
                }
        }
        catch (Exception ex)
        {
            // 循环整体异常（如取消令牌失效），记录并退出
            Dispatcher.Invoke(() =>
            {
                MessageBox.Show($"周期性保存任务异常终止：{ex.Message}", "错误",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            });
        }
    }

    /// <summary>
    ///     窗口加载完成后执行（确保句柄和资源都初始化完成）
    /// </summary>
    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            // 托盘只初始化一次
            if (!_isTrayIconAdded) InitWpfSystemTray();

            // 启动周期性保存
            StartPeriodicSave();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"托盘初始化失败：{ex.Message}", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    ///     窗口消息处理（响应托盘图标点击/右键）
    /// </summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 处理托盘回调消息
        if (msg == WmUser + 1)
            switch ((int)lParam)
            {
                // 左键双击：显示窗口
                case WmLButtonDblClick:
                    ShowWindow();
                    handled = true;
                    break;

                // 右键单击：显示退出菜单（简化版，仅提供退出选项）
                case WmRButtonUp:
                    ShowTrayContextMenu();
                    handled = true;
                    break;
            }

        return IntPtr.Zero;
    }

    /// <summary>
    ///     显示窗口（从托盘恢复）
    /// </summary>
    private void ShowWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>
    ///     显示托盘右键菜单（纯WPF实现）
    /// </summary>
    private void ShowTrayContextMenu()
    {
        var contextMenu = new ContextMenu();

        // 菜单项1：显示窗口
        var showItem = new MenuItem { Header = "显示窗口" };
        showItem.Click += (s, e) => ShowWindow();
        contextMenu.Items.Add(showItem);

        // 菜单项2：退出程序
        var exitItem = new MenuItem { Header = "退出程序" };
        exitItem.Click += (s, e) => ExitApplication();
        contextMenu.Items.Add(exitItem);

        // 在鼠标位置显示菜单
        contextMenu.Placement = PlacementMode.MousePoint;
        contextMenu.IsOpen = true;
    }

    /// <summary>
    ///     退出程序（清理资源+手动调用Shutdown）
    /// </summary>
    private void ExitApplication()
    {
        // 1. 停止周期性保存
        StopPeriodicSave();


        if (_isTrayIconAdded && _windowHelper != null && _trayIconData.hWnd != IntPtr.Zero)
        {
            Shell32.Shell_NotifyIcon(Shell32.NimDelete, ref _trayIconData);
            _isTrayIconAdded = false; // 重置标记
        }

        // 释放键盘钩子
        _keyboardHook.Dispose();

        // 保存数据
        SaveCurrentData();

        // 手动退出程序（触发App的Shutdown）
        Application.Current.Shutdown();
    }

    private void LoadSavedData()
    {
        var savedData = DataPersistenceService.LoadUserData();

        // 恢复每个按键的计数
        foreach (var kvp in savedData.KeyPressCounts)
            if (_keyMap.TryGetValue(kvp.Key, out var value))
                value.PressCount = kvp.Value;

        // 恢复总计数
        TotalPressCount = savedData.TotalPressCount;

        // 提示加载成功/失败
        if (savedData.LastSaveTime == default)
            MessageBox.Show("数据加载失败！", "提示", MessageBoxButton.OK, MessageBoxImage.Error);
        // 可选：提示加载成功
        // MessageBox.Show($"数据加载成功！最后保存时间：{savedData.LastSaveTime}", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void SaveCurrentData()
    {
        lock (_saveLock)
        {
            var data = new UserDataModel();

            // 收集每个按键的计数
            foreach (var kvp in _keyMap) data.KeyPressCounts.Add(kvp.Key, kvp.Value.PressCount);

            // 收集总计数
            data.TotalPressCount = _totalPressCount;
            data.LastSaveTime = DateTime.Now;

            // 保存到文件
            DataPersistenceService.SaveUserData(data);
        }
    }

    private void BindButtonsColor()
    {
        if (Content is Grid grid)
        {
            var innerGrid = grid.Children.OfType<Border>().FirstOrDefault()?.Child as Grid;
            if (innerGrid == null) return;

            foreach (var child in innerGrid.Children.OfType<Panel>().SelectMany(x => x.Children.OfType<Button>()))
                if (_buttonToVirtualKeyMap.TryGetValue(child.Name, out var virtualKey))
                    if (_keyMap.TryGetValue(virtualKey, out var keyInfo))
                    {
                        var binding = new Binding
                        {
                            Source = keyInfo,
                            Path = new PropertyPath("BackgroundColor"),
                            Mode = BindingMode.OneWay
                        };
                        BindingOperations.SetBinding(child, BackgroundProperty, binding);
                    }
        }
    }

    private void InitButtonsNameToDictEntryDict()
    {
        _buttonToVirtualKeyMap = new Dictionary<string, KeyboardHook.VirtualKeyCode>
        {
            // 0. 新增功能键
            { "btnEsc", KeyboardHook.VirtualKeyCode.Escape },

            // 1. 功能键行 (F1-F12)
            { "btnF1", KeyboardHook.VirtualKeyCode.F1 },
            { "btnF2", KeyboardHook.VirtualKeyCode.F2 },
            { "btnF3", KeyboardHook.VirtualKeyCode.F3 },
            { "btnF4", KeyboardHook.VirtualKeyCode.F4 },
            { "btnF5", KeyboardHook.VirtualKeyCode.F5 },
            { "btnF6", KeyboardHook.VirtualKeyCode.F6 },
            { "btnF7", KeyboardHook.VirtualKeyCode.F7 },
            { "btnF8", KeyboardHook.VirtualKeyCode.F8 },
            { "btnF9", KeyboardHook.VirtualKeyCode.F9 },
            { "btnF10", KeyboardHook.VirtualKeyCode.F10 },
            { "btnF11", KeyboardHook.VirtualKeyCode.F11 },
            { "btnF12", KeyboardHook.VirtualKeyCode.F12 },

            // 2. 数字/符号行 (~ 1 2 ... 0 - = Backspace + Del)
            { "btnTilde", KeyboardHook.VirtualKeyCode.Grave },
            { "btn1", KeyboardHook.VirtualKeyCode.D1 },
            { "btn2", KeyboardHook.VirtualKeyCode.D2 },
            { "btn3", KeyboardHook.VirtualKeyCode.D3 },
            { "btn4", KeyboardHook.VirtualKeyCode.D4 },
            { "btn5", KeyboardHook.VirtualKeyCode.D5 },
            { "btn6", KeyboardHook.VirtualKeyCode.D6 },
            { "btn7", KeyboardHook.VirtualKeyCode.D7 },
            { "btn8", KeyboardHook.VirtualKeyCode.D8 },
            { "btn9", KeyboardHook.VirtualKeyCode.D9 },
            { "btn0", KeyboardHook.VirtualKeyCode.D0 },
            { "btnMinus", KeyboardHook.VirtualKeyCode.Minus },
            { "btnEquals", KeyboardHook.VirtualKeyCode.Equals },
            { "btnBackspace", KeyboardHook.VirtualKeyCode.Backspace },
            { "btnDelete", KeyboardHook.VirtualKeyCode.Delete },

            // 3. 字母行 (Tab Q W ... L ; ' Enter)
            { "btnTab", KeyboardHook.VirtualKeyCode.Tab },
            { "btnQ", KeyboardHook.VirtualKeyCode.Q },
            { "btnW", KeyboardHook.VirtualKeyCode.W },
            { "btnE", KeyboardHook.VirtualKeyCode.E },
            { "btnR", KeyboardHook.VirtualKeyCode.R },
            { "btnT", KeyboardHook.VirtualKeyCode.T },
            { "btnY", KeyboardHook.VirtualKeyCode.Y },
            { "btnU", KeyboardHook.VirtualKeyCode.U },
            { "btnI", KeyboardHook.VirtualKeyCode.I },
            { "btnO", KeyboardHook.VirtualKeyCode.O },
            { "btnP", KeyboardHook.VirtualKeyCode.P },
            { "btnLeftBracket", KeyboardHook.VirtualKeyCode.LeftBracket },
            { "btnRightBracket", KeyboardHook.VirtualKeyCode.RightBracket },
            { "btnBackslash", KeyboardHook.VirtualKeyCode.Backslash },

            // 4. 大小写行 (Caps A S ... , . / Enter)
            { "btnCapsLock", KeyboardHook.VirtualKeyCode.CapsLock },
            { "btnA", KeyboardHook.VirtualKeyCode.A },
            { "btnS", KeyboardHook.VirtualKeyCode.S },
            { "btnD", KeyboardHook.VirtualKeyCode.D },
            { "btnF", KeyboardHook.VirtualKeyCode.F },
            { "btnG", KeyboardHook.VirtualKeyCode.G },
            { "btnH", KeyboardHook.VirtualKeyCode.H },
            { "btnJ", KeyboardHook.VirtualKeyCode.J },
            { "btnK", KeyboardHook.VirtualKeyCode.K },
            { "btnL", KeyboardHook.VirtualKeyCode.L },
            { "btnSemicolon", KeyboardHook.VirtualKeyCode.Semicolon },
            { "btnApostrophe", KeyboardHook.VirtualKeyCode.Apostrophe },
            { "btnSlash", KeyboardHook.VirtualKeyCode.Slash },
            { "btnREnter", KeyboardHook.VirtualKeyCode.Enter },

            // 5. 控制键行 (Shift Z X ... Shift + Up + PageUp)
            { "btnLShift", KeyboardHook.VirtualKeyCode.LShiftKey },
            { "btnZ", KeyboardHook.VirtualKeyCode.Z },
            { "btnX", KeyboardHook.VirtualKeyCode.X },
            { "btnC", KeyboardHook.VirtualKeyCode.C },
            { "btnV", KeyboardHook.VirtualKeyCode.V },
            { "btnB", KeyboardHook.VirtualKeyCode.B },
            { "btnN", KeyboardHook.VirtualKeyCode.N },
            { "btnM", KeyboardHook.VirtualKeyCode.M },
            { "btnComma", KeyboardHook.VirtualKeyCode.Comma },
            { "btnPeriod", KeyboardHook.VirtualKeyCode.Period },
            { "btnQuestion", KeyboardHook.VirtualKeyCode.OemQuestion },
            { "btnUp", KeyboardHook.VirtualKeyCode.Up },
            { "btnShift", KeyboardHook.VirtualKeyCode.RShiftKey },
            { "btnPageUp", KeyboardHook.VirtualKeyCode.PageUp },

            // 6. 空格/控制键行 (Ctrl Win Alt 空格 + 方向键 + PageDown/Home/End/Insert)
            { "btnLCtrl", KeyboardHook.VirtualKeyCode.LControlKey },
            { "btnLWin", KeyboardHook.VirtualKeyCode.LWin },
            { "btnLAlt", KeyboardHook.VirtualKeyCode.LMenu },
            { "btnSpace", KeyboardHook.VirtualKeyCode.Space },
            { "btnRAlt", KeyboardHook.VirtualKeyCode.RMenu },
            { "btnMenu", KeyboardHook.VirtualKeyCode.Apps },
            { "btnRCtrl", KeyboardHook.VirtualKeyCode.RControlKey },
            { "btnLeft", KeyboardHook.VirtualKeyCode.Left },
            { "btnDown", KeyboardHook.VirtualKeyCode.Down },
            { "btnRight", KeyboardHook.VirtualKeyCode.Right },
            { "btnPageDown", KeyboardHook.VirtualKeyCode.PageDown },
            { "btnHome", KeyboardHook.VirtualKeyCode.Home },
            { "btnEnd", KeyboardHook.VirtualKeyCode.End },
            { "btnInsert", KeyboardHook.VirtualKeyCode.Insert }
        };
    }

    private void InitKeyMap()
    {
        // 第一步：先清空字典，防止多次调用导致重复添加
        _keyMap.Clear();

        // 第二步：所有添加操作改用TryAdd，彻底避免重复键异常
        // 0. 新增基础功能键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Escape, new MKeyInfo("Esc"));

        // 1. 功能键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F1, new MKeyInfo("F1"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F2, new MKeyInfo("F2"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F3, new MKeyInfo("F3"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F4, new MKeyInfo("F4"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F5, new MKeyInfo("F5"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F6, new MKeyInfo("F6"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F7, new MKeyInfo("F7"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F8, new MKeyInfo("F8"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F9, new MKeyInfo("F9"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F10, new MKeyInfo("F10"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F11, new MKeyInfo("F11"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F12, new MKeyInfo("F12"));

        // 2. 数字/符号键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Grave, new MKeyInfo("~"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D1, new MKeyInfo("1"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D2, new MKeyInfo("2"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D3, new MKeyInfo("3"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D4, new MKeyInfo("4"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D5, new MKeyInfo("5"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D6, new MKeyInfo("6"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D7, new MKeyInfo("7"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D8, new MKeyInfo("8"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D9, new MKeyInfo("9"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D0, new MKeyInfo("0"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Minus, new MKeyInfo("-"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Equals, new MKeyInfo("="));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Backspace,
            new MKeyInfo("Backspace"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Delete, new MKeyInfo("Del"));

        // 3. 字母/符号键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Tab, new MKeyInfo("Tab"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Q, new MKeyInfo("Q"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.W, new MKeyInfo("W"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.E, new MKeyInfo("E"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.R, new MKeyInfo("R"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.T, new MKeyInfo("T"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Y, new MKeyInfo("Y"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.U, new MKeyInfo("U"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.I, new MKeyInfo("I"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.O, new MKeyInfo("O"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.P, new MKeyInfo("P"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LeftBracket,
            new MKeyInfo("["));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RightBracket,
            new MKeyInfo("]"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Backslash,
            new MKeyInfo(@"\ |"));

        // 4. 大小写行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.CapsLock,
            new MKeyInfo("Caps"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.A, new MKeyInfo("A"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.S, new MKeyInfo("S"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D, new MKeyInfo("D"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F, new MKeyInfo("F"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.G, new MKeyInfo("G"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.H, new MKeyInfo("H"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.J, new MKeyInfo("J"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.K, new MKeyInfo("K"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.L, new MKeyInfo("L"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Semicolon, new MKeyInfo(";"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Apostrophe,
            new MKeyInfo("'"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Slash, new MKeyInfo("/"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Enter, new MKeyInfo("Enter"));

        // 5. 控制键行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LShiftKey,
            new MKeyInfo("Shift"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Z, new MKeyInfo("Z"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.X, new MKeyInfo("X"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.C, new MKeyInfo("C"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.V, new MKeyInfo("V"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.B, new MKeyInfo("B"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.N, new MKeyInfo("N"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.M, new MKeyInfo("M"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Comma, new MKeyInfo(","));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Period, new MKeyInfo("."));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.OemQuestion,
            new MKeyInfo("?"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Up, new MKeyInfo("↑"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RShiftKey,
            new MKeyInfo("Shift"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.PageUp, new MKeyInfo("PgUp"));

        // 6. 空格/控制键行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LControlKey,
            new MKeyInfo("Ctrl"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LWin, new MKeyInfo("Win"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LMenu, new MKeyInfo("Alt"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Space, new MKeyInfo(" "));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RMenu, new MKeyInfo("AltGr"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Apps, new MKeyInfo("Menu"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RControlKey,
            new MKeyInfo("Ctrl"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Left, new MKeyInfo("←"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Down, new MKeyInfo("↓"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Right, new MKeyInfo("→"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.PageDown,
            new MKeyInfo("PgDn"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Home, new MKeyInfo("Home"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.End, new MKeyInfo("End"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Insert, new MKeyInfo("Ins"));
    }

    /// <summary>
    ///     绑定控件DataContext到KeyInfo
    /// </summary>
    private void BindKeyControls()
    {
        // 0. 基础功能键
        btnEsc.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Escape];

        // 1. 功能键
        btnF1.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F1];
        btnF2.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F2];
        btnF3.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F3];
        btnF4.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F4];
        btnF5.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F5];
        btnF6.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F6];
        btnF7.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F7];
        btnF8.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F8];
        btnF9.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F9];
        btnF10.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F10];
        btnF11.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F11];
        btnF12.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F12];

        // 2. 数字/符号键
        btnTilde.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Grave];
        btn1.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D1];
        btn2.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D2];
        btn3.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D3];
        btn4.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D4];
        btn5.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D5];
        btn6.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D6];
        btn7.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D7];
        btn8.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D8];
        btn9.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D9];
        btn0.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D0];
        btnMinus.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Minus];
        btnEquals.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Equals];
        btnBackspace.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Backspace];
        btnDelete.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Delete];

        // 3. 字母/符号键
        btnTab.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Tab];
        btnQ.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Q];
        btnW.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.W];
        btnE.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.E];
        btnR.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.R];
        btnT.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.T];
        btnY.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Y];
        btnU.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.U];
        btnI.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.I];
        btnO.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.O];
        btnP.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.P];
        btnLeftBracket.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.LeftBracket];
        btnRightBracket.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.RightBracket];
        btnBackslash.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Backslash];

        // 4. 大小写行
        btnCapsLock.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.CapsLock];
        btnA.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.A];
        btnS.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.S];
        btnD.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.D];
        btnF.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.F];
        btnG.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.G];
        btnH.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.H];
        btnJ.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.J];
        btnK.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.K];
        btnL.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.L];
        btnSemicolon.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Semicolon];
        btnApostrophe.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Apostrophe];
        btnREnter.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Enter]; // 复用Enter的KeyInfo，无重复

        // 5. 控制键行
        btnLShift.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.LShiftKey];
        btnZ.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Z];
        btnX.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.X];
        btnC.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.C];
        btnV.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.V];
        btnB.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.B];
        btnN.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.N];
        btnM.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.M];
        btnComma.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Comma];
        btnPeriod.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Period];
        btnQuestion.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.OemQuestion];
        btnUp.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Up];
        btnShift.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.RShiftKey];
        btnPageUp.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.PageUp];

        // 6. 空格/控制键行
        btnLCtrl.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.LControlKey];
        btnLWin.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.LWin];
        btnLAlt.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.LMenu];
        btnSpace.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Space];
        btnRAlt.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.RMenu];
        btnMenu.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Apps];
        btnRCtrl.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.RControlKey];
        btnLeft.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Left];
        btnDown.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Down];
        btnRight.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Right];
        btnPageDown.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.PageDown];
        btnHome.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Home];
        btnEnd.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.End];
        btnInsert.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Insert];
    }

    /// <summary>
    ///     初始化键盘钩子并订阅事件
    /// </summary>
    private void InitKeyboardHook()
    {
        try
        {
            _keyboardHook = new KeyboardHook();

            // 订阅按键按下事件
            _keyboardHook.KeyDown += (sender, e) =>
            {
                // 跨线程更新UI：使用Dispatcher
                Dispatcher.Invoke(() =>
                {
                    if (_keyMap.TryGetValue(e.Key, out var keyInfo))
                    {
                        keyInfo.IsPressed = true;
                        TotalPressCount += 1;
                    }
                });
            };

            // 订阅按键释放事件
            _keyboardHook.KeyUp += (sender, e) =>
            {
                // 跨线程更新UI：使用Dispatcher
                Dispatcher.Invoke(() =>
                {
                    if (_keyMap.TryGetValue(e.Key, out var key))
                    {
                        key.IsPressed = false;
                        key.PressCount += 1;
                        UpdateAllKeysColor();
                    }
                });
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show($"键盘钩子初始化失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    void UpdateAllKeysColor()
    {
        foreach (var key in _keyMap.Values)
        {
            key.UpdateColor();
        }
    }

    /// <summary>
    ///     窗口关闭时释放钩子资源
    /// </summary>
    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        // 取消默认关闭行为
        e.Cancel = true;
        // 隐藏窗口（后台继续运行）
        Hide();

        // 保留数据保存，移除钩子释放（钩子继续监听）
        SaveCurrentData();
    }

    private async void ButtonBase_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            SaveCurrentData();
            Alert.Text = "数据已保存！";
            await Task.Delay(1000);
            Alert.Text = string.Empty;
        }
        catch (Exception exception)
        {
            Alert.Text = "异常！";
            MessageBox.Show($"未知的异常：{exception.Message}", "致命错误", MessageBoxButton.OK, MessageBoxImage.Error);
            await Task.Delay(1000);
            Alert.Text = string.Empty;
        }
    }

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnPropertyChanged(propertyName);
    }

    #region 清理资源（新增：防止内存泄漏）

    protected override void OnClosed(EventArgs e)
    {
        // 移除托盘图标（如果已添加）
        if (_isTrayIconAdded && _windowHelper != null && _trayIconData.hWnd != IntPtr.Zero)
        {
            Shell32.Shell_NotifyIcon(Shell32.NimDelete, ref _trayIconData);
            _isTrayIconAdded = false;
        }

        // 销毁自定义图标句柄，释放内存
        if (_trayIconHandle != IntPtr.Zero)
        {
            DestroyIcon(_trayIconHandle);
            _trayIconHandle = IntPtr.Zero;
        }
        
        _trayIconInstance?.Dispose();

        base.OnClosed(e);
    }

    #endregion

    #region 核心功能：WPF原生系统托盘（P/Invoke实现）
    
    /// <summary>
    /// 从项目资源加载ICO图标并获取其句柄
    /// </summary>
    /// <returns>图标句柄（IntPtr），加载失败返回IntPtr.Zero</returns>
    private IntPtr LoadTrayIconFromResource()
    {
        try
        {
            // 加载Resource目录下的app-icon.ico（注意资源的生成操作需设为"Resource"）
            var iconUri = new Uri("pack://application:,,,/Resource/app-icon.ico", UriKind.RelativeOrAbsolute);
            var iconStream = Application.GetResourceStream(iconUri)?.Stream;
            if (iconStream == null)
            {
                MessageBox.Show("未找到Resource/app-icon.ico图标文件，请检查文件路径和生成操作设置", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return IntPtr.Zero;
            }

            // 将流转换为Icon对象，并获取其句柄
            using var memoryStream = new MemoryStream();
            iconStream.CopyTo(memoryStream);
            memoryStream.Seek(0, SeekOrigin.Begin); // 重置流到起始位置

            // 3. 创建Icon（指定16x16尺寸，适配系统托盘）
            // 优先尝试16x16（托盘标准尺寸），失败则用默认尺寸
            System.Drawing.Icon icon;
            try
            {
                // 方式1：指定16x16尺寸（推荐）
                icon = new System.Drawing.Icon(memoryStream, 16, 16);
            }
            catch
            {
                // 方式2：使用ICO文件默认尺寸（兜底）
                memoryStream.Seek(0, SeekOrigin.Begin);
                icon = new System.Drawing.Icon(memoryStream);
            }

            _trayIconInstance = icon;

            return icon.Handle;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"加载托盘图标失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return IntPtr.Zero;
        }
    }

    /// <summary>
    ///     初始化WPF系统托盘图标
    /// </summary>
    private void InitWpfSystemTray()
    {
        if (_windowHelper == null || _windowHelper.Handle == IntPtr.Zero)
        {
            _windowHelper?.EnsureHandle();
            return;
        }

        // 初始化托盘数据结构
        _trayIconHandle = LoadTrayIconFromResource();
        _trayIconData.cbSize = (uint)Marshal.SizeOf(_trayIconData);
        _trayIconData.hWnd = _windowHelper.Handle;
        _trayIconData.uID = 1001; // 托盘图标唯一ID
        _trayIconData.uFlags = NotifyIconData.NifMessage | NotifyIconData.NifTip | NotifyIconData.NifIcon;
        _trayIconData.uCallbackMessage = WmUser + 1; // 托盘回调消息ID
        _trayIconData.szTip = "虚拟键盘监听工具"; // 托盘提示文本
        _trayIconData.hIcon = _trayIconHandle;

        // 修复点5：添加空值检查，确保Shell_NotifyIcon调用安全
        if (_trayIconData.hWnd != IntPtr.Zero)
        {
            var addSuccess = Shell32.Shell_NotifyIcon(Shell32.NimAdd, ref _trayIconData);
            if (addSuccess) _isTrayIconAdded = true; // 只有添加成功才标记
            else MessageBox.Show("添加系统托盘失败", "提示", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    #endregion

    #region P/Invoke 结构体和API（系统托盘）

    /// <summary>
    ///     托盘图标数据结构（Windows API）
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;

        // 常量定义
        public const uint NifIcon = 0x00000002;
        public const uint NifMessage = 0x00000001;
        public const uint NifTip = 0x00000004;
    }

    /// <summary>
    ///     Shell32 API 导入（系统托盘操作）
    /// </summary>
    private static class Shell32
    {
        public const uint NimAdd = 0x00000000;
        public const uint NimDelete = 0x00000002;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    #endregion
}