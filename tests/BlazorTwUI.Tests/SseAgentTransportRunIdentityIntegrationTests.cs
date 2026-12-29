using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BlazorTwUI.Models;
using BlazorTwUI.Services;
using Xunit;

namespace BlazorTwUI.Tests;

public sealed class SseAgentTransportRunIdentityIntegrationTests
{
    [Fact]
    public async Task Standard_transport_sends_a_valid_agui_v1_run_input()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var address = (IPEndPoint)listener.LocalEndpoint;
        var probeReceived = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var upstream = ServeOneRunAsync(listener, probeReceived, timeout.Token);

        // This exercises standard AG-UI mode only. CoachKit keeps its separate { threadId, prompt }
        // request and consumes the run identity from RUN_STARTED rather than sending RunAgentInput.
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var transport = new SseAgentTransport(http, new SseAgentTransportOptions
        {
            RunUrl = $"http://127.0.0.1:{address.Port}/agent"
        });
        var events = new List<AgUiEvent>();
        Exception? transportError = null;

        try
        {
            try
            {
                await foreach (var item in transport.RunAsync(
                    "Show my workspace items",
                    new AgentRunContext(new Dictionary<string, string>()),
                    timeout.Token))
                {
                    events.Add(item);
                }
            }
            catch (Exception ex)
            {
                transportError = ex;
            }
        }
        finally
        {
            await upstream;
        }

