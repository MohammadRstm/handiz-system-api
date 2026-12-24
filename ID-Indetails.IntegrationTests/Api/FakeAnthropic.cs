using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Stands in for the Anthropic Messages API: answers each call with the next scripted response and keeps every request
/// body, so tests can check what Proton sent (tools offered, tool results) without calling a paid service. A request
/// with <c>"stream": true</c> gets the same response as Server-Sent Events, the way the real API streams it. The calls
/// that look after a chat between questions (counting its tokens, summarising it) are kept and answered apart, so they
/// never take a scripted answer.
/// </summary>
public sealed class FakeAnthropic : HttpMessageHandler
{
    private readonly ConcurrentQueue<(HttpStatusCode Status, string Body, TaskCompletionSource? Gate, int Sent)> _responses = new();

    private readonly ConcurrentQueue<(HttpStatusCode Status, string Body, TaskCompletionSource? Gate)> _summaries = new();

    public List<JsonNode> Requests { get; } = [];

    /// <summary>The provider features each of <see cref="Requests"/> asked for in its header; null when none.</summary>
    public List<string?> Features { get; } = [];

    /// <summary>Requests to summarise a chat, with the features each asked for.</summary>
    public ConcurrentQueue<(JsonNode Body, string? Features)> SummaryRequests { get; } = new();

    /// <summary>What Proton's instructions and tools count as, on their own.</summary>
    public const int OwnTokens = 1_000;

    /// <summary>What a whole chat counts as when it is counted, instructions and tools included.</summary>
    public int CountedTokens { get; set; } = OwnTokens;

    /// <summary>A summary the model writes when asked for one. With a gate, it takes until that opens.</summary>
    public void Summarise(string words, TaskCompletionSource? gate = null) => _summaries.Enqueue((HttpStatusCode.OK, JsonSerializer.Serialize(new
    {
        id = "msg_summary",
        type = "message",
        role = "assistant",
        model = "claude-haiku-5-5",
        content = new[] { new { type = "compaction", content = words, encrypted_content = "signed:" + words } },
        stop_reason = "compaction",
        stop_sequence = (string?)null,
        usage = new
        {
            input_tokens = 0,
            output_tokens = 0,
            cache_creation_input_tokens = 0,
            cache_read_input_tokens = 0,
            iterations = new[] { new { type = "compaction", input_tokens = 2_000, output_tokens = 500, cache_creation_input_tokens = 0, cache_read_input_tokens = 30_000 } },
        },
    }), gate));

    public void Reset()
    {
        _responses.Clear();
        _summaries.Clear();
        SummaryRequests.Clear();
        CountedTokens = OwnTokens;
        lock (Requests)
        {
            Requests.Clear();
            Features.Clear();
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

    /// <summary>A finished answer whose call was billed for this many input tokens, however long its chat is.</summary>
    public static string BilledAt(int inputTokens, params object[] blocks) => Message("end_turn", blocks, inputTokens);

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
        var asked = JsonNode.Parse(body)!;
        var features = request.Headers.TryGetValues("anthropic-beta", out var values) ? string.Join(",", values) : null;
        if (request.RequestUri!.AbsolutePath.EndsWith("/count_tokens", StringComparison.Ordinal))
        {
            // Proton's own part is counted with a chat of one full stop
            var own = asked["messages"]!.AsArray() is [{ } only] && only["content"]!.ToJsonString() == "\".\"";
            return Json(HttpStatusCode.OK, $$"""{"input_tokens":{{(own ? OwnTokens : CountedTokens)}}}""");
        }

        if (asked["compaction"] is not null)
        {
            SummaryRequests.Enqueue((asked, features));
            if (!_summaries.TryDequeue(out var summary))
            {
                return Json((HttpStatusCode)529, """{"type":"error","error":{"type":"overloaded_error","message":"compaction_unavailable"}}""");
            }

            if (summary.Gate is not null)
            {
                await summary.Gate.Task.WaitAsync(cancellationToken);
            }

            return Json(summary.Status, summary.Body);
        }

        lock (Requests)
        {
            Requests.Add(asked);
            Features.Add(features);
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

    private static HttpResponseMessage Json(HttpStatusCode status, string body)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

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
