namespace StarterApp.SharedKernel.Abstractions;

public interface IStatusTransitions<TStatus> where TStatus : struct, Enum
{
    static abstract bool IsFinal(TStatus status);

    static abstract bool CanTransition(TStatus from, TStatus to);
}
