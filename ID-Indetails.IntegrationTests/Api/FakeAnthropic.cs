using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Stands in for the Anthropic Messages API: answers each call with the next scripted response and keeps every request
/// body, so tests can check what Proton sent (tools offered, tool results) without calling a paid service. A request
/// with <c>"stream": true</c> gets the same response as Server-Sent Events, the way the real API streams it.
/// </summary>
public sealed class FakeAnthropic : HttpMessageHandler
{
    private readonly ConcurrentQueue<(HttpStatusCode Status, string Body, TaskCompletionSource? Gate, int Sent)> _responses = new();

    public List<JsonNode> Requests { get; } = [];

    public void Reset()
    {
        _responses.Clear();
        lock (Requests)
        {
            Requests.Clear();
        }
    }

    public void Reply(params string[] responses)
    {
        foreach (var response in responses)
        {
            _responses.Enqueue((HttpStatusCode.OK, response, null, 0));
        }
    }

    public void Fail(HttpStatusCode status) => _responses.Enqueue((status, """{"type":"error","error":{"type":"api_error","message":"boom"}}""", null, 0));

    /// <summary>A response that waits until the returned gate opens, or the call is cancelled (the person pressed Stop).</summary>
    public TaskCompletionSource Hold(string response)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses.Enqueue((HttpStatusCode.OK, response, gate, 0));
        return gate;
    }

    /// <summary>
    /// A streamed response that sends its opening event (with the input usage) at once and the rest only when the
    /// returned gate opens: an answer stopped part-way, after the provider had started billing it.
    /// </summary>
    /// <param name="events">How many events go out at once: 1 is the opening alone, 3 the first half of a reply's text too.</param>
    public TaskCompletionSource HoldAfterStart(string response, int events = 1)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses.Enqueue((HttpStatusCode.OK, response, gate, events));
        return gate;
    }

    /// <summary>What the app told the model in its own voice at the end of request <paramref name="index"/>; null when it said nothing.</summary>
    public string? Notice(int index)
        => Requests[index]["messages"]!.AsArray().Last() is { } last && last["role"]!.GetValue<string>() == "system"
            ? last["content"]!.AsArray().Single()!["text"]!.GetValue<string>()
            : null;

    /// <summary>Request <paramref name="index"/> could only be answered in words.</summary>
    public bool OnlyWords(int index) => Requests[index]["tool_choice"]?["type"]?.GetValue<string>() == "none";

    /// <summary>The tool names offered in request <paramref name="index"/>.</summary>
    public IReadOnlyList<string> ToolsOffered(int index)
        => Requests[index]["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();

    /// <summary>The tool results the last message of request <paramref name="index"/> carries, before any notice from the app after them.</summary>
    public IReadOnlyList<JsonNode> ToolResults(int index)
        => Requests[index]["messages"]!.AsArray().Last(m => m!["role"]!.GetValue<string>() != "system")!["content"]!.AsArray()
            .Where(b => b!["type"]!.GetValue<string>() == "tool_result")
            .Select(b => b!)
            .ToList();

    public static string ToolUse(string name, object input, string id = "toolu_1")
        => Message("tool_use", new { type = "tool_use", id, name, input });

    /// <param name="inputTokens">What the request "cost" in input tokens, to test limits on a conversation's size.</param>
    public static string Text(string text, int inputTokens = 1200) => Message("end_turn", new { type = "text", text }, inputTokens);

    /// <summary>A response made of several blocks, in order (for example the server's own tool search before a tool call).</summary>
    public static string Blocks(string stopReason, params object[] blocks) => Message(stopReason, blocks);

    /// <summary>A tool call the output limit cut off: streamed, its input arrives as <paramref name="partialJson"/> only.</summary>
    public static object CutToolUse(string name, string partialJson, string id = "toolu_cut")
        => new { type = "tool_use", id, name, input = new { }, partial_json = partialJson };

    private static string Message(string stopReason, object content, int inputTokens = 1200) => Message(stopReason, new[] { content }, inputTokens);

    private static string Message(string stopReason, object[] content, int inputTokens = 1200) => JsonSerializer.Serialize(new
    {
        id = "msg_" + Guid.NewGuid().ToString("N")[..12],
        type = "message",
        role = "assistant",
        model = "claude-haiku-5-5",
        content,
        stop_reason = stopReason,
        stop_sequence = (string?)null,
        usage = new { input_tokens = inputTokens, output_tokens = 80, cache_creation_input_tokens = 0, cache_read_input_tokens = 400 },
    });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add(JsonNode.Parse(body)!);
        }

        var (status, response, gate, sent) = _responses.TryDequeue(out var next)
            ? next
            : (HttpStatusCode.InternalServerError, """{"type":"error","error":{"type":"api_error","message":"no scripted response"}}""", null, 0);
        var streamed = status == HttpStatusCode.OK && JsonNode.Parse(body)?["stream"]?.GetValue<bool>() == true;
        if (gate is not null && sent > 0 && streamed)
        {
            var events = Sse(response);
            var opening = 0;
            for (var i = 0; i < sent; i++)
            {
                opening = events.IndexOf("\n\n", opening, StringComparison.Ordinal) + 2;
            }

            return new HttpResponseMessage(status) { Content = new HeldStreamContent(events[..opening], events[opening..], gate) };
        }

        if (gate is not null)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        return new HttpResponseMessage(status)
        {
            Content = streamed
                ? new StringContent(Sse(response), Encoding.UTF8, "text/event-stream")
                : new StringContent(response, Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>A whole message as the stream of events the API sends for it: text and tool input arrive in pieces.</summary>
    private static string Sse(string messageJson)
    {
        var message = JsonNode.Parse(messageJson)!.AsObject();
        var content = message["content"]!.AsArray();
        var events = new StringBuilder();
        void Event(string type, JsonObject data)
        {
            data["type"] = type;
            events.Append($"event: {type}\ndata: {data.ToJsonString()}\n\n");
        }

        static IEnumerable<string> Halves(string text) => text.Length < 2 ? [text] : [text[..(text.Length / 2)], text[(text.Length / 2)..]];

        var start = message.DeepClone().AsObject();
        start["content"] = new JsonArray();
        start["stop_reason"] = null;
        Event("message_start", new JsonObject { ["message"] = start });
        for (var i = 0; i < content.Count; i++)
        {
            var block = content[i]!.AsObject();
            switch (block["type"]!.GetValue<string>())
            {
                case "text":
                    Event("content_block_start", new JsonObject { ["index"] = i, ["content_block"] = new JsonObject { ["type"] = "text", ["text"] = "" } });
                    foreach (var piece in Halves(block["text"]!.GetValue<string>()))
                    {
                        Event("content_block_delta", new JsonObject { ["index"] = i, ["delta"] = new JsonObject { ["type"] = "text_delta", ["text"] = piece } });
                    }

                    break;
                case "tool_use" or "server_tool_use":
                    var opening = block.DeepClone().AsObject();
                    opening["input"] = new JsonObject();
                    opening.Remove("partial_json");
                    Event("content_block_start", new JsonObject { ["index"] = i, ["content_block"] = opening });
                    foreach (var piece in Halves(block["partial_json"]?.GetValue<string>() ?? block["input"]!.ToJsonString()))
                    {
                        Event("content_block_delta", new JsonObject { ["index"] = i, ["delta"] = new JsonObject { ["type"] = "input_json_delta", ["partial_json"] = piece } });
                    }

                    break;
                case "thinking":
                    Event("content_block_start", new JsonObject { ["index"] = i, ["content_block"] = new JsonObject { ["type"] = "thinking", ["thinking"] = "", ["signature"] = "" } });
                    Event("content_block_delta", new JsonObject { ["index"] = i, ["delta"] = new JsonObject { ["type"] = "thinking_delta", ["thinking"] = block["thinking"]!.GetValue<string>() } });
                    Event("content_block_delta", new JsonObject { ["index"] = i, ["delta"] = new JsonObject { ["type"] = "signature_delta", ["signature"] = block["signature"]!.GetValue<string>() } });
                    break;
                default:
                    Event("content_block_start", new JsonObject { ["index"] = i, ["content_block"] = block.DeepClone() });
                    break;
            }

            Event("content_block_stop", new JsonObject { ["index"] = i });
        }

        Event("message_delta", new JsonObject
        {
            ["delta"] = new JsonObject { ["stop_reason"] = message["stop_reason"]!.DeepClone(), ["stop_sequence"] = null },
            ["usage"] = new JsonObject { ["output_tokens"] = message["usage"]!["output_tokens"]!.DeepClone() },
        });
        Event("message_stop", new JsonObject());
        return events.ToString();
    }

    /// <summary>A body read as it arrives: the opening part at once, the rest once the gate opens (or never, past 30 s).</summary>
    private sealed class HeldStreamContent : HttpContent
    {
        private readonly System.IO.Pipelines.Pipe _pipe = new();

        public HeldStreamContent(string opening, string rest, TaskCompletionSource gate)
        {
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/event-stream") { CharSet = "utf-8" };
            _ = WriteAsync(opening, rest, gate);
        }

        private async Task WriteAsync(string opening, string rest, TaskCompletionSource gate)
        {
            await _pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(opening));
            try
            {
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(30));
                await _pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(rest));
            }
            catch (TimeoutException)
            {
                // nobody opened it: the reader has long gone
            }

            await _pipe.Writer.CompleteAsync();
        }

        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult(_pipe.Reader.AsStream());

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => _pipe.Reader.AsStream().CopyToAsync(stream);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
