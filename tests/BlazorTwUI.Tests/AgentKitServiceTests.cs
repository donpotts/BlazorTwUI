using System.Net;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Bunit;
using Xunit;

namespace BlazorTwUI.Tests;

public class SseParserTests
{
    private static async Task<List<SseMessage>> Parse(string text)
    {
        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var list = new List<SseMessage>();
        await foreach (var m in SseParser.ReadAsync(ms)) list.Add(m);
        return list;
    }

    [Fact]
    public async Task Frames_AreSplitOnBlankLines_AndKeepEventNames()
    {
        var frames = await Parse("event: run\ndata: {\"a\":1}\n\ndata: two\n\n");

        Assert.Equal(2, frames.Count);
        Assert.Equal("run", frames[0].Event);
        Assert.Equal("{\"a\":1}", frames[0].Data);
        Assert.Null(frames[1].Event);
        Assert.Equal("two", frames[1].Data);
    }

    [Fact]
    public async Task MultipleDataLines_AreJoinedWithNewlines()
    {
        var frames = await Parse("data: line1\ndata: line2\n\n");
        Assert.Equal("line1\nline2", Assert.Single(frames).Data);
    }

    [Fact]
    public async Task CommentsAndKeepAlives_AreIgnored()
    {
        var frames = await Parse(": heartbeat\n\n: another\ndata: real\n\n");
        Assert.Equal("real", Assert.Single(frames).Data);
    }

    [Fact]
    public async Task CrLfLineEndings_AreHandled_AndIncompleteFramesAreDiscarded()
    {
        var frames = await Parse("data: x\r\n\r\ndata: last");
        Assert.Equal("x", Assert.Single(frames).Data);
    }
}

public class AgUiWireMapperTests
{
    private static List<AgUiEvent> Map(AgUiWireMapper m, string json) => m.Map(json).ToList();

    [Fact]
    public void ToolCall_CarriesRiskAndApprovalFlags()
    {
        var evt = Assert.Single(Map(new AgUiWireMapper(),
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolCallName\":\"issue_refund\",\"risk\":\"high\",\"requiresApproval\":true}"));

        Assert.Equal(AgUiEventType.ToolCallStart, evt.Type);
        Assert.Equal("c1", evt.Id);
        Assert.Equal("issue_refund", evt.Name);
        Assert.Equal(ToolRisk.High, evt.Risk);
        Assert.True(evt.RequiresApproval);
    }

    [Fact]
    public void StandardAgUiToolCall_WithoutExtensions_IsLowRiskAndAutoApproved()
    {
        var evt = Assert.Single(Map(new AgUiWireMapper(), "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c\",\"toolCallName\":\"x\"}"));
        Assert.Equal(ToolRisk.Low, evt.Risk);
        Assert.False(evt.RequiresApproval);
    }

    [Fact]
    public void TextArgsAndResult_MapToTheirEvents()
    {
        var m = new AgUiWireMapper();
        Assert.Equal("Hi", Assert.Single(Map(m, "{\"type\":\"TEXT_MESSAGE_CONTENT\",\"messageId\":\"m\",\"delta\":\"Hi\"}")).Text);
        Assert.Equal("{\"a\"", Assert.Single(Map(m, "{\"type\":\"TOOL_CALL_ARGS\",\"toolCallId\":\"c\",\"delta\":\"{\\\"a\\\"\"}")).Text);
        Assert.Equal("done", Assert.Single(Map(m, "{\"type\":\"TOOL_CALL_RESULT\",\"toolCallId\":\"c\",\"content\":\"done\"}")).Text);
    }

    [Fact]
    public void StateSnapshot_ThenDelta_ReportsOnlyWhatChanged()
    {
        var m = new AgUiWireMapper();
        var snap = Assert.Single(Map(m, "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"refund.status\":\"proposed\",\"order\":4821}}"));
        Assert.Equal("proposed", snap.State!["refund.status"]);
        Assert.Equal("4821", snap.State["order"]);

        var delta = Assert.Single(Map(m,
            "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"replace\",\"path\":\"/refund.status\",\"value\":\"issued\"},{\"op\":\"replace\",\"path\":\"/order\",\"value\":4821}]}"));
        Assert.Equal("issued", delta.State!["refund.status"]);
        Assert.False(delta.State.ContainsKey("order")); // unchanged value is not re-reported
    }

