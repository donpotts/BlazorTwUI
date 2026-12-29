namespace BlazorTwUI.Services;

using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using BlazorTwUI.Models;

/// <summary>One server-sent event frame: the optional <c>event:</c> name and the joined <c>data:</c> lines.</summary>
public readonly record struct SseMessage(string? Event, string Data);

/// <summary>Incremental parser for <c>text/event-stream</c> (WHATWG server-sent events).</summary>
public static class SseParser
{
    public static async IAsyncEnumerable<SseMessage> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        string? eventName = null;
        var data = new StringBuilder();
        var hasData = false;

        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0)
            {
                // A blank line dispatches the frame. Frames without data (keep-alives) are dropped.
                if (hasData) yield return new SseMessage(eventName, data.ToString());
                eventName = null;
                data.Clear();
                hasData = false;
                continue;
            }

            if (line[0] == ':') continue; // comment / heartbeat

            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? "" : line[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];

            switch (field)
            {
                case "event": eventName = value; break;
                case "data":
                    if (hasData) data.Append('\n');
                    data.Append(value);
                    hasData = true;
                    break;
            }
        }
    }
}

/// <summary>
/// Maps AG-UI wire events (RUN_STARTED, TEXT_MESSAGE_CONTENT, TOOL_CALL_*, STATE_*, RUN_*) onto <see cref="AgUiEvent"/>.
/// Tool calls may carry two extension fields, <c>risk</c> and <c>requiresApproval</c>, which feed the approval gate.
/// </summary>
public sealed class AgUiWireMapper
{
    private readonly Dictionary<string, string> _state = new();
    private JsonObject _document = new();

