namespace tms_backend.MCPTools.RAG;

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
    };

    public static IEnumerable<string> Extensions => MediaTypes.Keys;

    public static string? MediaTypeFor(string filename) => MediaTypes.GetValueOrDefault(Path.GetExtension(filename));
}
