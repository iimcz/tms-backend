using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace tms_backend.Chat;

internal sealed record ModelImage(string DataUrl);
internal sealed record ModelMessage(string Role, string Text, ModelImage[]? Images = null,
    ModelToolCall[]? Calls = null, string? ToolCallId = null);
internal sealed record ModelToolCall(string Id, string Name, string Arguments);
internal sealed record ModelUsage(int PromptTokens, int CompletionTokens);
internal sealed record ModelReply(string Text, ModelToolCall[] Calls, ModelUsage? Usage);

/// <summary>Chat model completion with streaming text deltas and tool-call support.</summary>
internal interface IChatProvider
{
    /// <summary>Runs one completion round; <paramref name="onText"/> receives streamed text deltas.</summary>
    Task<ModelReply> CompleteAsync(IReadOnlyList<ModelMessage> messages, ToolDefinition[] tools,
        Action<string> onText, CancellationToken token);
}

/// <summary>Talks to an OpenAI-compatible endpoint (Ollama) over SSE, reassembling streamed tool calls.</summary>
internal sealed class OpenAiChatProvider(HttpClient http, IOptions<ChatOptions> options) : IChatProvider
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ModelReply> CompleteAsync(IReadOnlyList<ModelMessage> messages, ToolDefinition[] tools,
        Action<string> onText, CancellationToken token)
    {
        var config = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(config.ProviderTimeoutSeconds));
        token = timeout.Token;
        var endpoint = new Uri(new Uri(config.OllamaUrl.TrimEnd('/') + "/"), "v1/chat/completions");
        var requestBody = new
        {
            model = config.Model,
            messages = messages.Select(Message).ToArray(),
            stream = true,
            stream_options = new { include_usage = true },
            max_tokens = 2048,
            tools = tools.Select(tool => new
            {
                type = "function",
                function = new { name = tool.Name, description = tool.Description, parameters = tool.InputSchema },
            }),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(requestBody, options: Json),
        };
        if (!string.IsNullOrWhiteSpace(config.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        request.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var reader = new StreamReader(stream);
        var text = new StringBuilder();
        var pending = new SortedDictionary<int, PendingCall>();
        ModelUsage? usage = null;
        var completed = false;
        var eventData = new StringBuilder();
        while (await reader.ReadLineAsync(token) is { } line)
        {
            if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (eventData.Length + line.Length > 65_536)
                    throw new InvalidDataException("The provider event exceeded its size limit.");
                if (eventData.Length > 0) eventData.Append('\n');
                eventData.Append(line.AsSpan(5).TrimStart());
                continue;
            }
            if (line.Length != 0 || eventData.Length == 0) continue;
            var data = eventData.ToString();
            eventData.Clear();
            if (data == "[DONE]")
            {
                completed = true;
                break;
            }
            using var packet = JsonDocument.Parse(data);
            var root = packet.RootElement;
            if (root.TryGetProperty("error", out _))
                throw new InvalidDataException("The model reported an error.");
            if (root.TryGetProperty("usage", out var counts) && counts.ValueKind == JsonValueKind.Object)
                usage = new(counts.GetProperty("prompt_tokens").GetInt32(), counts.GetProperty("completion_tokens").GetInt32());
            if (!root.TryGetProperty("choices", out var choices)) continue;
            foreach (var choice in choices.EnumerateArray())
            {
                if (!choice.TryGetProperty("delta", out var delta)) continue;
                if (delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                {
                    var part = content.GetString()!;
                    if (text.Length + part.Length > 32_768)
                        throw new InvalidDataException("The model exceeded the text limit.");
                    text.Append(part);
                    if (part.Length > 0) onText(part);
                }
                if (delta.TryGetProperty("tool_calls", out var calls) && calls.ValueKind == JsonValueKind.Array)
                    foreach (var call in calls.EnumerateArray()) AddCall(pending, call);
            }
        }
        if (!completed)
            throw new InvalidDataException("The model stream ended before completion.");

        var toolsCalled = pending.Values.Select(call =>
        {
            if (string.IsNullOrEmpty(call.Id) || call.Name.Length == 0)
                throw new InvalidDataException("The model returned an incomplete tool call.");
            return new ModelToolCall(call.Id, call.Name.ToString(), call.Arguments.ToString());
        }).ToArray();
        if (toolsCalled.Select(call => call.Id).Distinct().Count() != toolsCalled.Length)
            throw new InvalidDataException("The model returned duplicate tool-call IDs.");
        return new(text.ToString(), toolsCalled, usage);
    }

    private static object Message(ModelMessage message)
    {
        if (message.Role == "tool")
            return new { role = message.Role, content = message.Text, tool_call_id = message.ToolCallId };
        if (message.Calls is { Length: > 0 })
            return new { role = message.Role, content = message.Text, tool_calls = message.Calls.Select(call => new
            {
                id = call.Id,
                type = "function",
                function = new { name = call.Name, arguments = call.Arguments },
            }) };
        if (message.Images is not { Length: > 0 })
            return new { role = message.Role, content = message.Text };

        var content = new List<object> { new { type = "text", text = message.Text } };
        content.AddRange(message.Images.Select(image => new { type = "image_url", image_url = new { url = image.DataUrl } }));
        return new { role = message.Role, content };
    }

    private static void AddCall(SortedDictionary<int, PendingCall> pending, JsonElement call)
    {
        var index = call.GetProperty("index").GetInt32();
        if (index is < 0 or >= 4) throw new InvalidDataException("Too many tool calls in a model response.");
        if (!pending.TryGetValue(index, out var state))
            pending.Add(index, state = new());
        if (call.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
        {
            var value = id.GetString();
            if (value?.Length > 256 || state.Id != null && state.Id != value)
                throw new InvalidDataException("Invalid tool-call ID.");
            state.Id = value;
        }
        if (call.TryGetProperty("function", out var function))
        {
            if (function.TryGetProperty("name", out var name)) state.Name.Append(name.GetString());
            if (function.TryGetProperty("arguments", out var args)) state.Arguments.Append(args.GetString());
        }
        if (state.Name.Length > 100 || state.Arguments.Length > 8192)
            throw new InvalidDataException("The model exceeded the tool-call size limit.");
    }

    private sealed class PendingCall
    {
        public string? Id { get; set; }
        public StringBuilder Name { get; } = new();
        public StringBuilder Arguments { get; } = new();
    }
}
