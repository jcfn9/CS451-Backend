using Microsoft.Extensions.Options;

namespace Backend.Services.AI;

public static class AiServiceCollectionExtensions
{
    // Registers everything the AI assistant needs. Which provider answers is
    // chosen by "Ai:Provider" in appsettings ("Mock" or "Ollama"), so moving
    // to the OptiPlex is a configuration change, not a code change.
    public static IServiceCollection AddAiAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .Validate(o => o.Provider is AiProviderNames.Mock or AiProviderNames.Ollama,
                $"Ai:Provider must be \"{AiProviderNames.Mock}\" or \"{AiProviderNames.Ollama}\".")
            .Validate(o => o.MaxToolCallsPerRequest is >= 0 and <= 10, "Ai:MaxToolCallsPerRequest must be 0-10.")
            .Validate(o => o.HistoryMessageLimit is >= 2 and <= 100, "Ai:HistoryMessageLimit must be 2-100.")
            .Validate(o => o.MaxMessageLength is >= 1 and <= 4000, "Ai:MaxMessageLength must be 1-4000.")
            .ValidateOnStart();

        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .Validate(o => Uri.TryCreate(o.BaseUrl, UriKind.Absolute, out var uri) &&
                           (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps),
                "Ollama:BaseUrl must be an http(s) URL.")
            .Validate(o => !string.IsNullOrWhiteSpace(o.Model), "Ollama:Model is required.")
            .Validate(o => o.TimeoutSeconds is >= 1 and <= 3600, "Ollama:TimeoutSeconds must be 1-3600.")
            .ValidateOnStart();

        services.AddHttpClient<OllamaAiProvider>();
        services.AddSingleton<MockAiProvider>();

        services.AddScoped<IAiProvider>(sp =>
            sp.GetRequiredService<IOptions<AiOptions>>().Value.Provider == AiProviderNames.Ollama
                ? sp.GetRequiredService<OllamaAiProvider>()
                : sp.GetRequiredService<MockAiProvider>());

        services.AddSingleton<IAiPromptService, AiPromptService>();
        services.AddSingleton<IAiCapabilityRegistry, AiCapabilityRegistry>();
        services.AddScoped<IFinancialContextService, FinancialContextService>();
        services.AddScoped<IAiActionService, AiActionService>();
        services.AddScoped<IAiToolRegistry, AiToolRegistry>();
        services.AddScoped<IAiConversationService, AiConversationService>();
        services.AddScoped<IAiOrchestrator, AiOrchestrator>();

        return services;
    }
}
