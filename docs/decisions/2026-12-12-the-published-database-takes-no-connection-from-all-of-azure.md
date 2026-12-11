# The published database takes no connection from all of Azure: the apps reach it through a private endpoint

- **Date:** 2026-12-12
- **Decided by:** the owner, on 12 December 2026
- **Status:** Accepted

The owner's decision on 12 December 2026, in one word: "remove". The published PostgreSQL flexible server carried Aspire's `AllowAllAzureIps` firewall rule (`startIpAddress` and `endIpAddress` both `0.0.0.0`), which lets any address inside Azure, anyone's subscription included, open a connection; sign-in was Entra-only (`passwordAuth: 'Disabled'`), and that was the rule's only defence. An outside reviewer noted it and `docs/GETTING-STARTED.md` stated it. It was chosen against keeping the rule and recording it (Entra-only sign-in as the defence), and against making it a question each derived project answers.

## What replaces it

Private access. Published, the AppHost adds a virtual network (`vnet`, `10.20.0.0/16`) with two subnets: `apps-subnet` (`10.20.0.0/23`, delegated to `Microsoft.App/environments`), which the Container Apps environment `aca` is integrated with (`WithDelegatedSubnet`), and `private-endpoints-subnet` (`10.20.2.0/27`), which holds a private endpoint to the server (`AddPrivateEndpoint(postgres)`). Aspire then generates, for the server, `publicNetworkAccess: 'Disabled'` and no firewall rule at all; a private DNS zone `privatelink.postgres.database.azure.com` linked to the network; and the endpoint with the `postgresqlServer` group and its DNS zone group. The API, the worker and the migrator job run in that environment, resolve the server's usual name to the endpoint's private address and connect over the network. Nothing else changed: the connection strings, the Entra sign-in, the logins. Run mode is unchanged (the local container).

This is the first of the three paths the owner's brief ranked, and the one the documentation recommends. The others were not needed: firewall rules for the environment's outbound addresses would still leave the server on a public endpoint, and the environment's outbound address is not an output the generated Bicep exposes without a NAT gateway of its own; and a loud gap with no path was only for the case where neither could be expressed.

Aspire's own code removes the rule: `CreatePostgreSqlFlexibleServer` adds `postgreSqlFirewallRule_AllowAllAzureIps` only "when not using private endpoints", and the run-mode-only `AllowAllIps` rule sits inside the same condition, so neither can appear once the endpoint exists. `PublishedShapeTests` holds it whatever Aspire does next: the published server has `publicNetworkAccess: 'Disabled'` and no firewall rule starting at `0.0.0.0` or ending at `255.255.255.255`, by any name; and the endpoint, the DNS zone and the environment's subnet are present and point at the same network. Each test was broken once on purpose (the endpoint removed; an open rule added under another name) and failed.

## What it costs, and what to know

- **Evaluation-only APIs.** `AddAzureVirtualNetwork`, `AddSubnet`, `WithDelegatedSubnet` and `AddPrivateEndpoint` (`Aspire.Hosting.Azure.Network` 17.0.1, the same version as every other Aspire.Hosting package) are marked `ASPIREAZURE003`, "for evaluation purposes only and is subject to change or removal in future updates". The AppHost's project file lets them through with `NoWarn`, the way it already does `ASPIREAZURE002` for the migrator's job. An Aspire upgrade that changes them fails the build or `PublishedShapeTests`, not a deployment.
- **An environment cannot move into a network.** Container Apps assigns addresses "from a subnet range that you define as the environment is created", and the subnet size cannot change afterwards. A derived project that has already deployed this stack recreates its Container Apps environment on its next deployment; one that has not deployed is unaffected.
- **Cost.** A virtual network, a private endpoint and a private DNS zone, each billed; the environment's own managed resources (a load balancer, a public address for egress) are billed when it runs in a network of one's own.
- **Only the database moved.** Redis, Blob Storage, Service Bus and the Key Vault keep their public endpoints with Entra sign-in; giving them private endpoints too is the same call on the same subnet, not done here.
- **A person or tool outside the network** (a support script in `scripts/reporting/`, a developer's psql) can no longer reach the published server. They need a machine in, or peered with, the network, or a temporary firewall rule for one address, removed afterwards.

## Not proven

Nothing is deployed. That the generated Bicep deploys, that the environment integrates with the delegated `/23` subnet, that name resolution inside the environment returns the endpoint's private address, and that the migrator, the API and the worker connect, are proven only by the publish output and `PublishedShapeTests`; the first deployment checks them.

## Sources

- https://source.dot.net/Aspire.Hosting.Azure.PostgreSQL/AzurePostgresExtensions.cs.html (read 12 December 2026): "// Only add firewall rules when not using private endpoints" `if (!hasPrivateEndpoint)`, the `AllowAllAzureIps` rule from `0.0.0.0` to `0.0.0.0` inside it, the `AllowAllIps` rule inside it under `IsRunMode`, and "// When using private endpoints, disable public network access."
- https://aspire.dev/integrations/cloud/azure/azure-virtual-network/ (read 12 December 2026): "Adding a private endpoint automatically disables public network access on the target resource." and `builder.AddAzureContainerAppEnvironment("aca-env").WithDelegatedSubnet(acaSubnet);`
- https://source.dot.net/Aspire.Hosting.Azure.Network/AzurePrivateEndpointExtensions.cs.html (read 12 December 2026): `AddPrivateEndpoint` creates the private DNS zone and its link to the network, and adds `PrivateEndpointTargetAnnotation` to the target only in publish mode.
- https://learn.microsoft.com/en-us/azure/postgresql/flexible-server/concepts-networking-private-link (read 12 December 2026): Private Link "is a recommended alternative to the networking capabilities provided by virtual network integration." "If you don't configure any public traffic or service endpoint and you create private endpoints, the Azure Database for PostgreSQL flexible server is accessible only through private endpoints." "Private endpoint Private DNS zone configurations automatically generate only if you use the recommended naming scheme: `privatelink.postgres.database.azure.com`."
- https://learn.microsoft.com/en-us/azure/container-apps/custom-virtual-networks (read 12 December 2026), workload profile environments: "The minimum subnet size required for virtual network integration is `/27`." "You must delegate your subnet to `Microsoft.App/environments`." "Select your subnet size carefully. You can't modify subnet sizes after you create a Container Apps environment." "Network addresses are assigned from a subnet range that you define as the environment is created."

**Re-add trigger:** none for an allow-all rule. A client that must reach the published database from outside the network gets a rule for its own address, recorded with its reason, or a peering; never `0.0.0.0`.
