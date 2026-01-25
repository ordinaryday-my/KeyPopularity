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

namespace VirtualKeyboard;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    // 常量定义
    private const int WM_USER = 0x400;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;
    private readonly Lock _saveLock = new(); // 保存锁（防止并发写入）
    private readonly WindowInteropHelper _windowHelper; // 窗口句柄助手
    private Dictionary<string, KeyboardHook.VirtualKeyCode> _buttonToVirtualKeyMap;
    private HwndSource _hwndSource;

    private bool _isTrayIconAdded; // 标记托盘是否已添加

    // 键盘钩子实例
    private KeyboardHook _keyboardHook;

    // 存储所有按键的映射（虚拟键码 → MKeyInfo）
    private readonly Dictionary<KeyboardHook.VirtualKeyCode, MKeyInfo> _keyMap = [];
    private CancellationTokenSource _saveCts; // 取消令牌（用于终止循环）

    private Task _saveDataTask;
    private int _totalPressCount;
    private NotifyIconData _trayIconData; // 托盘图标数据结构

    // 托盘相关P/Invoke变量
    private IntPtr _trayIconHandle; // 托盘图标句柄

    public MainWindow()
    {
        try
        {
            InitializeComponent();

            // 1. 优先初始化 windowHelper（逻辑更清晰，避免后续引用时未初始化）
            _windowHelper = new WindowInteropHelper(this);
            // 兜底检查：确保 windowHelper 非 null
            if (_windowHelper == null) _windowHelper = new WindowInteropHelper(this);

            // 2. 原有业务逻辑（保留）
            InitKeyMap();
            InitButtonsNameToDictEntryDict();
            BindKeyControls();
            LoadSavedData();
            BindButtonsColor();
            InitKeyboardHook();

            // 3. 统一绑定一次性 Loaded 事件（合并所有延迟初始化逻辑）
            // 核心：只绑定一次，执行后解绑，避免重复触发
            RoutedEventHandler loadedHandler = null;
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

    public int TotalPressCount
    {
        get => _totalPressCount;
        set => SetField(ref _totalPressCount, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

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
        if (_saveDataTask != null && !_saveDataTask.IsCompleted)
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
        if (msg == WM_USER + 1)
            switch ((int)lParam)
            {
                // 左键双击：显示窗口
                case WM_LBUTTONDBLCLK:
                    ShowWindow();
                    handled = true;
                    break;

                // 右键单击：显示退出菜单（简化版，仅提供退出选项）
                case WM_RBUTTONUP:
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
            Shell32.Shell_NotifyIcon(Shell32.NIM_DELETE, ref _trayIconData);
            _isTrayIconAdded = false; // 重置标记
        }

        // 释放键盘钩子
        _keyboardHook?.Dispose();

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
            if (_keyMap.ContainsKey(kvp.Key))
                _keyMap[kvp.Key].PressCount = kvp.Value;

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

    public void InitButtonsNameToDictEntryDict()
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
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Escape, new MKeyInfo(KeyboardHook.VirtualKeyCode.Escape, "Esc"));

        // 1. 功能键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F1, new MKeyInfo(KeyboardHook.VirtualKeyCode.F1, "F1"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F2, new MKeyInfo(KeyboardHook.VirtualKeyCode.F2, "F2"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F3, new MKeyInfo(KeyboardHook.VirtualKeyCode.F3, "F3"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F4, new MKeyInfo(KeyboardHook.VirtualKeyCode.F4, "F4"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F5, new MKeyInfo(KeyboardHook.VirtualKeyCode.F5, "F5"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F6, new MKeyInfo(KeyboardHook.VirtualKeyCode.F6, "F6"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F7, new MKeyInfo(KeyboardHook.VirtualKeyCode.F7, "F7"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F8, new MKeyInfo(KeyboardHook.VirtualKeyCode.F8, "F8"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F9, new MKeyInfo(KeyboardHook.VirtualKeyCode.F9, "F9"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F10, new MKeyInfo(KeyboardHook.VirtualKeyCode.F10, "F10"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F11, new MKeyInfo(KeyboardHook.VirtualKeyCode.F11, "F11"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F12, new MKeyInfo(KeyboardHook.VirtualKeyCode.F12, "F12"));

        // 2. 数字/符号键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Grave, new MKeyInfo(KeyboardHook.VirtualKeyCode.Grave, "~"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D1, new MKeyInfo(KeyboardHook.VirtualKeyCode.D1, "1"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D2, new MKeyInfo(KeyboardHook.VirtualKeyCode.D2, "2"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D3, new MKeyInfo(KeyboardHook.VirtualKeyCode.D3, "3"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D4, new MKeyInfo(KeyboardHook.VirtualKeyCode.D4, "4"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D5, new MKeyInfo(KeyboardHook.VirtualKeyCode.D5, "5"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D6, new MKeyInfo(KeyboardHook.VirtualKeyCode.D6, "6"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D7, new MKeyInfo(KeyboardHook.VirtualKeyCode.D7, "7"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D8, new MKeyInfo(KeyboardHook.VirtualKeyCode.D8, "8"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D9, new MKeyInfo(KeyboardHook.VirtualKeyCode.D9, "9"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D0, new MKeyInfo(KeyboardHook.VirtualKeyCode.D0, "0"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Minus, new MKeyInfo(KeyboardHook.VirtualKeyCode.Minus, "-"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Equals, new MKeyInfo(KeyboardHook.VirtualKeyCode.Equals, "="));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Backspace,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.Backspace, "Backspace"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Delete, new MKeyInfo(KeyboardHook.VirtualKeyCode.Delete, "Del"));

        // 3. 字母/符号键
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Tab, new MKeyInfo(KeyboardHook.VirtualKeyCode.Tab, "Tab"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Q, new MKeyInfo(KeyboardHook.VirtualKeyCode.Q, "Q"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.W, new MKeyInfo(KeyboardHook.VirtualKeyCode.W, "W"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.E, new MKeyInfo(KeyboardHook.VirtualKeyCode.E, "E"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.R, new MKeyInfo(KeyboardHook.VirtualKeyCode.R, "R"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.T, new MKeyInfo(KeyboardHook.VirtualKeyCode.T, "T"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Y, new MKeyInfo(KeyboardHook.VirtualKeyCode.Y, "Y"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.U, new MKeyInfo(KeyboardHook.VirtualKeyCode.U, "U"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.I, new MKeyInfo(KeyboardHook.VirtualKeyCode.I, "I"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.O, new MKeyInfo(KeyboardHook.VirtualKeyCode.O, "O"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.P, new MKeyInfo(KeyboardHook.VirtualKeyCode.P, "P"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LeftBracket,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.LeftBracket, "["));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RightBracket,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.RightBracket, "]"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Backslash,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.Backslash, @"\ |"));

        // 4. 大小写行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.CapsLock,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.CapsLock, "Caps"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.A, new MKeyInfo(KeyboardHook.VirtualKeyCode.A, "A"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.S, new MKeyInfo(KeyboardHook.VirtualKeyCode.S, "S"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.D, new MKeyInfo(KeyboardHook.VirtualKeyCode.D, "D"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.F, new MKeyInfo(KeyboardHook.VirtualKeyCode.F, "F"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.G, new MKeyInfo(KeyboardHook.VirtualKeyCode.G, "G"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.H, new MKeyInfo(KeyboardHook.VirtualKeyCode.H, "H"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.J, new MKeyInfo(KeyboardHook.VirtualKeyCode.J, "J"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.K, new MKeyInfo(KeyboardHook.VirtualKeyCode.K, "K"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.L, new MKeyInfo(KeyboardHook.VirtualKeyCode.L, "L"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Semicolon, new MKeyInfo(KeyboardHook.VirtualKeyCode.Semicolon, ";"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Apostrophe,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.Apostrophe, "'"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Slash, new MKeyInfo(KeyboardHook.VirtualKeyCode.Slash, "/"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Enter, new MKeyInfo(KeyboardHook.VirtualKeyCode.Enter, "Enter"));

        // 5. 控制键行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LShiftKey,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.LShiftKey, "Shift"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Z, new MKeyInfo(KeyboardHook.VirtualKeyCode.Z, "Z"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.X, new MKeyInfo(KeyboardHook.VirtualKeyCode.X, "X"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.C, new MKeyInfo(KeyboardHook.VirtualKeyCode.C, "C"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.V, new MKeyInfo(KeyboardHook.VirtualKeyCode.V, "V"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.B, new MKeyInfo(KeyboardHook.VirtualKeyCode.B, "B"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.N, new MKeyInfo(KeyboardHook.VirtualKeyCode.N, "N"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.M, new MKeyInfo(KeyboardHook.VirtualKeyCode.M, "M"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Comma, new MKeyInfo(KeyboardHook.VirtualKeyCode.Comma, ","));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Period, new MKeyInfo(KeyboardHook.VirtualKeyCode.Period, "."));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.OemQuestion,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.OemQuestion, "?"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Up, new MKeyInfo(KeyboardHook.VirtualKeyCode.Up, "↑"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RShiftKey,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.RShiftKey, "Shift"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.PageUp, new MKeyInfo(KeyboardHook.VirtualKeyCode.PageUp, "PgUp"));

        // 6. 空格/控制键行
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LControlKey,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.LControlKey, "Ctrl"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LWin, new MKeyInfo(KeyboardHook.VirtualKeyCode.LWin, "Win"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.LMenu, new MKeyInfo(KeyboardHook.VirtualKeyCode.LMenu, "Alt"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Space, new MKeyInfo(KeyboardHook.VirtualKeyCode.Space, " "));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RMenu, new MKeyInfo(KeyboardHook.VirtualKeyCode.RMenu, "AltGr"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Apps, new MKeyInfo(KeyboardHook.VirtualKeyCode.Apps, "Menu"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.RControlKey,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.RControlKey, "Ctrl"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Left, new MKeyInfo(KeyboardHook.VirtualKeyCode.Left, "←"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Down, new MKeyInfo(KeyboardHook.VirtualKeyCode.Down, "↓"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Right, new MKeyInfo(KeyboardHook.VirtualKeyCode.Right, "→"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.PageDown,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.PageDown, "PgDn"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Home, new MKeyInfo(KeyboardHook.VirtualKeyCode.Home, "Home"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.End, new MKeyInfo(KeyboardHook.VirtualKeyCode.End, "End"));
        _keyMap.TryAdd(KeyboardHook.VirtualKeyCode.Insert, new MKeyInfo(KeyboardHook.VirtualKeyCode.Insert, "Ins"));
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
                    if (_keyMap.ContainsKey(e.Key))
                    {
                        _keyMap[e.Key].IsPressed = true;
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
                    }
                });
            };
        }
        catch (Exception ex)
        {
            MessageBox.Show($"键盘钩子初始化失败：{ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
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
        SaveCurrentData();
        Alert.Text = "数据已保存！";
        await Task.Delay(1000);
        Alert.Text = string.Empty;
    }

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #region 清理资源（新增：防止内存泄漏）

    protected override void OnClosed(EventArgs e)
    {
        if (_hwndSource != null) _hwndSource.RemoveHook(WndProc);

        // 移除托盘图标（如果已添加）
        if (_isTrayIconAdded && _windowHelper != null && _trayIconData.hWnd != IntPtr.Zero)
        {
            Shell32.Shell_NotifyIcon(Shell32.NIM_DELETE, ref _trayIconData);
            _isTrayIconAdded = false;
        }

        base.OnClosed(e);
    }

    #endregion

    #region 核心功能：WPF原生系统托盘（P/Invoke实现）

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
        _trayIconData.cbSize = (uint)Marshal.SizeOf(_trayIconData);
        _trayIconData.hWnd = _windowHelper.Handle;
        _trayIconData.uID = 1001; // 托盘图标唯一ID
        _trayIconData.uFlags = NotifyIconData.NIF_MESSAGE | NotifyIconData.NIF_TIP;
        _trayIconData.uCallbackMessage = WM_USER + 1; // 托盘回调消息ID
        _trayIconData.szTip = "虚拟键盘监听工具"; // 托盘提示文本

        // 修复点5：添加空值检查，确保Shell_NotifyIcon调用安全
        if (_trayIconData.hWnd != IntPtr.Zero)
        {
            var addSuccess = Shell32.Shell_NotifyIcon(Shell32.NIM_ADD, ref _trayIconData);
            if (addSuccess) _isTrayIconAdded = true; // 只有添加成功才标记
        }
    }

    // 系统图标枚举
    private enum StockIconId : uint
    {
        SIID_APPLICATION = 0, // 默认应用程序图标
        SIID_HAND = 10,
        SIID_QUESTION = 11,
        SIID_EXCLAMATION = 12,
        SIID_INFORMATION = 13
    }

    // 系统图标结构体
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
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
        public const uint NIF_ICON = 0x00000002;
        public const uint NIF_MESSAGE = 0x00000001;
        public const uint NIF_TIP = 0x00000004;
    }

    /// <summary>
    ///     Shell32 API 导入（系统托盘操作）
    /// </summary>
    private static class Shell32
    {
        public const uint NIM_ADD = 0x00000000;
        public const uint NIM_DELETE = 0x00000002;

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern bool Shell_NotifyIcon(uint dwMessage, ref NotifyIconData lpData);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    #endregion
}