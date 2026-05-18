using System.Text.Json.Serialization;
using Core;

namespace VirtualKeyBoard;

/// <summary>
///     编译时生成的 JSON 序列化代码（源生成器）
///     零反射、零运行时开销、AOT 兼容
/// </summary>
[JsonSerializable(typeof(UserDataModel))]
[JsonSerializable(typeof(Dictionary<KeyboardHook.VirtualKeyCode, ulong>))]
[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true
)]
public partial class MyJsonContext : JsonSerializerContext
{
}
