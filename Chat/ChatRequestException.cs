namespace tms_backend.Chat;

internal sealed class ChatRequestException(int status, string code, string message) : Exception(message)
{
    public IResult ToResult() => Results.Json(new { code, message = Message }, statusCode: status);
}
