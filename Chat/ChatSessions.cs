using System.Globalization;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace tms_backend.Chat;

/// <summary>A resource selected for a chat turn (archive node); digital objects map to archive object IDs.</summary>
internal sealed record ChatResource(string Kind, string Id, string Label, string[] Path, bool IncludeDescendants)
{
    public const string DigitalObjectKind = "digitalObject";

    public static bool TryParseDigitalObjectId(string? value, out int id) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0;

    public int? ArchiveObjectId => Kind == DigitalObjectKind && TryParseDigitalObjectId(Id, out var id) ? id : null;

    public static int[] ArchiveIds(IEnumerable<ChatResource> resources) =>
        resources.Select(r => r.ArchiveObjectId).OfType<int>().Distinct().ToArray();
}

internal sealed record ItemStatus(string Key, string Status, string? Error);
internal sealed record TurnJob(ChatSession Session, ChatTurn Turn, ChatInput Input);
internal sealed record ChatEvent(string Name, string Data);

/// <summary>In-memory chat session for one user + conversation, holding turns and selected resources.</summary>
internal sealed class ChatSession(Guid ownerId, Guid conversationId)
{
    public Guid Id { get; } = Guid.NewGuid();
    public Guid OwnerId { get; } = ownerId;
    public Guid ConversationId { get; } = conversationId;
    public DateTimeOffset LastAccess { get; set; } = DateTimeOffset.UtcNow;
    public Dictionary<Guid, ChatTurn> Turns { get; } = [];
    public Dictionary<Guid, ChatTurn> Submissions { get; } = [];
    public Dictionary<string, ChatResource> Resources { get; } = [];
}

/// <summary>
/// One turn's event stream: published events are buffered for SSE replay, with idempotency via
/// <see cref="Fingerprint"/> and an event/character budget.
/// </summary>
internal sealed class ChatTurn(string fingerprint)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly List<ChatEvent> _events = [];
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _finished;
    private int _characters;

    public Guid Id { get; } = Guid.NewGuid();
    public string Fingerprint { get; } = fingerprint;
    public CancellationToken Cancellation => _stop.Token;
    public bool Finished { get { lock (_gate) return _finished; } }

    public void Publish(string name, object data)
    {
        lock (_gate)
        {
            if (_finished || Cancellation.IsCancellationRequested) return;
            var json = JsonSerializer.Serialize(data, Json);
            if (_events.Count >= 4096 || _characters + json.Length > 192_000)
                throw new InvalidDataException("The turn exceeded the event limit.");
            _characters += json.Length;
            Append(new(name, json));
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            if (_finished) return;
            _ = _stop.CancelAsync();
            Finish("cancelled");
        }
    }

    public void Finish(string name, object? data = null)
    {
        lock (_gate)
        {
            if (_finished) return;
            _finished = true;
            Append(new(name, data is null ? "{}" : JsonSerializer.Serialize(data, Json)));
        }
    }

    public (ChatEvent[] Events, bool Finished, Task Changed) Read(int after)
    {
        lock (_gate)
            return (_events.Skip(after).ToArray(), _finished, _changed.Task);
    }

    private void Append(ChatEvent item)
    {
        _events.Add(item);
        var previous = _changed;
        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        previous.TrySetResult();
    }
}

