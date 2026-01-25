using System.ComponentModel;

namespace VirtualKeyBoard;
using Core;

/// <summary>
/// 键盘按键数据模型
/// </summary>
public class MKeyInfo : INotifyPropertyChanged
{
    private bool _isPressed = false;
    private int _pressCount = 0;

    /// <summary>
    /// 虚拟键码
    /// </summary>
    public KeyboardHook.VirtualKeyCode VirtualKey { get; set; }

    /// <summary>
    /// 按键显示文本
    /// </summary>
    public string DisplayText { get; set; }

    /// <summary>
    /// 是否被按下（用于绑定UI高亮）
    /// </summary>
    public bool IsPressed
    {
        get => _isPressed;
        set
        {
            _isPressed = value;
            OnPropertyChanged(nameof(IsPressed));
        }
    }

    /// <summary>
    /// 按下次数
    /// </summary>
    public int PressCount
    {
        get => _pressCount;
        set
        {
            _pressCount = value;
            OnPropertyChanged(nameof(PressCount));
        }
    }
    
    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public MKeyInfo(KeyboardHook.VirtualKeyCode virtualKey, string displayText)
    {
        VirtualKey = virtualKey;
        DisplayText = displayText;
        IsPressed = false;
    }
    
    /// <summary>
    /// 累加按下次数
    /// </summary>
    public void IncrementPressCount()
    {
        PressCount++;
    }

    /// <summary>
    /// 重置按下次数
    /// </summary>
    public void ResetPressCount()
    {
        PressCount = 0;
    }
}