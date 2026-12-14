namespace tms_backend.Chat;

/// <summary>Request failure carrying an HTTP status and a stable machine-readable code; translated to a JSON result by the chat endpoint filter.</summary>
internal sealed class ChatRequestException(int status, string code, string message) : Exception(message)
{
    public IResult ToResult() => Results.Json(new { code, message = Message }, statusCode: status);
}
