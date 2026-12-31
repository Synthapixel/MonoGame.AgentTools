using System.Text.Json.Serialization;

namespace Synthapixel.MonoGame.AgentTools.Diagnostics;

/// <summary>
/// The types the tools read and write as JSON, compiled in rather than looked up by reflection, which a game
/// with <c>PublishTrimmed</c> or <c>PublishAot</c> turns off in all its builds. A value of any other type in a
/// <see cref="ReportInfo"/> section fails there, so add its type here.
/// </summary>
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(int[]))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(Dictionary<string, object>[]))]
internal sealed partial class JsonTypes : JsonSerializerContext;