    [Fact]
    public void State_delta_keeps_boolean_display_consistent_with_snapshot()
    {
        var m = new AgUiWireMapper();
        var snapshot = Assert.Single(Map(m, "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"active\":true}}"));
        Assert.Equal("True", snapshot.State!["active"]);
        Assert.Empty(Map(m, "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"replace\",\"path\":\"/active\",\"value\":true}]}"));
        var delta = Assert.Single(Map(m, "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"replace\",\"path\":\"/active\",\"value\":false}]}"));
        Assert.Equal("False", delta.State!["active"]);
    }

    [Fact]
    public void RunError_AndRunFinished_Map()
    {
        var m = new AgUiWireMapper();
        Assert.Equal("boom", Assert.Single(Map(m, "{\"type\":\"RUN_ERROR\",\"message\":\"boom\"}")).Text);
        Assert.Equal(AgUiEventType.RunFinished, Assert.Single(Map(m, "{\"type\":\"RUN_FINISHED\"}")).Type);
    }

    [Fact]
    public void CoachKit_fields_map_to_their_corresponding_events()
    {
        var m = new AgUiWireMapper();
        Assert.Equal("run-server", Assert.Single(Map(m, "{\"type\":\"RUN_STARTED\",\"runId\":\"run-server\"}")).Id);
        Assert.Equal("change_item", Assert.Single(Map(m, "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}")).Name);
        Assert.Equal("{\"id\":1}", Assert.Single(Map(m, "{\"type\":\"TOOL_CALL_ARGS\",\"toolCallId\":\"c1\",\"toolArgsJson\":\"{\\\"id\\\":1}\"}")).Text);
        Assert.Equal("{\"ok\":true}", Assert.Single(Map(m, "{\"type\":\"TOOL_CALL_RESULT\",\"toolCallId\":\"c1\",\"toolResultJson\":\"{\\\"ok\\\":true}\"}")).Text);
        Assert.Equal("2", Assert.Single(Map(m, "{\"type\":\"STATE_SNAPSHOT\",\"stateSnapshot\":{\"count\":2}}")).State!["count"]);
        Assert.Equal("failed", Assert.Single(Map(m, "{\"type\":\"RUN_ERROR\",\"delta\":\"failed\"}")).Text);
    }

    [Fact]
    public void CoachKit_property_names_are_case_insensitive()
    {
        var m = new AgUiWireMapper();
        Assert.Equal("server", Assert.Single(Map(m, "{\"Type\":\"RUN_STARTED\",\"RunId\":\"server\"}")).Id);
        Assert.Equal("new", Assert.Single(Map(m, "{\"Type\":\"STATE_SNAPSHOT\",\"StateSnapshot\":{\"status\":\"new\"}}")).State!["status"]);
    }

    [Fact]
    public void UnrenderedEventTypes_ProduceNothing()
    {
        Assert.Empty(Map(new AgUiWireMapper(), "{\"type\":\"TEXT_MESSAGE_START\",\"messageId\":\"m\"}"));
        Assert.Empty(Map(new AgUiWireMapper(), "{\"type\":\"STEP_STARTED\",\"stepName\":\"s\"}"));
    }
}

public class SseAgentTransportTests
{
    [Fact]
    public async Task Standard_history_preserves_assistant_message_boundaries_and_server_ids()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"TEXT_MESSAGE_CONTENT\",\"messageId\":\"answer-one\",\"delta\":\"One\"}",
            "{\"type\":\"TEXT_MESSAGE_CONTENT\",\"messageId\":\"answer-two\",\"delta\":\"Two\"}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("first");
        await session.RunAsync("second");

