using System.Text.Json.Nodes;
using Microsoft.JSInterop;

namespace BlazorTwUI.Services;

/// <summary>One change waiting to be sent: the request exactly as it would have gone to the server.</summary>
public sealed record OutboxItem(string Id, string Method, string Url, string? Body, string Label, DateTime QueuedAt);

/// <summary>What one attempt to send the waiting changes did.</summary>
public sealed record OutboxFlushResult(int Sent, int Rejected, int Waiting, string? Problem = null);

/// <summary>
/// Changes made while the server could not be reached, kept in this browser (localStorage) in the order they were made and
/// sent when the connection is back. Only a request that never got an answer is queued: a refused request (for example a
/// validation error) is shown to the person at once and never waits. The queue is read and written as plain JSON nodes, so it
/// needs no reflection and works in a trimmed WebAssembly build.
/// </summary>
public sealed class OfflineOutbox(IJSRuntime js)
{
    private const string Key = "btui-outbox";
    private List<OutboxItem>? _items;

    public event Action? Changed;

    /// <summary>How many changes are waiting.</summary>
    public int Count => _items?.Count ?? 0;

    public async Task LoadAsync()
    {
        if (_items is not null) return;
        _items = new List<OutboxItem>();
        try
        {
            var raw = await js.InvokeAsync<string?>("localStorage.getItem", Key);
            if (!string.IsNullOrEmpty(raw) && JsonNode.Parse(raw) is JsonArray array)
            {
                foreach (var node in array.OfType<JsonObject>())
                {
                    _items.Add(new OutboxItem(
                        node["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N"),
                        node["method"]?.GetValue<string>() ?? "POST",
                        node["url"]?.GetValue<string>() ?? "",
                        node["body"]?.GetValue<string>(),
                        node["label"]?.GetValue<string>() ?? "A change",
                        node["at"] is { } at && DateTime.TryParse(at.GetValue<string>(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var when) ? when : DateTime.UtcNow));
                }
            }
        }
        catch (Exception ex) when (ex is JSException or InvalidOperationException or System.Text.Json.JsonException or FormatException) { _items = new List<OutboxItem>(); }
        Changed?.Invoke();
    }

    public async Task<IReadOnlyList<OutboxItem>> ItemsAsync()
    {
        await LoadAsync();
        return _items!.ToList();
    }

    public async Task EnqueueAsync(string method, string url, string? body, string label)
    {
        await LoadAsync();
        _items!.Add(new OutboxItem(Guid.NewGuid().ToString("N"), method, url, body, label, DateTime.UtcNow));
        await SaveAsync();
    }

    public async Task RemoveAsync(string id)
    {
        await LoadAsync();
        if (_items!.RemoveAll(i => i.Id == id) > 0) await SaveAsync();
    }

    private async Task SaveAsync()
    {
        var array = new JsonArray();
        foreach (var i in _items!)
        {
            array.Add(new JsonObject
            {
                ["id"] = i.Id, ["method"] = i.Method, ["url"] = i.Url, ["body"] = i.Body, ["label"] = i.Label,
                ["at"] = i.QueuedAt.ToString("O"),
            });
        }
        try { await js.InvokeVoidAsync("localStorage.setItem", Key, array.ToJsonString()); }
        catch (Exception ex) when (ex is JSException or InvalidOperationException) { }
        Changed?.Invoke();
    }
}
