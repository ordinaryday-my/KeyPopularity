using System.ComponentModel;
using System.Windows.Media;

namespace VirtualKeyBoard;
using Core;

/// <summary>
/// 键盘按键数据模型
/// </summary>
public class MKeyInfo : INotifyPropertyChanged
{
    private bool _isPressed = false;
    private int _pressCount = 0;
    private Brush _color = Brushes.Transparent;
    private Brush? _prevBackground = null;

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
            if(value == true) BackgroundColor = new SolidColorBrush(Color.FromRgb(100, 23, 190));
            else BackgroundColor = _prevBackground!;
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
            BackgroundColor = MapColor(_pressCount);
        }
    }
    
    /// <summary>
    /// 按键颜色（根据按下次数变化）
    /// </summary>
    public Brush BackgroundColor
    {
        get => _color;
        set
        {
            _color = value;
            OnPropertyChanged(nameof(BackgroundColor));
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

    public void UpdateColor()
    {
        BackgroundColor = MapColor(PressCount);
    }
    
    private static Brush MapColor(int count)
    {
        // 1. 计数≤0：完全透明（无颜色）
        if (count <= 0)
        {
            return Brushes.Transparent;
        }

        // 2. 定义Alpha渐变上限：超过100次后Alpha不再增加（避免完全不透明）
        const int maxCount = 100;
        int clampedCount = Math.Min(count, maxCount);

        // 3. 固定RGB为暖橙色（始终是彩色，无黑色）
        const byte targetRed = 220;    // 主色：橙红
        const byte targetGreen = 100;  // 辅助色：中和红色
        const byte targetBlue = 50;    // 点缀色：增加层次

        // 4. 核心：Alpha随count线性增长（0→200），实现“由浅入深”
        // count=1 → Alpha=2（几乎透明）；count=100 → Alpha=200（明显但不刺眼）
        byte alpha = (byte)(clampedCount * 2); 

        // 5. 生成颜色（RGB固定，仅Alpha渐变）
        return new SolidColorBrush(Color.FromArgb(alpha, targetRed, targetGreen, targetBlue));
    }
}