    public IEnumerable<AgUiEvent> Map(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var type = Str(root, "type");

        switch (type)
        {
            case "RUN_STARTED":
                yield return new AgUiEvent(AgUiEventType.RunStarted, Id: Str(root, "runId"));
                break;

            case "TEXT_MESSAGE_CONTENT":
                yield return new AgUiEvent(AgUiEventType.TextDelta, Id: Str(root, "messageId"), Text: Str(root, "delta"));
                break;

            case "TOOL_CALL_START":
                yield return new AgUiEvent(
                    AgUiEventType.ToolCallStart,
                    Str(root, "toolCallId"),
                    Str(root, "toolCallName") ?? Str(root, "toolName"),
                    Risk: ParseRisk(Str(root, "risk")),
                    RequiresApproval: TryProperty(root, "requiresApproval", out var ra) && ra.ValueKind == JsonValueKind.True);
                break;

            case "TOOL_CALL_ARGS":
                yield return new AgUiEvent(AgUiEventType.ToolCallArgs, Str(root, "toolCallId"), Text: Str(root, "delta") ?? Str(root, "toolArgsJson"));
                break;

            case "APPROVAL_REQUIRED":
                yield return new AgUiEvent(AgUiEventType.ApprovalRequired, Str(root, "toolCallId"),
                    Str(root, "toolName"), Str(root, "toolArgsJson"), RequiresApproval: true);
                break;

            case "TOOL_CALL_END":
                yield return new AgUiEvent(AgUiEventType.ToolCallEnd, Str(root, "toolCallId"));
                break;

            case "TOOL_CALL_RESULT":
                yield return new AgUiEvent(AgUiEventType.ToolCallResult, Str(root, "toolCallId"), Text: Str(root, "content") ?? Str(root, "toolResultJson"));
                break;

            case "STATE_SNAPSHOT":
                if (!(TryProperty(root, "snapshot", out var snap) || TryProperty(root, "stateSnapshot", out snap)) ||
                    snap.ValueKind != JsonValueKind.Object)
                    throw new InvalidOperationException("The agent sent an invalid state snapshot.");
                _document = JsonNode.Parse(snap.GetRawText())!.AsObject();
                _state.Clear();
                var changed = new Dictionary<string, string>();
                foreach (var p in snap.EnumerateObject())
                    Apply(changed, p.Name, p.Value);
                yield return new AgUiEvent(AgUiEventType.StateSnapshot, State: changed);
                break;

            case "STATE_DELTA":
                if (!TryProperty(root, "delta", out var ops) || ops.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException("The agent sent an invalid state delta.");
                var working = (JsonObject)_document.DeepClone();
                var state = new Dictionary<string, string>(_state);
                var updates = new Dictionary<string, string>();
                var removed = new HashSet<string>();
                foreach (var op in ops.EnumerateArray())
                {
                    var key = ApplyPatch(working, op);
                    if (!working.TryGetPropertyValue(key, out var updated))
                    {
                        state.Remove(key);
                        updates.Remove(key);
                        removed.Add(key);
                    }
                    else
                    {
                        removed.Remove(key);
                        var text = StateText(updated);
                        if (!state.TryGetValue(key, out var old) || old != text)
                        {
                            state[key] = text;
                            updates[key] = text;
                        }
                    }
                }
                _document = working;
                _state.Clear();
                foreach (var entry in state) _state.Add(entry.Key, entry.Value);
                if (updates.Count > 0 || removed.Count > 0)
                    yield return new AgUiEvent(AgUiEventType.StateDelta, State: updates) { RemovedStateKeys = removed.ToArray() };
                break;

            case "RUN_FINISHED":
                yield return new AgUiEvent(AgUiEventType.RunFinished);
                break;

            case "RUN_ERROR":
                yield return new AgUiEvent(AgUiEventType.RunError, Text: Str(root, "message") ?? Str(root, "delta"));
                break;

                // TEXT_MESSAGE_START/END, STEP_*, RAW, CUSTOM carry nothing this UI renders.
        }
    }

    private static string ApplyPatch(JsonObject document, JsonElement op)
    {
        var kind = Str(op, "op");
        var path = Str(op, "path");
        if (kind is not ("add" or "replace" or "remove") || path is null || !path.StartsWith('/'))
            throw new InvalidOperationException("The agent sent an unsupported state patch.");

        var parts = path[1..].Split('/').Select(DecodePointer).ToArray();
        JsonNode? parent = document;
        foreach (var part in parts[..^1])
        {
            parent = parent switch
            {
                JsonObject obj when obj.TryGetPropertyValue(part, out var child) => child,
                JsonArray array => array[ArrayIndex(part, array.Count, false)],
                _ => null
            };
            if (parent is null) throw new InvalidOperationException("The agent sent an invalid state patch path.");
        }

        JsonNode? value = null;
        if (kind != "remove")
        {
            if (!TryProperty(op, "value", out var input))
                throw new InvalidOperationException("The agent sent a state patch without a value.");
            value = JsonNode.Parse(input.GetRawText());
        }

        var leaf = parts[^1];
        if (parent is JsonObject target)
        {
            if (kind != "add" && !target.ContainsKey(leaf))
                throw new InvalidOperationException("The agent sent an invalid state patch path.");
            if (kind == "remove") target.Remove(leaf);
            else target[leaf] = value;
        }
        else if (parent is JsonArray array)
        {
            var index = ArrayIndex(leaf, array.Count, kind == "add");
            if (kind == "remove") array.RemoveAt(index);
            else if (kind == "add") array.Insert(index, value);
            else array[index] = value;
        }
        else throw new InvalidOperationException("The agent sent an invalid state patch path.");

        return parts[0];
    }

    private static string DecodePointer(string part)
    {
        for (var i = 0; i < part.Length; i++)
            if (part[i] == '~' && (++i >= part.Length || part[i] is not ('0' or '1')))
                throw new InvalidOperationException("The agent sent an invalid state patch path.");
        return part.Replace("~1", "/").Replace("~0", "~");
    }

    private static int ArrayIndex(string part, int count, bool allowEnd)
    {
        if (allowEnd && part == "-") return count;
        if (part.Length == 0 || (part.Length > 1 && part[0] == '0') ||
            part.Any(c => c is < '0' or > '9') ||
            !int.TryParse(part, out var index) || index >= count + (allowEnd ? 1 : 0))
            throw new InvalidOperationException("The agent sent an invalid state patch array index.");
        return index;
    }

    private static string StateText(JsonNode? value) => value?.GetValueKind() switch
    {
        JsonValueKind.String => value.GetValue<string>(),
        JsonValueKind.True => bool.TrueString,
        JsonValueKind.False => bool.FalseString,
        _ => value?.ToJsonString() ?? ""
    };

    private void Apply(Dictionary<string, string> changed, string key, JsonElement value)
    {
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.ToString();
        if (_state.TryGetValue(key, out var existing) && existing == text) return;
        _state[key] = text;
        changed[key] = text;
    }

    private static string? Str(JsonElement e, string name) =>
        TryProperty(e, name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool TryProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
        value = default;
        return false;
    }

    private static ToolRisk ParseRisk(string? risk) => risk?.ToLowerInvariant() switch
    {
        "high" => ToolRisk.High,
        "medium" => ToolRisk.Medium,
        _ => ToolRisk.Low
    };
}

public sealed class SseAgentTransportOptions
{
    /// <summary>Endpoint that accepts the run request and answers with <c>text/event-stream</c>.</summary>
    public string RunUrl { get; set; } = "";

