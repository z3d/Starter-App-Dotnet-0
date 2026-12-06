using Anthropic;
using Anthropic.Models.Messages;
using Microsoft.Extensions.Options;
using StarterApp.Application.Infrastructure.Upstream;

namespace StarterApp.Application.Infrastructure.Assistant;

public sealed class ClaudeAssistantModel : IAssistantModel, IDisposable
{
    public const string HttpClientName = "assistant-model";

    private readonly AnthropicClient _client;
    private readonly TimeSpan _budget;
    private readonly TimeProvider _time;

    public ClaudeAssistantModel(IHttpClientFactory httpClientFactory, IOptions<AssistantOptions> options, TimeProvider time)
    {
        _client = new AnthropicClient
        {
            ApiKey = options.Value.ApiKey,
            HttpClient = httpClientFactory.CreateClient(HttpClientName),
            // The SDK's own per-attempt limit runs on the wall clock; the pipeline's attempt timeout and the turn budget run on TimeProvider.
            Timeout = Timeout.InfiniteTimeSpan,
        };
        _budget = TimeSpan.FromSeconds(options.Value.TurnTimeoutSeconds);
        _time = time;
    }

    // The SDK waits between its own retries outside the pipeline, so the turn's budget is held here.
    public async Task<Message> CreateAsync(MessageCreateParams parameters, CancellationToken cancellationToken)
    {
        using var budget = new CancellationTokenSource(_budget, _time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, budget.Token);
        try
        {
            return await _client.Messages.Create(parameters, either.Token);
        }
        catch (OperationCanceledException spent) when (budget.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw UpstreamServiceException.NotAnswered(HttpClientName, spent);
        }
    }

    public void Dispose() => _client.Dispose();
}
