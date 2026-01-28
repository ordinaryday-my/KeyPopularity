using System.ComponentModel;
using System.Windows.Media;
using Core;

namespace VirtualKeyBoard;

/// <summary>
///     键盘按键数据模型
/// </summary>
public sealed class MKeyInfo : INotifyPropertyChanged
{
    // 存储初始/非按下状态的基础色（用于相对比例映射）
    private readonly Brush _defaultBaseBrush = Brushes.Transparent;
    
    private IEnumerable<MKeyInfo> _otherKeys = [];

    public MKeyInfo(string displayText)
    {
        DisplayText = displayText;
        IsPressed = false;
    }

    /// <summary>
    ///     虚拟键码
    /// </summary>
    public KeyboardHook.VirtualKeyCode VirtualKey { get; set; }

    /// <summary>
    ///     按键显示文本
    /// </summary>
    // ReSharper disable once UnusedAutoPropertyAccessor.Global
    public string DisplayText { get; set; }

    /// <summary>
    ///     是否被按下（用于绑定UI高亮）
    /// </summary>
    public bool IsPressed
    {
        get;
        set
        {
            field = value;
            BackgroundColor = value ? new SolidColorBrush(Color.FromRgb(100, 23, 190)) : MapColor(PressCount);
            OnPropertyChanged(nameof(IsPressed));
        }
    }

    /// <summary>
    ///     按下次数
    /// </summary>
    public ulong PressCount
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(PressCount));
            BackgroundColor = MapColor(field);
        }
    }

    /// <summary>
    ///     按键颜色（根据按下次数变化）
    /// </summary>
    public Brush BackgroundColor
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(BackgroundColor));
        }
    } = Brushes.Transparent;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    ///     累加按下次数
    /// </summary>
    public void IncrementPressCount()
    {
        PressCount++;
    }

    /// <summary>
    ///     重置按下次数
    /// </summary>
    public void ResetPressCount()
    {
        PressCount = 0;
    }

    public void UpdateColor()
    {
        BackgroundColor = MapColor(PressCount);
    }

    /// <summary>
    ///     设置其他按键集合（用于计算相对比例）
    /// </summary>
    /// <param name="otherKeys">所有按键的集合（包含自身）</param>
    public void SetOtherKeys(IEnumerable<MKeyInfo> otherKeys)
    {
        _otherKeys = otherKeys;
        
        // 设置集合后，立即更新当前按键的颜色
        UpdateColor();
    }

    /// <summary>
    ///     核心逻辑：基于相对计数比例映射颜色（非静态，依赖_otherKeys）
    /// </summary>
    /// <param name="currentCount">当前按键的计数</param>
    /// <returns>按相对比例生成的颜色</returns>
    private Brush MapColor(ulong currentCount)
    {
        // 1. 计数≤0：透明
        if (currentCount <= 0)
        {
            return _defaultBaseBrush;
        }

        // 2. 获取所有按键的计数（包含自身），过滤掉≤0的无效值
        var allValidCounts = _otherKeys.Select(k => k.PressCount)
            .Where(c => c > 0)
            .ToList();

        // 3. 无有效计数时，返回浅底色
        if (!allValidCounts.Any())
        { 
            return new SolidColorBrush(Color.FromArgb(10, 220, 100, 50));
        }

        // 4. 计算全局最大计数（作为100%比例的基准）
        ulong maxCount = allValidCounts.Max();
        if (maxCount == 0)
        {
            return _defaultBaseBrush;
        }

        // 5. 计算当前按键的相对比例（0~1）
        double ratio = (double)currentCount / maxCount;

        // 6. 颜色映射：
        // - 色相：暖橙色系（220,100,50），保证视觉醒目
        // - Alpha：比例越高，透明度越低（颜色越深），范围20~255（最深完全不透明）
        // - 让比例0.1以下也有明显颜色，比例1时颜色最深
        byte alpha = (byte)(Math.Min(ratio * 300, 255)); // 放大比例，让浅值也有颜色
        if (alpha < 20) alpha = 20; // 最低透明度，避免几乎看不见
        
        ulong red = (ulong)(200 + ratio * 55); // 200→255
        ulong green = (ulong)(150 - ratio * 100); // 150→50
        ulong blue = (ulong)(50 - ratio * 50); // 50→0
        return new SolidColorBrush(Color.FromArgb(alpha, (byte)red, (byte)green, (byte)blue));
    }

}