    /// <summary>
    /// Where human approval decisions are posted. The server holds the stream open at a gated tool call until it
    /// receives the decision here. Null means decisions are not reported (read-only agents).
    /// </summary>
    public string? DecisionUrl { get; set; }

    /// <summary>Optional thread to continue; sent so the server can keep conversation context.</summary>
    public string? ThreadId { get; set; }

    /// <summary>Use the CoachKit prompt and approval contract rather than the standard AG-UI request shape.</summary>
    public bool CoachKit { get; set; }
}

/// <summary>
/// Live AG-UI transport: POSTs the prompt and shared state, reads the SSE stream, and reports approval decisions
/// back so the server can continue the run. Plug it in with DI in place of <see cref="SimulatedAgentTransport"/>.
/// </summary>
public sealed class SseAgentTransport : IAgentTransport
{
    private readonly HttpClient _http;
    private readonly SseAgentTransportOptions _options;

    public SseAgentTransport(HttpClient http, SseAgentTransportOptions options)
    {
        _http = http;
        _options = options;
    }

    public async IAsyncEnumerable<AgUiEvent> RunAsync(string prompt, AgentRunContext context, [EnumeratorCancellation] CancellationToken ct)
    {
        var runId = _options.CoachKit ? null : Guid.NewGuid().ToString("N");
        var threadId = _options.CoachKit ? context.CoachThreadId ?? _options.ThreadId :
            string.IsNullOrWhiteSpace(_options.ThreadId) ? context.ThreadId : _options.ThreadId;
        var body = _options.CoachKit
            ? JsonContent.Create(new { threadId, prompt })
            : JsonContent.Create(new
            {
                threadId,
                runId,
                protocolVersion = "1.0",
                messages = context.Messages.Count == 0
                    ? new[] { new { id = Guid.NewGuid().ToString("N"), role = "user", content = prompt } }
                    : context.Messages.Select(m => new { id = m.Id, role = m.Role, content = m.Content }).ToArray(),
                state = context.State
            });
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.RunUrl)
        {
            Content = body
        };
        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Agent endpoint returned {(int)response.StatusCode} {response.ReasonPhrase}.");

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var terminal = false;
        if (_options.CoachKit)
        {
            await foreach (var evt in ReadCoachKitAsync(stream, context, threadId, ct))
            {
                if (evt.Type is AgUiEventType.RunFinished or AgUiEventType.RunError) terminal = true;
                yield return evt;
            }
            if (!terminal) throw new InvalidOperationException("The agent stream ended before the run finished; its outcome is unknown.");
            yield break;
        }
        var mapper = new AgUiWireMapper();

