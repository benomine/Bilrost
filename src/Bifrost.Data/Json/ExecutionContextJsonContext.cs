using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bifrost.Data;

/// <summary>
/// Source-generated (AOT-friendly) metadata for <see cref="JsonExecutionContextSerializer"/>.
/// Declared top-level so the source generator can emit the partial members; the wire format
/// itself is produced by <see cref="ExecutionContextJsonConverter"/>, so no reflective metadata
/// is used for <see cref="ExecutionContext"/> members.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(ExecutionContext))]
internal partial class ExecutionContextJsonContext : JsonSerializerContext
{
}