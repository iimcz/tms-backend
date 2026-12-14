using Microsoft.Extensions.Options;

namespace tms_backend.Chat;

internal static class ChatRegistration
{
    /// <summary>Registers chat options, the chat provider, session/document/archive services, tool registry and the two background workers.</summary>
    public static IServiceCollection AddTmsChat(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptionsWithValidateOnStart<ChatOptions>()
            .Bind(configuration.GetSection(ChatOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o => ChatOptions.IsHttpBase(o.OllamaUrl) && ChatOptions.IsHttpBase(o.PublicUiUrl),
                "Chat base URLs must use HTTP or HTTPS without credentials, a query, or a fragment.");
        services.AddHttpClient<IChatProvider, OpenAiChatProvider>(client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton<ChatSessions>();
        services.AddSingleton<ChatDocuments>();
        services.AddSingleton<ArchiveFiles>();
        services.AddSingleton<ArchiveResourceTree>();
        services.AddSingleton<RagWorker>();
        services.AddSingleton<DocumentTools>();
        services.AddSingleton<CollectiveAccessTools>();
        services.AddSingleton<ToolRegistry>();
        services.AddHostedService<ChatTurnService>();
        services.AddHostedService<DocumentIndexingService>();
        return services;
    }
}
