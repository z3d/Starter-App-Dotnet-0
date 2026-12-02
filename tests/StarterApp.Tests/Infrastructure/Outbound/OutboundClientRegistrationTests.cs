namespace StarterApp.Tests.Infrastructure.Outbound;

public class OutboundClientRegistrationTests
{
    public static TheoryData<string> Clients() => [.. OutboundHost.Clients.Keys];

    [Theory]
    [MemberData(nameof(Clients))]
    public async Task ServiceDiscovery_StillResolvesEachClientsAddresses(string client)
    {
        await using var host = new OutboundHost();

        await Waits.Finished(host.Post(client, address: OutboundHost.DiscoveredAddress), "the discovered call to answer");

        Assert.Equal(OutboundHost.ResolvedAddress.Authority, host.Endpoint(client).Attempts.Single().Uri!.Authority);
    }
}
