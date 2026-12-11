namespace StarterApp.Tests.SyntheticModules.Modules.Assistant.Contracts;

public interface IAssistantAnswers
{
    Task<string> AnswerAsync(string question, CancellationToken cancellationToken);
}