        await foreach (var frame in SseParser.ReadAsync(stream, ct))
        {
            foreach (var evt in mapper.Map(frame.Data))
            {
                if (evt.Type is AgUiEventType.RunFinished or AgUiEventType.RunError) terminal = true;
                if (_options.CoachKit && evt.Type == AgUiEventType.RunStarted)
                    runId = !string.IsNullOrWhiteSpace(evt.Id) ? evt.Id : throw new InvalidOperationException("Coach did not provide a run ID.");
                if (_options.CoachKit && evt.Type == AgUiEventType.ApprovalRequired && string.IsNullOrWhiteSpace(runId))
                    throw new InvalidOperationException("Coach did not provide a run ID.");
                yield return evt;

                // The session resumes us only after the gate has been decided, so the decision exists by now.
                if ((evt.Type == AgUiEventType.ApprovalRequired ||
                     (!_options.CoachKit && evt.Type == AgUiEventType.ToolCallEnd)) &&
                    evt.Id is { } callId && context.DecisionFor(callId) is { } decision)
                    await ReportDecisionAsync(runId!, callId, decision, threadId, ct);
            }
        }
        if (!terminal) throw new InvalidOperationException("The agent stream ended before the run finished; its outcome is unknown.");
    }

    private async IAsyncEnumerable<AgUiEvent> ReadCoachKitAsync(
        Stream stream, AgentRunContext context, string? threadId, [EnumeratorCancellation] CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var channel = Channel.CreateBounded<AgUiEvent>(new BoundedChannelOptions(32)
        {
            SingleReader = true,
            SingleWriter = true
        });

        async Task ReadStreamAsync()
        {
            Exception? error = null;
            try
            {
                var mapper = new AgUiWireMapper();
                await foreach (var frame in SseParser.ReadAsync(stream, stop.Token))
                foreach (var evt in mapper.Map(frame.Data))
                {
                    if (evt.Type == AgUiEventType.ApprovalRequired && evt.Id is { } approvalId)
                        context.RegisterServerApproval(approvalId);
                    if (evt.Type == AgUiEventType.ToolCallEnd && evt.Id is { } endId)
                        context.EndServerApproval(endId);
                    if (evt.Type is AgUiEventType.RunFinished or AgUiEventType.RunError)
                        context.EndServerApprovals();
                    await channel.Writer.WriteAsync(evt, stop.Token);
                }
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                context.EndServerApprovals();
                channel.Writer.TryComplete(error);
            }
        }

        var producer = ReadStreamAsync();
        string? runId = null;
        try
        {
            await foreach (var evt in channel.Reader.ReadAllAsync(ct))
            {
                if (evt.Type == AgUiEventType.RunStarted)
                    runId = !string.IsNullOrWhiteSpace(evt.Id) ? evt.Id : throw new InvalidOperationException("Coach did not provide a run ID.");
                if (evt.Type == AgUiEventType.StateSnapshot && evt.State is not null &&
                    evt.State.TryGetValue("threadId", out var serverThreadId) && !string.IsNullOrWhiteSpace(serverThreadId))
                    context.CoachThreadId = serverThreadId;
                if (evt.Type == AgUiEventType.ApprovalRequired && string.IsNullOrWhiteSpace(runId))
                    throw new InvalidOperationException("Coach did not provide a run ID.");
                yield return evt;
                if (evt.Type == AgUiEventType.ApprovalRequired &&
                    evt.Id is { } callId && context.DecisionFor(callId) is { } decision)
                    await ReportDecisionAsync(runId!, callId, decision, context.CoachThreadId ?? threadId, ct);
            }
        }
        finally
        {
            stop.Cancel();
            await producer;
        }
    }

    private async Task ReportDecisionAsync(string runId, string callId, ApprovalDecision decision, string? threadId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.DecisionUrl))
        {
            if (_options.CoachKit) throw new InvalidOperationException("The approval endpoint is not configured.");
            return;
        }

        using var response = await _http.PostAsJsonAsync(_options.DecisionUrl, new
        {
            threadId,
            runId,
            toolCallId = callId,
            approved = decision.Approved,
            reason = decision.Reason,
            editedArgs = decision.EditedArgsJson
        }, ct);
        response.EnsureSuccessStatusCode();
        if (_options.CoachKit)
        {
            var result = await response.Content.ReadFromJsonAsync<DecisionReceipt>(cancellationToken: ct);
            if (result?.Resolved != true)
                throw new InvalidOperationException("The approval was not accepted by the server.");
        }
    }

    private sealed record DecisionReceipt(bool? Resolved);
}
