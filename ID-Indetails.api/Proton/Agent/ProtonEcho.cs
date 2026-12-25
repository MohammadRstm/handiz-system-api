using System.Text.Json;
using Anthropic.Models.Messages;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// A model response as the next request must repeat it: every block, in order and unchanged — thinking with its
/// signature, the provider's own tool use and results (web search), and the tool calls Proton answers. The SDK has no
/// conversion from response blocks to request blocks, so each kind Proton can receive is rebuilt here; a kind it
/// doesn't know fails the question instead of being dropped, since a dropped block breaks the conversation.
/// </summary>
internal static class ProtonEcho
{
    /// <summary>Only the reply's text, for a reply that can't be repeated whole: its non-empty text blocks, in order.</summary>
    public static List<ContentBlockParam> TextOf(Message response)
    {
        var text = new List<ContentBlockParam>();
        foreach (var block in response.Content)
        {
            if (block.TryPickText(out var written) && !string.IsNullOrWhiteSpace(written.Text))
            {
                text.Add(new TextBlockParam { Text = written.Text });
            }
        }

        return text;
    }

    /// <summary>
    /// The model called one of the provider's own tools together with one of ours: the provider runs its part in the next
    /// call, and until then only the results of ours may follow.
    /// </summary>
    public static bool HasServerToolWaiting(Message response)
    {
        var waiting = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in response.Content)
        {
            if (block.TryPickServerToolUse(out var call))
            {
                waiting.Add(call.ID);
            }
            else if (block.Json.TryGetProperty("tool_use_id", out var answered) && answered.GetString() is { } id)
            {
                waiting.Remove(id);
            }
        }

        return waiting.Count > 0;
    }

    public static (List<ContentBlockParam> Assistant, List<ToolUseBlock> ToolUses) Of(Message response)
    {
        var assistant = new List<ContentBlockParam>();
        var toolUses = new List<ToolUseBlock>();
        foreach (var block in response.Content)
        {
            if (block.TryPickThinking(out var thinking))
            {
                assistant.Add(new ThinkingBlockParam { Thinking = thinking.Thinking, Signature = thinking.Signature });
            }
            else if (block.TryPickRedactedThinking(out var redacted))
            {
                assistant.Add(new RedactedThinkingBlockParam { Data = redacted.Data });
            }
            else if (block.TryPickText(out var text))
            {
                assistant.Add(new TextBlockParam { Text = text.Text });
            }
            else if (block.TryPickToolUse(out var toolUse))
            {
                assistant.Add(new ToolUseBlockParam { ID = toolUse.ID, Name = toolUse.Name, Input = toolUse.Input });
                toolUses.Add(toolUse);
            }
            else if (block.TryPickServerToolUse(out var serverToolUse))
            {
                assistant.Add(new ServerToolUseBlockParam { ID = serverToolUse.ID, Name = serverToolUse.Name.Raw(), Input = serverToolUse.Input });
            }
            else if (block.TryPickToolSearchToolResult(out var search))
            {
                assistant.Add(new ToolSearchToolResultBlockParam { ToolUseID = search.ToolUseID, Content = ContentOf(search.Content) });
            }
            // the provider's web search and fetch results, repeated as they came (same shape as a request block)
            else if (block.Json.GetProperty("type").GetString() == "web_search_tool_result")
            {
                assistant.Add(JsonSerializer.Deserialize<WebSearchToolResultBlockParam>(block.Json.GetRawText())!);
            }
            else if (block.Json.GetProperty("type").GetString() == "web_fetch_tool_result")
            {
                assistant.Add(JsonSerializer.Deserialize<WebFetchToolResultBlockParam>(block.Json.GetRawText())!);
            }
            else
            {
                throw new InvalidOperationException($"Proton received a {block.Json.GetProperty("type").GetString()} block it can't send back.");
            }
        }

        return (assistant, toolUses);
    }

    private static ToolSearchToolResultBlockParamContent ContentOf(ToolSearchToolResultBlockContent content)
    {
        if (content.TryPickToolSearchToolSearchResultBlock(out var result))
        {
            return new ToolSearchToolSearchResultBlockParam
            {
                ToolReferences = result.ToolReferences.Select(r => new ToolReferenceBlockParam { ToolName = r.ToolName }).ToList(),
            };
        }

        content.TryPickToolSearchToolResultError(out var error);
        return new ToolSearchToolResultErrorParam { ErrorCode = error!.ErrorCode };
    }
}
