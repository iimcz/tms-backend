namespace tms_backend.MCPTools.RAG;

/// <summary>The document types accepted for chat uploads/archive indexing, mapped to media types.</summary>
internal static class RagDocumentTypes
{
    // Keep the media types aligned with the converters and UTF-8 fallback in rag.py.
    private static readonly Dictionary<string, string> MediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".txt"] = "text/plain",
        [".md"] = "text/markdown",
        [".csv"] = "text/plain",
        [".tsv"] = "text/plain",
        [".pdf"] = "application/pdf",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".html"] = "text/html",
        [".htm"] = "text/html",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".m4a"] = "audio/mp4",
        [".aac"] = "audio/aac",
        [".flac"] = "audio/flac",
        [".ogg"] = "audio/ogg",
        [".opus"] = "audio/opus",
        [".wma"] = "audio/x-ms-wma",
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/x-m4v",
        [".mkv"] = "video/x-matroska",
        [".avi"] = "video/x-msvideo",
        [".mov"] = "video/quicktime",
        [".webm"] = "video/webm",
        [".mpg"] = "video/mpeg",
        [".mpeg"] = "video/mpeg",
    };

    public static IEnumerable<string> Extensions => MediaTypes.Keys;

    public static string? MediaTypeFor(string filename) => MediaTypes.GetValueOrDefault(Path.GetExtension(filename));
}
