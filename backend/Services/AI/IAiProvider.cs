namespace Backend.Services.AI;

// An inference backend (Ollama today; others can be added later).
// Implementations throw AiProviderException for expected failures and
// must never let users reach the inference server directly.
public interface IAiProvider
{
    string Name { get; }

    Task<AiResponse> GenerateAsync(
        AiRequest request,
        CancellationToken cancellationToken);

    IAsyncEnumerable<AiStreamChunk> StreamAsync(
        AiRequest request,
        CancellationToken cancellationToken);

    Task<bool> IsAvailableAsync(
        CancellationToken cancellationToken);

    Task<AiProviderStatus> GetStatusAsync(
        CancellationToken cancellationToken);
}
