using System.Text.Json;
using System.Text.Json.Serialization;
using PostDesk.Core.CodeGen;

namespace PostDesk.Core.Models;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ApiCollection))]
[JsonSerializable(typeof(List<ApiCollection>))]
[JsonSerializable(typeof(VariableEnvironment))]
[JsonSerializable(typeof(List<VariableEnvironment>))]
[JsonSerializable(typeof(RequestDefinition))]
[JsonSerializable(typeof(List<KeyValueItem>))]
[JsonSerializable(typeof(HttpResponseSnapshot))]
[JsonSerializable(typeof(PersistedTabEntry))]
[JsonSerializable(typeof(WorkspaceSession))]
[JsonSerializable(typeof(HistoryEntry))]
[JsonSerializable(typeof(CodeGenOptions))]
public partial class PostDeskJsonContext : JsonSerializerContext
{
}
