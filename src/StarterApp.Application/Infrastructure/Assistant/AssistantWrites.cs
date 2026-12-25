namespace StarterApp.Application.Infrastructure.Assistant;

// What the assistant may propose; a write that is not here is not offered. A derived project owns this file and lists its own routes. Before one goes in: does it move money, set who is paid, open somebody's private record, or do what only the page made for it explains? Then it is kept out.
public static class AssistantWrites
{
    public static readonly IReadOnlySet<string> MayPropose = new HashSet<string>(StringComparer.Ordinal)
    {
        "DELETE /api/v1/customers/{id}",
        "DELETE /api/v1/products/{id}",
        "POST /api/v1/customers",
        "POST /api/v1/orders",
        "POST /api/v1/orders/{id}/cancel",
        "POST /api/v1/products",
        "PUT /api/v1/customers/{id}",
        "PUT /api/v1/orders/{id}/status",
        "PUT /api/v1/products/{id}",
        "PUT /api/v1/settings/appearance",
    };

    // Each with why. EveryWriteOfTheApi_IsInTheAssistantsList_OrIsKeptOutOfItWithTheReason fails on a write in neither list.
    public static readonly IReadOnlyDictionary<string, string> KeptOut = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["POST /api/v1/assistant/turns"] = "The assistant's own.",
        ["POST /api/v1/client-events"] = "Sent by the web app itself, by nobody who is signed in.",
    };
}