        using var request = JsonDocument.Parse(server.Posts.Where(p => p.Url == "/run").Last().Body);
        var messages = request.RootElement.GetProperty("messages");
        Assert.Equal(4, messages.GetArrayLength());
        Assert.Equal("answer-one", messages[1].GetProperty("id").GetString());
        Assert.Equal("One", messages[1].GetProperty("content").GetString());
        Assert.Equal("answer-two", messages[2].GetProperty("id").GetString());
        Assert.Equal("Two", messages[2].GetProperty("content").GetString());
    }

    [Theory]
    [InlineData("{\"type\":\"STATE_SNAPSHOT\"}")]
    [InlineData("{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":null}")]
    [InlineData("{\"type\":\"STATE_SNAPSHOT\",\"stateSnapshot\":[1,2]}")]
    public async Task Invalid_state_snapshot_fails_the_run_instead_of_retaining_stale_state(string snapshot)
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"status\":\"old\"}}",
            snapshot,
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", CoachKit = true }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Failed, session.Status);
        Assert.Equal("old", session.State["status"]);
        Assert.DoesNotContain(session.Audit, e => e.Action == "run.finish");
    }

    [Fact]
    public async Task Nested_state_delta_updates_the_containing_object_and_array()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"order\":{\"status\":\"draft\",\"items\":[\"pen\",\"book\"]}}}",
            "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"replace\",\"path\":\"/order/status\",\"value\":\"ready\"},{\"op\":\"remove\",\"path\":\"/order/items/0\"},{\"op\":\"add\",\"path\":\"/order/items/-\",\"value\":\"pencil\"}]}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        using var order = JsonDocument.Parse(session.State["order"]);
        Assert.Equal("ready", order.RootElement.GetProperty("status").GetString());
        Assert.Equal(new[] { "book", "pencil" },
            order.RootElement.GetProperty("items").EnumerateArray().Select(e => e.GetString()).ToArray());
        Assert.False(session.State.ContainsKey("order/status"));
    }

    [Theory]
    [InlineData("[{\"op\":\"replace\",\"path\":\"/missing/child\",\"value\":1}]")]
    [InlineData("[{\"op\":\"move\",\"from\":\"/order\",\"path\":\"/other\"}]")]
    [InlineData("[{\"op\":\"remove\",\"path\":\"/order~2bad\"}]")]
    [InlineData("[{\"op\":\"replace\",\"path\":\"/order\",\"value\":\"changed\"},{\"op\":\"remove\",\"path\":\"/missing\"}]")]
    public async Task Unsupported_or_invalid_state_delta_fails_the_run_instead_of_reporting_success(string delta)
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"order\":\"original\"}}",
            $"{{\"type\":\"STATE_DELTA\",\"delta\":{delta}}}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Failed, session.Status);
        Assert.Equal("original", session.State["order"]);
    }

    [Fact]
    public async Task State_delta_removes_a_key_and_a_later_delta_can_restore_it()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"keep\":\"yes\",\"remove\":\"old\",\"return\":\"same\"}}",
            "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"remove\",\"path\":\"/remove\"},{\"op\":\"remove\",\"path\":\"/return\"}]}",
            "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"add\",\"path\":\"/return\",\"value\":\"same\"}]}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        Assert.Equal("yes", session.State["keep"]);
        Assert.False(session.State.ContainsKey("remove"));
        Assert.Equal("same", session.State["return"]);
        Assert.Contains(session.Audit, e => e.Action == "state.update" && e.Detail.Contains("remove removed"));
        Assert.Contains(session.Audit, e => e.Action == "state.update" && e.Detail.Contains("return=same"));
    }

    [Fact]
    public async Task State_delta_respects_order_and_unescapes_top_level_keys()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"snapshot\":{\"a/b\":\"old\",\"tilde~key\":\"old\"}}",
            "{\"type\":\"STATE_DELTA\",\"delta\":[{\"op\":\"remove\",\"path\":\"/a~1b\"},{\"op\":\"add\",\"path\":\"/a~1b\",\"value\":\"old\"},{\"op\":\"replace\",\"path\":\"/tilde~0key\",\"value\":\"new\"},{\"op\":\"remove\",\"path\":\"/tilde~0key\"}]}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        Assert.Equal("old", session.State["a/b"]);
        Assert.False(session.State.ContainsKey("tilde~key"));
        Assert.Contains(session.Audit, e => e.Action == "state.update" &&
            e.Detail.Contains("a/b=old") && e.Detail.Contains("tilde~key removed"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Interrupted_stream_without_run_finished_fails_instead_of_reporting_success(bool coachKit)
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TEXT_MESSAGE_CONTENT\",\"delta\":\"Working\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", CoachKit = coachKit }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Failed, session.Status);
        Assert.Contains("ended", session.Error, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(session.Audit, e => e.Action == "run.finish");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unterminated_finish_frame_is_not_treated_as_completion(bool coachKit)
    {
        var server = new FakeServer { Stream = Sse("{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}") +
            "data: {\"type\":\"RUN_FINISHED\"}" };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", CoachKit = coachKit }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Failed, session.Status);
        Assert.DoesNotContain(session.Audit, e => e.Action == "run.finish");
    }

    [Theory]
    [InlineData("{\"count\":2}", false)]
    [InlineData("{}", true)]
    public async Task CoachKit_snapshot_replaces_the_whole_state(string replacement, bool empty)
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"STATE_SNAPSHOT\",\"stateSnapshot\":{\"count\":1,\"removed\":\"stale\"}}",
            $"{{\"type\":\"STATE_SNAPSHOT\",\"stateSnapshot\":{replacement}}}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", CoachKit = true }));

        await session.RunAsync("read");
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        Assert.False(session.State.ContainsKey("removed"));
        if (empty) Assert.Empty(session.State);
        else Assert.Equal("2", session.State["count"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CoachKit_server_ending_an_unanswered_approval_does_not_leave_the_client_waiting(bool sendsToolEnd)
    {
        var frames = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}");
        using var stream = new ApprovalTimeoutStream(frames, sendsToolEnd
            ? Sse("{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"c1\"}", "{\"type\":\"RUN_FINISHED\"}")
            : "");
        var handler = new StreamingServer(stream);
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("change it");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => session.Status == AgentRunStatus.AwaitingApproval, TimeSpan.FromSeconds(5)));
            stream.Finish();
            var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(3))) == run;
            Assert.True(finished, "The client remained at the approval gate after the server ended it.");
            Assert.Equal(AgentRunStatus.Failed, session.Status);
            Assert.Contains("server ended this approval", session.Error);
            Assert.DoesNotContain("/decision", handler.Posts);
        }
        finally
        {
            session.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CoachKit_cancellation_or_run_error_unblocks_an_open_approval(bool cancel)
    {
        var frames = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}");
        using var stream = new ApprovalTimeoutStream(frames,
            Sse("{\"type\":\"RUN_ERROR\",\"delta\":\"server error\"}"), holdOpen: true);
        var handler = new StreamingServer(stream);
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("change it");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => session.Status == AgentRunStatus.AwaitingApproval, TimeSpan.FromSeconds(5)));
            if (cancel) session.Cancel(); else stream.Finish();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(cancel ? AgentRunStatus.Cancelled : AgentRunStatus.Failed, session.Status);
            Assert.DoesNotContain("/decision", handler.Posts);
        }
        finally
        {
            session.Cancel();
        }
    }

    private sealed class StreamingServer(Stream stream) : HttpMessageHandler
    {
        public List<string> Posts { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Posts.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stream) });
        }
    }

    private sealed class ApprovalTimeoutStream(string initial, string final, bool holdOpen = false) : Stream
    {
        private readonly byte[] _initial = Encoding.UTF8.GetBytes(initial);
        private readonly byte[] _final = Encoding.UTF8.GetBytes(final);
        private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _step;
        public void Finish() => _finish.TrySetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (_step == 0) { _step++; _initial.CopyTo(buffer); return _initial.Length; }
            if (_step == 1) { await _finish.Task.WaitAsync(ct); _step++; _final.CopyTo(buffer); return _final.Length; }
            if (holdOpen) await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public List<(string Url, string Body)> Posts { get; } = new();
        public string Stream { get; init; } = "";
        public string DecisionResponse { get; init; } = "{\"resolved\":true}";
        private ApprovalTimeoutStream? _gated;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Posts.Add((request.RequestUri!.AbsolutePath, body));
            if (request.RequestUri.AbsolutePath == "/run" && Stream.Contains("APPROVAL_REQUIRED"))
            {
                var end = Stream.IndexOf("\n\n", Stream.IndexOf("APPROVAL_REQUIRED", StringComparison.Ordinal), StringComparison.Ordinal) + 2;
                _gated = new ApprovalTimeoutStream(Stream[..end], Stream[end..]);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(_gated) };
            }
            if (request.RequestUri.AbsolutePath == "/run")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Stream, Encoding.UTF8, "text/event-stream") };
            _gated?.Finish();
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(DecisionResponse, Encoding.UTF8, "application/json") };
        }
    }

    private static string Sse(params string[] json) => string.Concat(json.Select(j => $"data: {j}\n\n"));

    private const string GatedRun =
        "{\"type\":\"RUN_STARTED\"}," +
        "{\"type\":\"TEXT_MESSAGE_CONTENT\",\"delta\":\"Working. \"}," +
        "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolCallName\":\"issue_refund\",\"risk\":\"high\",\"requiresApproval\":true}," +
        "{\"type\":\"TOOL_CALL_ARGS\",\"toolCallId\":\"c1\",\"delta\":\"{\\\"amount\\\":\\\"249.00\\\"}\"}," +
        "{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"c1\"}," +
        "{\"type\":\"TOOL_CALL_RESULT\",\"toolCallId\":\"c1\",\"content\":\"refunded\"}," +
        "{\"type\":\"RUN_FINISHED\"}";

    private static string[] Frames(string joined) =>
        joined.Replace("},{", "}\u0001{").Split('\u0001');

    [Fact]
    public async Task CoachKit_reports_each_of_two_sequential_decisions_to_the_correct_call()
    {
        using var server = new TwoApprovalServer();
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("make two changes");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => session.PendingApprovals.Any(x => x.Id == "first"), TimeSpan.FromSeconds(5)));
            session.Approve("first");
            Assert.True(SpinWait.SpinUntil(() => session.PendingApprovals.Any(x => x.Id == "second"), TimeSpan.FromSeconds(5)));
            session.Reject("second", "not now");
            await run.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(AgentRunStatus.Finished, session.Status);
            Assert.Equal(2, server.Decisions.Count);
            var decisions = server.Decisions.Select(json => JsonDocument.Parse(json)).ToArray();
            try
            {
                Assert.Equal("first", decisions[0].RootElement.GetProperty("toolCallId").GetString());
                Assert.True(decisions[0].RootElement.GetProperty("approved").GetBoolean());
                Assert.Equal("second", decisions[1].RootElement.GetProperty("toolCallId").GetString());
                Assert.False(decisions[1].RootElement.GetProperty("approved").GetBoolean());
                Assert.Equal("not now", decisions[1].RootElement.GetProperty("reason").GetString());
                Assert.All(decisions, decision => Assert.Equal("server-run", decision.RootElement.GetProperty("runId").GetString()));
            }
            finally { foreach (var decision in decisions) decision.Dispose(); }
        }
        finally { session.Cancel(); }
    }

    private sealed class TwoApprovalServer : HttpMessageHandler
    {
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<string> Decisions { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/run")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new TwoApprovalStream(_first.Task, _second.Task)) };
            Decisions.Enqueue(await request.Content!.ReadAsStringAsync(ct));
            if (Decisions.Count == 1) _first.TrySetResult(); else _second.TrySetResult();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"resolved\":true}", Encoding.UTF8, "application/json") };
        }
    }

    private sealed class TwoApprovalStream(Task first, Task second) : Stream
    {
        private int _step;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            string chunk;
            switch (_step++)
            {
                case 0:
                    chunk = Sse("{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
                        "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"first\",\"toolName\":\"first_change\"}",
                        "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"first\"}");
                    break;
                case 1:
                    await first.WaitAsync(ct);
                    chunk = Sse("{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"first\"}",
                        "{\"type\":\"TOOL_CALL_RESULT\",\"toolCallId\":\"first\",\"toolResultJson\":\"done\"}",
                        "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"second\",\"toolName\":\"second_change\"}",
                        "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"second\"}");
                    break;
                case 2:
                    await second.WaitAsync(ct);
                    chunk = Sse("{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"second\"}",
                        "{\"type\":\"RUN_FINISHED\"}");
                    break;
                default: return 0;
            }
            var bytes = Encoding.UTF8.GetBytes(chunk);
            bytes.CopyTo(buffer);
            return bytes.Length;
        }
    }

    [Fact]
    public async Task CoachKit_approval_before_tool_end_is_answered_using_the_server_run_id()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"TOOL_CALL_ARGS\",\"toolCallId\":\"c1\",\"toolArgsJson\":\"{\\\"id\\\":1}\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\",\"toolArgsJson\":\"{\\\"id\\\":1}\"}",
            "{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"c1\"}",
            "{\"type\":\"TOOL_CALL_RESULT\",\"toolCallId\":\"c1\",\"toolResultJson\":\"done\"}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var transport = new SseAgentTransport(new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true });
        var session = new AgentRunSession(transport);
        var run = session.RunAsync("change it");
        SpinWait.SpinUntil(() => session.PendingApprovals.Any(), TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.AwaitingApproval, session.Status);
        Assert.Throws<InvalidOperationException>(() => session.Approve("c1", "{\"id\":2}"));
        session.Approve("c1");
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        Assert.Equal("done", session.Timeline.OfType<ToolCallRecord>().Single().Result);
        using var request = JsonDocument.Parse(server.Posts[0].Body);
        Assert.Equal("change it", request.RootElement.GetProperty("prompt").GetString());
        using var decision = JsonDocument.Parse(Assert.Single(server.Posts, p => p.Url == "/decision").Body);
        Assert.Equal("server-run", decision.RootElement.GetProperty("runId").GetString());
        Assert.True(decision.RootElement.GetProperty("approved").GetBoolean());
    }

    [Fact]
    public async Task CoachKit_reentrant_decision_cannot_replace_the_first_approval()
    {
        var server = new FakeServer { Stream = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}",
            "{\"type\":\"TOOL_CALL_END\",\"toolCallId\":\"c1\"}",
            "{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("change it");
        try
        {
            Assert.True(SpinWait.SpinUntil(() => session.Status == AgentRunStatus.AwaitingApproval, TimeSpan.FromSeconds(5)));
            var attemptedSecondDecision = false;
            session.Changed += () =>
            {
                if (!attemptedSecondDecision && session.Audit.Any(entry => entry.Action == "tool.approve"))
                {
                    attemptedSecondDecision = true;
                    session.Reject("c1", "second decision");
                }
            };
            session.Approve("c1");
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AgentRunStatus.Finished, session.Status);
            using var decision = JsonDocument.Parse(Assert.Single(server.Posts, p => p.Url == "/decision").Body);
            Assert.True(decision.RootElement.GetProperty("approved").GetBoolean());
            Assert.DoesNotContain(session.Audit, entry => entry.Action == "tool.reject");
        }
        finally { session.Cancel(); }
    }

    [Fact]
    public async Task CoachKit_refused_or_unconfigured_decisions_fail_the_run()
    {
        var frames = Sse(
            "{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}");
        foreach (var decisionUrl in new string?[] { null, "/decision" })
        {
            var handler = new RefusingServer(frames);
            var session = new AgentRunSession(new SseAgentTransport(
                new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
                new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = decisionUrl, CoachKit = true }));
            var run = session.RunAsync("change it");
            SpinWait.SpinUntil(() => session.PendingApprovals.Any(), TimeSpan.FromSeconds(5));
            Assert.Equal(AgentRunStatus.AwaitingApproval, session.Status);
            session.Approve("c1");
            await run.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AgentRunStatus.Failed, session.Status);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"type\":\"RUN_STARTED\",\"runId\":\" \"}")]
    public async Task CoachKit_rejects_approval_without_a_server_run_id(string start)
    {
        var frames = Sse(new[] { start,
            "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
            "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}" }.Where(x => x.Length > 0).ToArray());
        var handler = new FakeServer { Stream = frames };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("change it");
        SpinWait.SpinUntil(() => session.Status is AgentRunStatus.AwaitingApproval or AgentRunStatus.Failed, TimeSpan.FromSeconds(5));
        var observed = session.Status;
        if (session.IsActive) session.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.Failed, observed);
        Assert.DoesNotContain(handler.Posts, p => p.Url == "/decision");
    }

    [Fact]
    public async Task CoachKit_accepts_case_insensitive_decision_response()
    {
        var handler = new FakeServer
        {
            DecisionResponse = "{\"Resolved\":true}",
            Stream = Sse("{\"type\":\"RUN_STARTED\",\"runId\":\"server-run\"}",
                "{\"type\":\"TOOL_CALL_START\",\"toolCallId\":\"c1\",\"toolName\":\"change_item\"}",
                "{\"type\":\"APPROVAL_REQUIRED\",\"toolCallId\":\"c1\"}",
                "{\"type\":\"RUN_FINISHED\"}")
        };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", CoachKit = true }));
        var run = session.RunAsync("change it");
        SpinWait.SpinUntil(() => session.PendingApprovals.Any(), TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.AwaitingApproval, session.Status);
        session.Reject("c1", "not now");
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.Finished, session.Status);
        using var decision = JsonDocument.Parse(Assert.Single(handler.Posts, p => p.Url == "/decision").Body);
        Assert.False(decision.RootElement.GetProperty("approved").GetBoolean());
        Assert.Equal("not now", decision.RootElement.GetProperty("reason").GetString());
    }

    private sealed class RefusingServer(string frames) : HttpMessageHandler
    {
        private ApprovalTimeoutStream? _gated;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath == "/run")
            {
                _gated = new ApprovalTimeoutStream(frames, "");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(_gated) });
            }
            _gated?.Finish();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"resolved\":false}", Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task GatedRun_StopsAtTheGate_ThenReportsTheEditedDecisionToTheServer()
    {
        var server = new FakeServer { Stream = Sse(Frames(GatedRun)) };
        var transport = new SseAgentTransport(new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision", ThreadId = "t1" });
        var session = new AgentRunSession(transport);

        var run = session.RunAsync("refund order 4821");
        SpinWait.SpinUntil(() => session.PendingApprovals.Any(), TimeSpan.FromSeconds(5));
        Assert.Equal(AgentRunStatus.AwaitingApproval, session.Status);
        Assert.DoesNotContain(server.Posts, p => p.Url == "/decision"); // nothing reported while blocked

        session.Approve("c1", "{\"amount\":\"120.00\"}");
        await run;

        Assert.Equal(AgentRunStatus.Finished, session.Status);
        var decision = Assert.Single(server.Posts, p => p.Url == "/decision");
        using var doc = JsonDocument.Parse(decision.Body);
        Assert.True(doc.RootElement.GetProperty("approved").GetBoolean());
        Assert.Equal("c1", doc.RootElement.GetProperty("toolCallId").GetString());
        Assert.Equal("{\"amount\":\"120.00\"}", doc.RootElement.GetProperty("editedArgs").GetString());
        Assert.Equal("t1", doc.RootElement.GetProperty("threadId").GetString());

        var runBody = JsonDocument.Parse(server.Posts[0].Body).RootElement;
        Assert.Equal("refund order 4821", runBody.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Rejection_IsReportedWithItsReason()
    {
        var server = new FakeServer { Stream = Sse(Frames(GatedRun)) };
        var transport = new SseAgentTransport(new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", DecisionUrl = "/decision" });
        var session = new AgentRunSession(transport);

        var run = session.RunAsync("go");
        SpinWait.SpinUntil(() => session.PendingApprovals.Any(), TimeSpan.FromSeconds(5));
        session.Reject("c1", "over policy limit");
        await run;

        using var doc = JsonDocument.Parse(Assert.Single(server.Posts, p => p.Url == "/decision").Body);
        Assert.False(doc.RootElement.GetProperty("approved").GetBoolean());
        Assert.Equal("over policy limit", doc.RootElement.GetProperty("reason").GetString());
        using var runDoc = JsonDocument.Parse(Assert.Single(server.Posts, p => p.Url == "/run").Body);
        Assert.False(string.IsNullOrWhiteSpace(runDoc.RootElement.GetProperty("threadId").GetString()));
        Assert.Equal(runDoc.RootElement.GetProperty("threadId").GetString(), doc.RootElement.GetProperty("threadId").GetString());
        Assert.Equal(runDoc.RootElement.GetProperty("runId").GetString(), doc.RootElement.GetProperty("runId").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("existing-thread")]
    public async Task Standard_runs_keep_the_thread_and_use_distinct_run_and_message_ids(string? configuredThread)
    {
        var server = new FakeServer { Stream = Sse("{\"type\":\"RUN_FINISHED\"}") };
        var session = new AgentRunSession(new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", ThreadId = configuredThread }));

        await session.RunAsync("first");
        await session.RunAsync("second");

        var posts = server.Posts.Where(p => p.Url == "/run").ToArray();
        Assert.Equal(2, posts.Length);
        using var first = JsonDocument.Parse(posts[0].Body);
        using var second = JsonDocument.Parse(posts[1].Body);
        var firstThread = first.RootElement.GetProperty("threadId").GetString();
        Assert.False(string.IsNullOrWhiteSpace(firstThread));
        Assert.Equal(configuredThread ?? firstThread, firstThread);
        Assert.Equal(firstThread, second.RootElement.GetProperty("threadId").GetString());
        Assert.NotEqual(first.RootElement.GetProperty("runId").GetString(), second.RootElement.GetProperty("runId").GetString());
        var firstMessageId = first.RootElement.GetProperty("messages")[0].GetProperty("id").GetString();
        Assert.Equal(firstMessageId, second.RootElement.GetProperty("messages")[0].GetProperty("id").GetString());
        Assert.NotEqual(firstMessageId, second.RootElement.GetProperty("messages")[1].GetProperty("id").GetString());
    }

    [Fact]
    public async Task Separate_sessions_sharing_a_transport_do_not_share_a_generated_thread()
    {
        var server = new FakeServer { Stream = Sse("{\"type\":\"RUN_FINISHED\"}") };
        var transport = new SseAgentTransport(
            new HttpClient(server) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" });
        await new AgentRunSession(transport).RunAsync("first");
        await new AgentRunSession(transport).RunAsync("second");

        var posts = server.Posts.Where(p => p.Url == "/run").ToArray();
        Assert.Equal(2, posts.Length);
        using var first = JsonDocument.Parse(posts[0].Body);
        using var second = JsonDocument.Parse(posts[1].Body);
        Assert.NotEqual(first.RootElement.GetProperty("threadId").GetString(),
            second.RootElement.GetProperty("threadId").GetString());
        var messages = second.RootElement.GetProperty("messages");
        Assert.Equal(1, messages.GetArrayLength());
        Assert.Equal("second", messages[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task NonSuccessResponse_FailsTheRunWithAReadableError()
    {
        var handler = new DelegateHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var session = new AgentRunSession(new SseAgentTransport(new HttpClient(handler) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));

        await session.RunAsync("go");

        Assert.Equal(AgentRunStatus.Failed, session.Status);
        Assert.Contains("503", session.Error);
    }

    private sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(f(request));
    }
}

public class AgentThreadStoreTests : TestContext
{
    [Fact]
    public void FirstUserMessage_NamesTheThread_AndUpdatesPreview()
    {
        var store = new AgentThreadStore();
        var t = store.Create();
        store.Append(t.Id, "user", "Refund order 4821 please");
        store.Append(t.Id, "assistant", "Done.");

        Assert.Equal("Refund order 4821 please", t.Title);
        Assert.Equal("Done.", t.Preview);
        Assert.Equal(2, t.Messages.Count);
    }

    [Fact]
    public void Pinned_SortFirst_ThenByRecency()
    {
        var store = new AgentThreadStore();
        var a = store.Create("a");
        var b = store.Create("b");
        store.Append(a.Id, "user", "x");
        store.SetPinned(b.Id, true);

        Assert.Equal(new[] { "b", "a" }, store.All.Select(t => t.Title));
    }

    [Fact]
    public void RenameArchiveDelete_Work_AndBlankTitleIsRejected()
    {
        var store = new AgentThreadStore();
        var t = store.Create("old");
        store.Rename(t.Id, "  ");
        Assert.Equal("old", t.Title);
        store.Rename(t.Id, "new");
        store.SetArchived(t.Id, true);
        Assert.True(store.Get(t.Id)!.Archived);
        store.Delete(t.Id);
        Assert.Null(store.Get(t.Id));
    }

    [Fact]
    public void ExportThenImport_RoundTrips_WithoutDuplicates()
    {
        var a = new AgentThreadStore();
        var t = a.Create();
        a.Append(t.Id, "user", "hello");

        var b = new AgentThreadStore();
        b.ImportJson(a.ExportJson());
        b.ImportJson(a.ExportJson());

        var copy = Assert.Single(b.All);
        Assert.Equal(t.Id, copy.Id);
        Assert.Equal("hello", copy.Messages[0].Text);
    }

    [Fact]
    public async Task Changes_AreMirroredToLocalStorage_AndReloaded()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var store = new AgentThreadStore(JSInterop.JSRuntime);
        var t = store.Create();
        store.Append(t.Id, "user", "persist me");

        var writes = JSInterop.Invocations.Where(i => i.Identifier == "localStorage.setItem").ToList();
        Assert.NotEmpty(writes);
        Assert.Contains("persist me", writes.Last().Arguments[1]!.ToString());

        var stored = writes.Last().Arguments[1]!.ToString();
        JSInterop.Setup<string?>("localStorage.getItem", "btui-agent-threads").SetResult(stored);
        var fresh = new AgentThreadStore(JSInterop.JSRuntime);
        await fresh.LoadAsync();
        Assert.Equal("persist me", Assert.Single(fresh.All).Messages[0].Text);
    }
}

public class RedactionServiceTests
{
    [Theory]
    [InlineData("password", true)]
    [InlineData("accessToken", true)]
    [InlineData("access_token", true)]
    [InlineData("Authorization", true)]
    [InlineData("client_secret", true)]
    [InlineData("apiKey", true)]
    [InlineData("passwordExpiresAt", false)]
    [InlineData("credentialId", false)]
    [InlineData("secretary", false)]
    [InlineData("orderId", false)]
    public void CredentialKeys_AreRecognised_ButMetadataIsNot(string key, bool expected) =>
        Assert.Equal(expected, RedactionService.IsCredentialKey(key));

    [Fact]
    public void Json_MasksCredentialValues_Recursively_AndKeepsTheRest()
    {
        var json = RedactionService.RedactJson("{\"orderId\":\"4821\",\"auth\":{\"accessToken\":\"abc123\",\"passwordHint\":\"dog\"},\"items\":[{\"apiKey\":\"k\"}]}");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.Equal("4821", root.GetProperty("orderId").GetString());
        Assert.Equal(RedactionService.Mask, root.GetProperty("auth").GetProperty("accessToken").GetString());
        Assert.Equal("dog", root.GetProperty("auth").GetProperty("passwordHint").GetString()); // hint is metadata
        Assert.Equal(RedactionService.Mask, root.GetProperty("items")[0].GetProperty("apiKey").GetString());
    }

    [Fact]
    public void Text_MasksPairsUrlUserinfoAndBearerTokens()
    {
        var text = RedactionService.RedactText("curl https://admin:hunter2@db.local/x -H 'Authorization: Bearer eyJhbGciOi1234' --data password=letmein&name=bob");

        Assert.DoesNotContain("hunter2", text);
        Assert.DoesNotContain("eyJhbGciOi1234", text);
        Assert.DoesNotContain("letmein", text);
        Assert.Contains("name=bob", text);
    }
}
