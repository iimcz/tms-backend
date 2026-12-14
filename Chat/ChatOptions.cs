using System.ComponentModel.DataAnnotations;

namespace tms_backend.Chat;

/// <summary>Chat assistant settings, bound from the <c>Chat</c> configuration section; all limits are validated.</summary>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    [Required, Url]
    public string OllamaUrl { get; init; } = "http://192.168.22.54:11434/";
    [Required]
    public string Model { get; init; } = "qwen3.8:latest";
    [Required]
    public string EmbeddingModel { get; init; } = "nomic-embed-text";
    public string? ApiKey { get; init; }
    [Required, Url]
    public string PublicUiUrl { get; init; } = "http://localhost:5173/";
    [Required]
    public string DataDirectory { get; init; } = "chat-data";
    public string? PythonExecutable { get; init; }
    [Range(512, 2_000_000)]
    public int ContextWindow { get; init; } = 4096;
    public bool SupportsImages { get; init; }
    [Range(1, 2_097_152)]
    public int MaxDocumentBytes { get; init; } = 2_097_152;
    [Range(1, 268_435_456)]
    public int MaxArchiveDocumentBytes { get; init; } = 67_108_864;
    [Range(1, 10_000)]
    public int MaxSessions { get; init; } = 200;
    [Range(1, 200)]
    public int MaxTurnsPerSession { get; init; } = 20;
    [Range(1, 1000)]
    public int TurnQueueCapacity { get; init; } = 16;
    [Range(1, 1440)]
    public int SessionIdleMinutes { get; init; } = 60;
    [Range(1, 3600)]
    public int TurnTimeoutSeconds { get; init; } = 180;
    [Range(1, 3600)]
    public int ProviderTimeoutSeconds { get; init; } = 90;
    [Range(1, 3600)]
    public int WorkerTimeoutSeconds { get; init; } = 120;
    [Range(1, 14_400)]
    public int RebuildTimeoutSeconds { get; init; } = 3600;
    [Range(1, 100_000)]
    public int MaxStoredDocuments { get; init; } = 1000;

    internal static bool IsHttpBase(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url)
        && (url.Scheme is "http" or "https")
        && url.Query.Length == 0 && url.Fragment.Length == 0 && url.UserInfo.Length == 0;
}
