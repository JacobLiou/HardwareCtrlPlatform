using Device.Plugin.Contracts;

namespace Device.Plugin.Runtime;

public static class RetryGuard
{
    public static bool CanRetryAutomatically(
        InvocationResult result,
        ActionDescriptor action,
        bool wasDispatched)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(action);

        if (result.Status == InvocationStatus.Succeeded ||
            result.Status == InvocationStatus.Cancelled ||
            result.Completion == CompletionCertainty.Unknown)
        {
            return false;
        }

        return action.RetrySafety switch
        {
            RetrySafety.NotAllowed => false,
            RetrySafety.BeforeDispatchOnly => !wasDispatched,
            RetrySafety.Allowed => result.Status == InvocationStatus.Failed &&
                result.Completion == CompletionCertainty.Certain,
            _ => false
        };
    }
}
