using System.Net;
using System.Text;
using System.Text.Json;
using BlazorTwUI.Components.UI;
using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BlazorTwUI.Tests;

public sealed class AgentConsoleThreadResumeTests : TestContext
{
    [Fact]
    public void Reopened_thread_retains_each_assistant_message_and_server_id()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var endpoint = new ThreadEndpoint(false, multipleReplies: true);
        Services.AddSingleton<IAgentTransport>(new SseAgentTransport(
            new HttpClient(endpoint) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" }));
        var store = new AgentThreadStore();
        Services.AddSingleton<IAgentThreadStore>(store);
        var cut = RenderComponent<TwAgentConsole>(p => p.Add(c => c.ShowThreads, true));

        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));
        cut.Find("[data-testid=thread-select]").Click();
        cut.Find("[data-testid=prompt]").Input("next");
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, endpoint.Messages.Count));

        Assert.Equal(new[] { "response-one", "response-two" }, endpoint.MessageIds[1][1..3]);
        Assert.Equal(new[] { "first reply", "second reply" }, endpoint.Messages[1][1..3].Select(m => m.Content));
    }

    [Fact]
    public void Standard_conversation_includes_prior_messages_after_reopening()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var endpoint = new ThreadEndpoint(false);
        var transport = new SseAgentTransport(
            new HttpClient(endpoint) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run" });
        Services.AddSingleton<IAgentTransport>(transport);
        Services.AddSingleton<IAgentThreadStore>(new AgentThreadStore());
        var cut = RenderComponent<TwAgentConsole>(p => p.Add(c => c.ShowThreads, true));

        cut.Find("[data-testid=prompt]").Input("first question");
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));
        cut.Find("[data-testid=thread-select]").Click();
        cut.Find("[data-testid=prompt]").Input("second question");
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, endpoint.Messages.Count));
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));

        Assert.Equal(
            new (string?, string?)[] { ("user", "first question"), ("assistant", "response"), ("user", "second question") },
            endpoint.Messages[1]);
        Assert.Equal(endpoint.MessageIds[0][0], endpoint.MessageIds[1][0]);
        Assert.Equal(3, endpoint.MessageIds[1].Distinct().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reopening_a_saved_thread_continues_the_server_conversation(bool coachKit)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var endpoint = new ThreadEndpoint(coachKit);
        var transport = new SseAgentTransport(
            new HttpClient(endpoint) { BaseAddress = new Uri("http://agent.test") },
            new SseAgentTransportOptions { RunUrl = "/run", CoachKit = coachKit });
        Services.AddSingleton<IAgentTransport>(transport);
        var saved = new AgentThreadStore();
        Services.AddSingleton(saved);
        Services.AddSingleton<IAgentThreadStore>(sp => sp.GetRequiredService<AgentThreadStore>());

        var cut = RenderComponent<TwAgentConsole>(p => p.Add(c => c.ShowThreads, true));
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));
        cut.Find("[data-testid=prompt]").Input("continue");
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(2, endpoint.ThreadIds.Count));
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));
        cut.Find("[data-testid=thread-select]").Click();
        cut.Find("[data-testid=prompt]").Input("continue");
        cut.Find("[data-testid=run]").Click();
        cut.WaitForAssertion(() => Assert.Equal(3, endpoint.ThreadIds.Count));
        cut.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, cut.Instance.Session.Status));

        if (coachKit) Assert.Null(endpoint.ThreadIds[0]);
        Assert.Equal(coachKit ? "server-thread-123" : endpoint.ThreadIds[0], endpoint.ThreadIds[1]);
        Assert.False(string.IsNullOrWhiteSpace(endpoint.ThreadIds[1]));
        Assert.Equal(endpoint.ThreadIds[1], endpoint.ThreadIds[2]);

        using var reloaded = new TestContext();
        reloaded.JSInterop.Mode = JSRuntimeMode.Loose;
        var restored = new AgentThreadStore();
        restored.ImportJson(saved.ExportJson());
        reloaded.Services.AddSingleton<IAgentTransport>(transport);
        reloaded.Services.AddSingleton<IAgentThreadStore>(restored);
        var reopened = reloaded.RenderComponent<TwAgentConsole>(p => p.Add(c => c.ShowThreads, true));
        reopened.Find("[data-testid=thread-select]").Click();
        reopened.Find("[data-testid=run]").Click();
        reopened.WaitForAssertion(() => Assert.Equal(4, endpoint.ThreadIds.Count));
        reopened.WaitForAssertion(() => Assert.Equal(AgentRunStatus.Finished, reopened.Instance.Session.Status));
        Assert.Equal(endpoint.ThreadIds[1], endpoint.ThreadIds[3]);
        if (!coachKit)
        {
            Assert.Equal(endpoint.MessageIds[0][0], endpoint.MessageIds[3][0]);
            Assert.Equal(7, endpoint.Messages[3].Length);
        }
    }

    private sealed class ThreadEndpoint(bool coachKit, bool multipleReplies = false) : HttpMessageHandler
    {
        public List<string?> ThreadIds { get; } = [];
        public List<(string? Role, string? Content)[]> Messages { get; } = [];
        public List<string?[]> MessageIds { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var value = json.RootElement.GetProperty("threadId");
            ThreadIds.Add(value.ValueKind == JsonValueKind.Null ? null : value.GetString());
            if (!coachKit)
            {
                Messages.Add(json.RootElement.GetProperty("messages").EnumerateArray()
                    .Select(message => (message.GetProperty("role").GetString(), message.GetProperty("content").GetString()))
                    .ToArray());
                MessageIds.Add(json.RootElement.GetProperty("messages").EnumerateArray()
                    .Select(message => message.GetProperty("id").GetString()).ToArray());
            }
            var snapshot = coachKit
                ? "data: {\"type\":\"STATE_SNAPSHOT\",\"stateSnapshot\":{\"threadId\":\"server-thread-123\"}}\n\n"
                : "";
            var replies = multipleReplies
                ? "data: {\"type\":\"TEXT_MESSAGE_CONTENT\",\"messageId\":\"response-one\",\"delta\":\"first reply\"}\n\n" +
                  "data: {\"type\":\"TEXT_MESSAGE_CONTENT\",\"messageId\":\"response-two\",\"delta\":\"second reply\"}\n\n"
                : "data: {\"type\":\"TEXT_MESSAGE_CONTENT\",\"delta\":\"response\"}\n\n";
            var events = "data: {\"type\":\"RUN_STARTED\",\"runId\":\"run-1\"}\n\n" + snapshot + replies +
                         "data: {\"type\":\"RUN_FINISHED\"}\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(events, Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