        var errors = await probeReceived.Task;
        Assert.Empty(errors);
        Assert.Null(transportError);
        Assert.Equal(
            new[] { AgUiEventType.RunStarted, AgUiEventType.RunFinished },
            events.Select(item => item.Type));
    }

    private static async Task ServeOneRunAsync(
        TcpListener listener,
        TaskCompletionSource<IReadOnlyList<string>> probeReceived,
        CancellationToken ct)
    {
        using var connection = await listener.AcceptTcpClientAsync(ct);
        await using var stream = connection.GetStream();
        var (headers, body) = await ReadRequestAsync(stream, ct);
        using var inputDocument = JsonDocument.Parse(body);
        var input = inputDocument.RootElement.Clone();
        var errors = ValidateRunInput(input);
        probeReceived.TrySetResult(errors);
        var threadId = GetString(input, "threadId");
        var runId = GetString(input, "runId");

        byte[] responseBody;
        string status;
        string contentType;
        if (errors.Count > 0)
        {
            status = "400 Bad Request";
            contentType = "application/json";
            responseBody = JsonSerializer.SerializeToUtf8Bytes(new { errors });
        }
        else
        {
            status = "200 OK";
            contentType = "text/event-stream; charset=utf-8";
            responseBody = Encoding.UTF8.GetBytes(
                $"data: {{\"type\":\"RUN_STARTED\",\"threadId\":{JsonSerializer.Serialize(threadId)},\"runId\":{JsonSerializer.Serialize(runId)}}}\n\n" +
                $"data: {{\"type\":\"RUN_FINISHED\",\"threadId\":{JsonSerializer.Serialize(threadId)},\"runId\":{JsonSerializer.Serialize(runId)}}}\n\n");
        }

        var responseHeaders = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {responseBody.Length}\r\n" +
            "Connection: close\r\n\r\n");
        await stream.WriteAsync(responseHeaders, ct);
        await stream.WriteAsync(responseBody, ct);
        await stream.FlushAsync(ct);
        _ = headers;
    }

    private static IReadOnlyList<string> ValidateRunInput(JsonElement input)
    {
        var errors = new List<string>();
        RequireString(input, "threadId", errors);
        RequireString(input, "runId", errors);

        if (!input.TryGetProperty("messages", out var messages) || messages.ValueKind != JsonValueKind.Array)
        {
            errors.Add("messages must be an array.");
        }
        else
        {
            if (messages.GetArrayLength() != 1)
                errors.Add("This prompt run must contain exactly one user message.");

            foreach (var message in messages.EnumerateArray())
            {
                RequireString(message, "id", errors);
                if (GetString(message, "role") != "user")
                    errors.Add("The submitted message role must be 'user'.");
                if (!message.TryGetProperty("content", out var content) ||
                    content.ValueKind != JsonValueKind.String)
                    errors.Add("The user message content must be a string.");
            }
        }

        // The schema makes protocolVersion optional for pre-versioning peers. This stub is explicitly
        // an AG-UI 1.0 peer, so the 1.0 versioning rule requires the consumer to declare its version.
        if (GetString(input, "protocolVersion") != "1.0")
            errors.Add("protocolVersion must be '1.0' when talking to this AG-UI 1.0 peer.");

        var allowedProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "threadId", "runId", "protocolVersion", "parentRunId", "state",
            "messages", "tools", "context", "forwardedProps", "resume"
        };
        foreach (var property in input.EnumerateObject())
            if (!allowedProperties.Contains(property.Name))
                errors.Add($"'{property.Name}' is not a RunAgentInput property.");

        if (input.TryGetProperty("tools", out var tools))
        {
            if (tools.ValueKind != JsonValueKind.Array)
                errors.Add("tools must be an array when present.");
            else
                foreach (var tool in tools.EnumerateArray())
                {
                    RequireString(tool, "name", errors);
                    RequireString(tool, "description", errors);
                    if (tool.TryGetProperty("parameters", out var parameters) &&
                        parameters.ValueKind == JsonValueKind.Null)
                        errors.Add("tools[].parameters cannot be null when present.");
                }
        }

        if (input.TryGetProperty("context", out var contexts))
        {
            if (contexts.ValueKind != JsonValueKind.Array)
                errors.Add("context must be an array when present.");
            else
                foreach (var item in contexts.EnumerateArray())
                {
                    RequireString(item, "description", errors);
                    RequireString(item, "value", errors);
                }
        }

        if (input.TryGetProperty("forwardedProps", out var forwardedProps) &&
            forwardedProps.ValueKind == JsonValueKind.Null)
            errors.Add("forwardedProps cannot be null when present.");

        if (input.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.Null)
            errors.Add("state cannot be null when present.");
        if (input.TryGetProperty("parentRunId", out var parentRunId) &&
            parentRunId.ValueKind != JsonValueKind.String)
            errors.Add("parentRunId must be a string when present.");
        if (input.TryGetProperty("resume", out var resume))
        {
            if (resume.ValueKind != JsonValueKind.Array)
            {
                errors.Add("resume must be an array when present.");
            }
            else
            {
                foreach (var entry in resume.EnumerateArray())
                {
                    RequireString(entry, "interruptId", errors);
                    var status = GetString(entry, "status");
                    if (status is not ("resolved" or "cancelled"))
                        errors.Add("resume[].status must be 'resolved' or 'cancelled'.");
                    if (entry.TryGetProperty("payload", out var payload) &&
                        payload.ValueKind == JsonValueKind.Null)
                        errors.Add("resume[].payload cannot be null when present.");
                }
            }
        }

        return errors;
    }

    private static void RequireString(JsonElement value, string property, ICollection<string> errors)
    {
        if (!value.TryGetProperty(property, out var item) || item.ValueKind != JsonValueKind.String)
            errors.Add($"{property} is required and must be a string.");
    }

    private static string? GetString(JsonElement value, string property) =>
        value.TryGetProperty(property, out var item) && item.ValueKind == JsonValueKind.String
            ? item.GetString()
            : null;

    private static async Task<(string Headers, string Body)> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        using var header = new MemoryStream();
        var marker = new byte[] { 13, 10, 13, 10 };
        var matched = 0;
        while (matched < marker.Length)
        {
            var value = await ReadByteAsync(stream, ct);
            if (value < 0) throw new EndOfStreamException("The upstream request ended in its headers.");
            header.WriteByte((byte)value);
            matched = (byte)value == marker[matched] ? matched + 1 : (byte)value == marker[0] ? 1 : 0;
            if (header.Length > 16 * 1024) throw new InvalidDataException("The upstream request headers were too large.");
        }

        var headers = Encoding.ASCII.GetString(header.ToArray());
        var lines = headers.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var chunked = lines.Any(line => line.StartsWith("Transfer-Encoding:", StringComparison.OrdinalIgnoreCase) &&
            line.Contains("chunked", StringComparison.OrdinalIgnoreCase));
        if (chunked)
        {
            using var content = new MemoryStream();
            while (true)
            {
                var sizeLine = await ReadLineAsync(stream, ct);
                var size = int.Parse(sizeLine.Split(';', 2)[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (size == 0)
                {
                    while ((await ReadLineAsync(stream, ct)).Length != 0) { }
                    return (headers, Encoding.UTF8.GetString(content.ToArray()));
                }

                var chunk = new byte[size];
                await ReadExactlyAsync(stream, chunk, ct);
                content.Write(chunk);
                if ((await ReadLineAsync(stream, ct)).Length != 0)
                    throw new InvalidDataException("A chunk did not end with CRLF.");
            }
        }

        var lengthLine = lines.FirstOrDefault(line =>
            line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
        var length = lengthLine is null
            ? 0
            : int.Parse(lengthLine[(lengthLine.IndexOf(':') + 1)..].Trim(), CultureInfo.InvariantCulture);
        var body = new byte[length];
        await ReadExactlyAsync(stream, body, ct);
        return (headers, Encoding.UTF8.GetString(body));
    }

    private static async Task<int> ReadByteAsync(Stream stream, CancellationToken ct)
    {
        var buffer = new byte[1];
        return await stream.ReadAsync(buffer, ct) == 0 ? -1 : buffer[0];
    }

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        using var line = new MemoryStream();
        var previous = -1;
        while (true)
        {
            var value = await ReadByteAsync(stream, ct);
            if (value < 0) throw new EndOfStreamException("The upstream request ended in a chunk.");
            if (previous == '\r' && value == '\n')
            {
                var bytes = line.ToArray();
                return Encoding.ASCII.GetString(bytes, 0, bytes.Length - 1);
            }
            line.WriteByte((byte)value);
            previous = value;
        }
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), ct);
            if (read == 0) throw new EndOfStreamException("The upstream request body was incomplete.");
            offset += read;
        }
    }
}