/// <summary>
/// In-memory store of chat sessions plus the bounded turn queue. Sessions are reused per
/// user+conversation, pruned when idle, and capped by <c>Chat:MaxSessions</c>.
/// </summary>
internal sealed class ChatSessions(IOptions<ChatOptions> options)
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, ChatSession> _sessions = [];
    private readonly Channel<TurnJob> _jobs =
        Channel.CreateBounded<TurnJob>(new BoundedChannelOptions(options.Value.TurnQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            AllowSynchronousContinuations = false,
        });

    public IAsyncEnumerable<TurnJob> Jobs(CancellationToken token) => _jobs.Reader.ReadAllAsync(token);

    public ChatSession Create(Guid owner, Guid conversation, ChatResource[] resources)
    {
        lock (_gate)
        {
            PruneExpired();
            var session = _sessions.Values.FirstOrDefault(s => s.OwnerId == owner && s.ConversationId == conversation);
            if (session is null)
            {
                if (_sessions.Count >= options.Value.MaxSessions)
                    throw new ChatRequestException(503, "session_capacity", "Chat session capacity has been reached.");
                session = new ChatSession(owner, conversation);
                _sessions.Add(session.Id, session);
            }
            session.LastAccess = DateTimeOffset.UtcNow;
            AddResources(session, resources);
            return session;
        }
    }

    public ChatSession Get(Guid owner, Guid id)
    {
        lock (_gate)
        {
            PruneExpired();
            if (!_sessions.TryGetValue(id, out var session) || session.OwnerId != owner)
                throw new ChatRequestException(404, "session_not_found", "Chat session not found.");
            session.LastAccess = DateTimeOffset.UtcNow;
            return session;
        }
    }

    public ChatTurn GetTurn(Guid owner, Guid sessionId, Guid id)
    {
        lock (_gate)
        {
            var session = Get(owner, sessionId);
            if (!session.Turns.TryGetValue(id, out var turn))
                throw new ChatRequestException(404, "turn_not_found", "Chat turn not found.");
            return turn;
        }
    }

    public void Delete(Guid owner, Guid id)
    {
        lock (_gate)
        {
            Close(Get(owner, id));
        }
    }

    public void CloseConversation(Guid owner, Guid conversation)
    {
        lock (_gate)
        {
            var session = _sessions.Values.FirstOrDefault(s => s.OwnerId == owner && s.ConversationId == conversation);
            if (session is not null) Close(session);
        }
    }

    private void Close(ChatSession session)
    {
        _sessions.Remove(session.Id);
        foreach (var turn in session.Turns.Values) turn.Cancel();
    }

    public ChatResource[] Resources(ChatSession session, ChatResource[]? resources = null)
    {
        lock (_gate)
        {
            if (resources is not null) AddResources(session, resources);
            return session.Resources.Values.ToArray();
        }
    }

    public ChatTurn Start(Guid owner, Guid sessionId, Guid key, ChatInput input, string fingerprint)
    {
        lock (_gate)
        {
            var session = Get(owner, sessionId);
            if (session.Submissions.TryGetValue(key, out var existing))
            {
                if (existing.Fingerprint != fingerprint)
                    throw new ChatRequestException(409, "idempotency_conflict", "The key already has a different payload.");
                return existing;
            }
            if (session.Turns.Values.Any(t => !t.Finished))
                throw new ChatRequestException(409, "turn_in_progress", "A turn is already in progress.");
            if (session.Turns.Count >= options.Value.MaxTurnsPerSession)
                throw new ChatRequestException(409, "session_turn_capacity", "Close the session to start a new one.");

            var turn = new ChatTurn(fingerprint);
            turn.Publish("turn", new { turnId = turn.Id, state = "queued" });
            if (!_jobs.Writer.TryWrite(new(session, turn, input)))
                throw new ChatRequestException(503, "turn_queue_full", "The chat queue is full. Try again.");
            session.Turns.Add(turn.Id, turn);
            session.Submissions.Add(key, turn);
            return turn;
        }
    }

    public void PruneExpired()
    {
        lock (_gate)
        {
            var cutoff = DateTimeOffset.UtcNow.AddMinutes(-options.Value.SessionIdleMinutes);
            foreach (var session in _sessions.Values.Where(s => s.LastAccess < cutoff && s.Turns.Values.All(t => t.Finished)).ToArray())
                _sessions.Remove(session.Id);
        }
    }

    private static void AddResources(ChatSession session, ChatResource[] resources)
    {
        var keys = resources.Select(r => $"{r.Kind}:{r.Id}").Distinct().ToArray();
        if (session.Resources.Count + keys.Count(key => !session.Resources.ContainsKey(key)) > 200)
            throw new ChatRequestException(400, "too_many_resources", "Too many resource selections.");
        foreach (var resource in resources)
        {
            var key = $"{resource.Kind}:{resource.Id}";
            session.Resources.TryAdd(key, resource);
        }
    }
}
