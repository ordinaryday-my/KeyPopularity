using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Core;

using VirtualKeyBoard; 
namespace VirtualKeyboard;

public partial class MainWindow : Window
{
    // 键盘钩子实例
    private KeyboardHook _keyboardHook;

    // 存储所有按键的映射（虚拟键码 → MKeyInfo）
    private Dictionary<KeyboardHook.VirtualKeyCode, MKeyInfo> _keyMap = [];
    private int _totalPressCount = 0;

    public MainWindow()
    {
        InitializeComponent();

        // 1. 初始化按键数据
        InitKeyMap();

        // 2. 绑定控件DataContext
        BindKeyControls();
        
        LoadSavedData();

        // 3. 初始化键盘钩子
        InitKeyboardHook();
    }

    private void LoadSavedData()
    {
        UserDataModel savedData = DataPersistenceService.LoadUserData();

        // 恢复每个按键的计数
        foreach (var kvp in savedData.KeyPressCounts)
        {
            if (_keyMap.ContainsKey(kvp.Key))
            {
                _keyMap[kvp.Key].PressCount = kvp.Value;
            }
        }

        // 恢复总计数
        _totalPressCount = savedData.TotalPressCount;

        // 提示加载成功
        if (savedData.LastSaveTime != default)
        {
            MessageBox.Show($"已加载上次保存的数据（最后保存：{savedData.LastSaveTime:yyyy-MM-dd HH:mm:ss}）", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }
    
    private void SaveCurrentData()
    {
        UserDataModel data = new UserDataModel();

        // 收集每个按键的计数
        foreach (var kvp in _keyMap)
        {
            data.KeyPressCounts.Add(kvp.Key, kvp.Value.PressCount);
        }

        // 收集总计数
        data.TotalPressCount = _totalPressCount;
        data.LastSaveTime = DateTime.Now;

        // 保存到文件
        DataPersistenceService.SaveUserData(data);
    }
    
    /// <summary>
    /// 初始化按键映射表
    /// </summary>
    private void InitKeyMap()
    {
        // 功能键
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F1, new MKeyInfo(KeyboardHook.VirtualKeyCode.F1, "F1"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F2, new MKeyInfo(KeyboardHook.VirtualKeyCode.F2, "F2"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F3, new MKeyInfo(KeyboardHook.VirtualKeyCode.F3, "F3"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F4, new MKeyInfo(KeyboardHook.VirtualKeyCode.F4, "F4"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F5, new MKeyInfo(KeyboardHook.VirtualKeyCode.F5, "F5"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F6, new MKeyInfo(KeyboardHook.VirtualKeyCode.F6, "F6"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F7, new MKeyInfo(KeyboardHook.VirtualKeyCode.F7, "F7"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F8, new MKeyInfo(KeyboardHook.VirtualKeyCode.F8, "F8"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F9, new MKeyInfo(KeyboardHook.VirtualKeyCode.F9, "F9"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F10, new MKeyInfo(KeyboardHook.VirtualKeyCode.F10, "F10"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F11, new MKeyInfo(KeyboardHook.VirtualKeyCode.F11, "F11"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F12, new MKeyInfo(KeyboardHook.VirtualKeyCode.F12, "F12"));

        // 数字/符号键
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Grave, new MKeyInfo(KeyboardHook.VirtualKeyCode.Grave, "~"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D1, new MKeyInfo(KeyboardHook.VirtualKeyCode.D1, "1"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D2, new MKeyInfo(KeyboardHook.VirtualKeyCode.D2, "2"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D3, new MKeyInfo(KeyboardHook.VirtualKeyCode.D3, "3"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D4, new MKeyInfo(KeyboardHook.VirtualKeyCode.D4, "4"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D5, new MKeyInfo(KeyboardHook.VirtualKeyCode.D5, "5"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D6, new MKeyInfo(KeyboardHook.VirtualKeyCode.D6, "6"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D7, new MKeyInfo(KeyboardHook.VirtualKeyCode.D7, "7"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D8, new MKeyInfo(KeyboardHook.VirtualKeyCode.D8, "8"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D9, new MKeyInfo(KeyboardHook.VirtualKeyCode.D9, "9"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D0, new MKeyInfo(KeyboardHook.VirtualKeyCode.D0, "0"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Minus, new MKeyInfo(KeyboardHook.VirtualKeyCode.Minus, "-"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Equals, new MKeyInfo(KeyboardHook.VirtualKeyCode.Equals, "="));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Backspace,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.Backspace, "Backspace"));

        // 字母/符号键
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Tab, new MKeyInfo(KeyboardHook.VirtualKeyCode.Tab, "Tab"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Q, new MKeyInfo(KeyboardHook.VirtualKeyCode.Q, "Q"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.W, new MKeyInfo(KeyboardHook.VirtualKeyCode.W, "W"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.E, new MKeyInfo(KeyboardHook.VirtualKeyCode.E, "E"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.R, new MKeyInfo(KeyboardHook.VirtualKeyCode.R, "R"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.T, new MKeyInfo(KeyboardHook.VirtualKeyCode.T, "T"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Y, new MKeyInfo(KeyboardHook.VirtualKeyCode.Y, "Y"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.U, new MKeyInfo(KeyboardHook.VirtualKeyCode.U, "U"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.I, new MKeyInfo(KeyboardHook.VirtualKeyCode.I, "I"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.O, new MKeyInfo(KeyboardHook.VirtualKeyCode.O, "O"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.P, new MKeyInfo(KeyboardHook.VirtualKeyCode.P, "P"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.LeftBracket, new MKeyInfo(KeyboardHook.VirtualKeyCode.LeftBracket, "["));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.RightBracket,
            new MKeyInfo(KeyboardHook.VirtualKeyCode.RightBracket, "]"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.CapsLock, new MKeyInfo(KeyboardHook.VirtualKeyCode.CapsLock, "Caps"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.A, new MKeyInfo(KeyboardHook.VirtualKeyCode.A, "A"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.S, new MKeyInfo(KeyboardHook.VirtualKeyCode.S, "S"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.D, new MKeyInfo(KeyboardHook.VirtualKeyCode.D, "D"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.F, new MKeyInfo(KeyboardHook.VirtualKeyCode.F, "F"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.G, new MKeyInfo(KeyboardHook.VirtualKeyCode.G, "G"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.H, new MKeyInfo(KeyboardHook.VirtualKeyCode.H, "H"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.J, new MKeyInfo(KeyboardHook.VirtualKeyCode.J, "J"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.K, new MKeyInfo(KeyboardHook.VirtualKeyCode.K, "K"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.L, new MKeyInfo(KeyboardHook.VirtualKeyCode.L, "L"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Semicolon, new MKeyInfo(KeyboardHook.VirtualKeyCode.Semicolon, ";"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Apostrophe, new MKeyInfo(KeyboardHook.VirtualKeyCode.Apostrophe, "'"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Enter, new MKeyInfo(KeyboardHook.VirtualKeyCode.Enter, "Enter"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.LShiftKey, new MKeyInfo(KeyboardHook.VirtualKeyCode.LShiftKey, "Shift"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Z, new MKeyInfo(KeyboardHook.VirtualKeyCode.Z, "Z"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.X, new MKeyInfo(KeyboardHook.VirtualKeyCode.X, "X"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.C, new MKeyInfo(KeyboardHook.VirtualKeyCode.C, "C"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.V, new MKeyInfo(KeyboardHook.VirtualKeyCode.V, "V"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.B, new MKeyInfo(KeyboardHook.VirtualKeyCode.B, "B"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.N, new MKeyInfo(KeyboardHook.VirtualKeyCode.N, "N"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.M, new MKeyInfo(KeyboardHook.VirtualKeyCode.M, "M"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Comma, new MKeyInfo(KeyboardHook.VirtualKeyCode.Comma, ","));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Period, new MKeyInfo(KeyboardHook.VirtualKeyCode.Period, "."));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.Slash, new MKeyInfo(KeyboardHook.VirtualKeyCode.Slash, "/"));
        _keyMap.Add(KeyboardHook.VirtualKeyCode.RShiftKey, new MKeyInfo(KeyboardHook.VirtualKeyCode.RShiftKey, "Shift"));
    }

    /// <summary>
    /// 绑定控件DataContext到KeyInfo
    /// </summary>
    private void BindKeyControls()
    {
        // 功能键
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

        // 数字/符号键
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

        // 字母/符号键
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
        btnEnter.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.Enter];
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
        btnRShift.DataContext = _keyMap[KeyboardHook.VirtualKeyCode.RShiftKey];
    }

    /// <summary>
    /// 初始化键盘钩子并订阅事件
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
                        _keyMap[e.Key].PressCount += 1;
                        _totalPressCount += 1;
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
    /// 窗口关闭时释放钩子资源
    /// </summary>
    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _keyboardHook?.Dispose();
        SaveCurrentData();
    }

    private async void ButtonBase_OnClick(object sender, RoutedEventArgs e)
    {
        SaveCurrentData();
        Alert.Text = "数据已保存！";
        await Task.Delay(1000);
        Alert.Text = String.Empty;
    }
    
    private Brush MapColor(int count)
    {
        return new SolidColorBrush(Color.FromArgb(0,(byte)count, 0, 0));
    }
}