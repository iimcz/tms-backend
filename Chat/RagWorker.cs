using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace tms_backend.Chat;

internal sealed record RagPassage(Guid DocumentId, string Origin, int Start, string Text);
internal sealed record RagResponse(RagPassage[] Passages, int Indexed);
internal sealed record RagIndexDocument(Guid DocumentId, string Origin, string Path, string MediaType);

/// <summary>
/// Runs the Python RAG worker (<c>MCPTools/RAG/rag.py</c>) as a subprocess against Chroma indexes
/// under the data directory. Index operations are serialized; rebuilds build a new generation and
/// swap the active pointer only after a successful commit.
/// </summary>
internal sealed class RagWorker(IOptions<ChatOptions> options, IWebHostEnvironment environment,
    ILogger<RagWorker> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _worker = new(1);
    private string IndexRoot => Path.Combine(
        Path.GetFullPath(options.Value.DataDirectory, environment.ContentRootPath), "indexes");
    private string ActiveFile => Path.Combine(IndexRoot, "active");

    private string ActiveIndex()
    {
        if (!File.Exists(ActiveFile)) return "initial";
        var value = File.ReadAllText(ActiveFile);
        return Guid.TryParseExact(value, "N", out _) ? value : throw new InvalidDataException("Invalid active index.");
    }

    public async Task<RagResponse> RunAsync(object job, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.WorkerTimeoutSeconds));
        var token = timeout.Token;
        try
        {
            await _worker.WaitAsync(token);
            try
            {
                return await RunProcessAsync(job, Path.Combine(IndexRoot, ActiveIndex()), token);
            }
            finally
            {
                _worker.Release();
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The document worker timed out.");
        }
    }

    public async Task RebuildAsync(RagIndexDocument[] documents, Func<Action, Task<bool>> commit, CancellationToken token)
    {
        var generation = Guid.NewGuid().ToString("N");
        var path = Path.Combine(IndexRoot, generation);
        Directory.CreateDirectory(path);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.RebuildTimeoutSeconds));
            var response = await RunProcessAsync(new { operation = "rebuild", documents }, path, timeout.Token);
            if (response.Indexed != documents.Length)
                throw new InvalidDataException("The replacement index is incomplete.");

            await _worker.WaitAsync(token);
            try
            {
                await commit(() => Publish(generation));
            }
            finally
            {
                _worker.Release();
            }
        }
        finally
        {
            if (ActiveIndex() != generation) Directory.Delete(path, recursive: true);
        }
    }

    private void Publish(string generation)
    {
        var stagingPointer = ActiveFile + ".tmp";
        using (var pointer = new FileStream(stagingPointer, FileMode.Create, FileAccess.Write))
        {
            pointer.Write(Encoding.ASCII.GetBytes(generation));
            pointer.Flush(flushToDisk: true);
        }
        File.Move(stagingPointer, ActiveFile, overwrite: true);
        foreach (var path in Directory.EnumerateDirectories(IndexRoot))
        {
            var name = Path.GetFileName(path);
            if (name != generation && (name == "initial" || Guid.TryParseExact(name, "N", out _)))
                Directory.Delete(path, recursive: true);
        }
    }

    private async Task<RagResponse> RunProcessAsync(object job, string indexPath, CancellationToken token)
    {
        var settings = options.Value;
        var executable = settings.PythonExecutable ?? Path.Combine(environment.ContentRootPath, ".venv",
            OperatingSystem.IsWindows() ? "Scripts/python.exe" : "bin/python");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "MCPTools", "RAG", "rag.py"));
        start.Environment["TMS_OLLAMA_URL"] = settings.OllamaUrl;
        start.Environment["TMS_EMBEDDING_MODEL"] = settings.EmbeddingModel;
        start.Environment["TMS_CHROMA_DIR"] = indexPath;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the RAG worker.");
        try
        {
            var output = ReadOutputAsync(process.StandardOutput, token);
            var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, token);
            await using (var input = process.StandardInput)
            {
                await input.WriteAsync(JsonSerializer.Serialize(job, Json).AsMemory(), token);
            }
            var result = await output;
            await errors;
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0)
            {
                logger.LogWarning("RAG worker exited with code {ExitCode}", process.ExitCode);
                throw new InvalidOperationException("Document processing failed.");
            }

            return JsonSerializer.Deserialize<RagResponse>(result, Json)
                ?? throw new InvalidDataException("The RAG worker returned no result.");
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    private static async Task<string> ReadOutputAsync(StreamReader reader, CancellationToken token)
    {
        var output = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer, token)) != 0)
        {
            if (output.Length + read > 65_536)
                throw new InvalidDataException("The RAG worker exceeded its output limit.");
            output.Append(buffer, 0, read);
        }
        return output.ToString();
    }
}
