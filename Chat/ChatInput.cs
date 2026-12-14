using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace tms_backend.Chat;

/// <summary>
/// A validated chat turn: autonomy level, message history, and the CollectiveAccess digital
/// object IDs selected for this turn.
/// </summary>
internal sealed record ChatInput(string AutonomyLevel, ModelMessage[] Messages, int[] ArchiveObjectIds)
{
    private const int MaxText = 24_000;

    public static ChatInput Parse(JsonElement body, bool supportsImages)
    {
        if (Text(body, "autonomyLevel") is not ("strict" or "balanced" or "open") ||
            !body.TryGetProperty("messages", out var history) ||
            history.ValueKind != JsonValueKind.Array || history.GetArrayLength() is < 1 or > 200)
            throw InvalidTurn();

        var messages = new List<ModelMessage>();
        foreach (var message in history.EnumerateArray())
        {
            switch (Text(message, "role"))
            {
                case "user":
                    var content = Text(message, "text") ?? throw InvalidTurn();
                    var input = new StringBuilder(content.Length <= MaxText ? content : throw InvalidTurn());
                    foreach (var document in Items(message, "documents", 30))
                    {
                        if (Guid.TryParse(Text(document, "documentId"), out var documentId))
                            input.AppendLine().Append("[Attachment ").Append(documentId).Append("] ")
                                .Append(Bound(Text(document, "name"), 255));
                    }
                    var images = supportsImages
                        ? Items(message, "images", 8).Select(Image).Where(i => i != null).Cast<ModelImage>().ToArray()
                        : [];
                    messages.Add(new("user", input.ToString(), images));
                    break;
                case "assistant":
                    var historyText = new StringBuilder();
                    foreach (var step in Items(message, "steps", 100))
                    {
                        switch (Text(step, "type"))
                        {
                            case "text":
                                historyText.AppendLine(Bound(Text(step, "text"), MaxText));
                                break;
                            case "tool":
                                historyText.Append("[Previous tool ").Append(Bound(Text(step, "name"), 100))
                                    .Append("] ").AppendLine(Bound(Text(step, "result"), 6500));
                                break;
                        }
                        if (historyText.Length >= MaxText) break;
                    }
                    if (historyText.Length > 0)
                        messages.Add(new("assistant", Bound(historyText.ToString(), MaxText)));
                    break;
                default:
                    throw InvalidTurn();
            }
        }
        if (messages.LastOrDefault()?.Role != "user") throw InvalidTurn();
        var hints = Items(body, "documentIds", 30)
            .Select(id => id.ValueKind == JsonValueKind.String && Guid.TryParse(id.GetString(), out var parsed)
                ? parsed.ToString() : throw InvalidTurn()).ToArray();
        if (hints.Length > 0)
            messages[^1] = messages[^1] with { Text = messages[^1].Text + "\nDocument hints: " + string.Join(", ", hints) };

        var objectIds = new HashSet<int>();
        foreach (var resource in Items(body, "resources", 200).Concat(Items(history[history.GetArrayLength() - 1], "resources", 200)))
            if (Text(resource, "kind") == ChatResource.DigitalObjectKind &&
                ChatResource.TryParseDigitalObjectId(Text(resource, "id"), out var id))
                objectIds.Add(id);
        if (objectIds.Count > 200) throw InvalidTurn();
        if (objectIds.Count > 0)
        {
            var ids = string.Join(", ", objectIds.Select(id => id.ToString(CultureInfo.InvariantCulture)));
            messages[^1] = messages[^1] with { Text = messages[^1].Text + "\nSelected CollectiveAccess Digital Object record IDs: " + ids };
        }

        return new(Text(body, "autonomyLevel")!, messages.ToArray(), objectIds.ToArray());
    }

    public static string Fingerprint(JsonElement body)
    {
        using var bytes = new MemoryStream();
        using (var writer = new Utf8JsonWriter(bytes))
            WriteCanonical(writer, body);
        return Convert.ToHexString(SHA256.HashData(bytes.GetBuffer().AsSpan(0, (int)bytes.Length)));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement node)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in node.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in node.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }

    private static ModelImage? Image(JsonElement image)
    {
        var data = Text(image, "dataUrl");
        if (data is null) return null;
        var comma = data.IndexOf(',');
        if (comma < 0 || data.Length > 2_800_000) throw InvalidTurn();
        var bytes = new byte[(data.Length - comma) / 4 * 3];
        if (!Convert.TryFromBase64Chars(data.AsSpan(comma + 1), bytes, out var length) || length < 12)
            throw InvalidTurn();
        var valid = data[..comma] switch
        {
            "data:image/png;base64" => bytes.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "data:image/jpeg;base64" => bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255,
            "data:image/webp;base64" => bytes.AsSpan().StartsWith("RIFF"u8) && bytes.AsSpan(8).StartsWith("WEBP"u8),
            _ => false,
        };
        if (!valid) throw InvalidTurn();
        return new(data);
    }

    private static IEnumerable<JsonElement> Items(JsonElement obj, string property, int limit)
    {
        if (!obj.TryGetProperty(property, out var value)) return [];
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > limit) throw InvalidTurn();
        return value.EnumerateArray();
    }

    private static string? Text(JsonElement obj, string property) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Bound(string? text, int limit) => text is null ? "" : text[..Math.Min(text.Length, limit)];
    private static ChatRequestException InvalidTurn() => new(400, "invalid_turn", "The turn payload is invalid.");
}
