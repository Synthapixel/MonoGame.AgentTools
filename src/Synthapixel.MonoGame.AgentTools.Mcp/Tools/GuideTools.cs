using System.ComponentModel;
using System.Reflection;
using ModelContextProtocol.Server;

namespace Synthapixel.MonoGame.AgentTools.Mcp.Tools;

/// <summary>Long-form guidance, loaded on demand so the always-loaded server instructions stay short.</summary>
[McpServerToolType]
internal sealed class GuideTools
{
    private const string ResourcePrefix = "Synthapixel.MonoGame.AgentTools.Mcp.Guide.";

    private static readonly Lazy<SortedDictionary<string, string>> Topics = new(Load);

    /// <summary>
    /// This server's package version, which the guides give for the library's package reference, since the
    /// server refuses a library on another minor version: the informational version without its commit.
    /// </summary>
    internal static string PackageVersion { get; } =
        (typeof(GuideTools).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    [McpServerTool(Name = "guide", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Explains Synthapixel.MonoGame.AgentTools in depth. Call without a topic to list the topics.")]
    public static string Guide([Description("Topic name, from the list returned without one.")] string? topic = null)
    {
        if (topic is not null && Topics.Value.TryGetValue(topic.Trim().ToLowerInvariant(), out var text))
            return text;
        var list = string.Join('\n', Topics.Value.Select(t => $"- {t.Key}: {Summary(t.Value)}"));
        return (topic is null ? "" : $"No topic '{topic}'. ") + "Topics:\n" + list;
    }

    /// <summary>The first line after the title.</summary>
    private static string Summary(string text) =>
        text.Split('\n').Select(l => l.Trim()).Skip(1).FirstOrDefault(l => l.Length > 0) ?? "";

    private static SortedDictionary<string, string> Load()
    {
        var assembly = typeof(GuideTools).Assembly;
        var topics = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            var topic = name[ResourcePrefix.Length..^".md".Length];
            topics[topic] = reader.ReadToEnd().ReplaceLineEndings("\n").Replace("{{version}}", PackageVersion, StringComparison.Ordinal);
        }
        return topics;
    }
}
