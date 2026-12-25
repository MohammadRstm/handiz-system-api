using System.Text;
using System.Text.Json;
using Anthropic.Models.Messages;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>A chat in plain words, for a model that reads it from outside: who said what, every lookup and what it returned. Never the model's reasoning.</summary>
public static class ProtonTranscript
{
    /// <summary>In characters: under the everyday model's dearer rate for long prompts.</summary>
    public const int MaxLength = 200_000;

    /// <summary>The oldest messages are left out of a chat longer than <see cref="MaxLength"/>.</summary>
    public static string Write(IReadOnlyList<MessageParam> messages)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var parts = messages.Select(m => PartOf(JsonSerializer.SerializeToElement(m), names)).Where(p => p.Length > 0).ToList();
        var (from, length) = (parts.Count, 0);
        while (from > 0 && length + parts[from - 1].Length <= MaxLength)
        {
            length += parts[--from].Length;
        }

        return (from > 0 ? "(An earlier part of the chat is left out.)\n" : "") + string.Join('\n', parts.Skip(from));
    }

    private static string PartOf(JsonElement message, Dictionary<string, string> names)
    {
        var role = message.GetProperty("role").GetString();
        var content = message.GetProperty("content");
        // the app's own notices to the model (that its lookups are over) say nothing of the answer
        if (role == "system")
        {
            return "";
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            return $"{role!.ToUpperInvariant()}: {content.GetString()}";
        }

        var part = new StringBuilder();
        foreach (var block in content.EnumerateArray())
        {
            var line = block.GetProperty("type").GetString() switch
            {
                "text" => $"{role!.ToUpperInvariant()}: {block.GetProperty("text").GetString()}",
                "tool_use" => Called(block, names),
                "tool_result" => $"RESULT of {names.GetValueOrDefault(block.GetProperty("tool_use_id").GetString()!, "a lookup")}: {ResultOf(block)}",
                _ => null,
            };
            if (line is not null)
            {
                part.Append(part.Length > 0 ? "\n" : "").Append(line);
            }
        }

        return part.ToString();
    }

    private static string Called(JsonElement call, Dictionary<string, string> names)
    {
        var name = call.GetProperty("name").GetString()!;
        names[call.GetProperty("id").GetString()!] = name;
        return $"LOOKUP {name} {call.GetProperty("input").GetRawText()}";
    }

    private static string? ResultOf(JsonElement result)
        => !result.TryGetProperty("content", out var content) ? null
            : content.ValueKind == JsonValueKind.String ? content.GetString()
            : string.Join('\n', content.EnumerateArray().Select(b => b.TryGetProperty("text", out var text) ? text.GetString() : null).OfType<string>());
}
