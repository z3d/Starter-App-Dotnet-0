namespace StarterApp.Tests.SyntheticModules.Modules.Assistant;

public static class AssistantModule
{
    public static IServiceCollection AddAssistantModule(this IServiceCollection services) =>
        services.AddSingleton<Contracts.IAssistantAnswers, EchoAnswers>();

    private sealed class EchoAnswers : Contracts.IAssistantAnswers
    {
        public Task<string> AnswerAsync(string question, CancellationToken cancellationToken) => Task.FromResult(question);
    }
}
