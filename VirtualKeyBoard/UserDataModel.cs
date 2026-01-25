using Core;

namespace VirtualKeyBoard;

public class UserDataModel
{
    /// <summary>
    /// 每个按键的按下次数（键：虚拟键码，值：次数）
    /// </summary>
    public Dictionary<KeyboardHook.VirtualKeyCode, int> KeyPressCounts { get; set; } = new Dictionary<KeyboardHook.VirtualKeyCode, int>();

    /// <summary>
    /// 总按下次数
    /// </summary>
    public int TotalPressCount { get; set; } = 0;

    /// <summary>
    /// 最后保存时间
    /// </summary>
    public DateTime LastSaveTime { get; set; } = DateTime.Now;
}