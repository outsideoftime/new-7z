using System.Text.Json.Serialization;
namespace New7z.App;
[JsonSerializable(typeof(UserSettings))]
[JsonSerializable(typeof(ShellRequest))]
[JsonSerializable(typeof(SharedTask))]
[JsonSerializable(typeof(Dictionary<string,string>))]
[JsonSerializable(typeof(List<PasswordRecord>))]
internal partial class AppJsonContext:JsonSerializerContext;
