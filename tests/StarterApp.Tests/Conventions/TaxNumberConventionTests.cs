namespace StarterApp.Tests.Conventions;

// A tax number is masked in every answer, or shown by its last digits (docs/decisions/2026-12-26-a-tax-number-is-masked-but-where-the-law-needs-it.md).
public class TaxNumberConventionTests
{
    // Routes made for showing one, each with the law that needs it. A derived project owns this list; such a route is a tax role's alone, and each look is recorded.
    private static readonly Dictionary<string, string> MayShowOne = [];

    [Fact]
    public void NoAnswerHasAFieldNamedForATaxNumber()
    {
        using var app = ApiConventionTests.BuildEndpointMetadataApp();
        var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
            .Select(route => (Name: $"{route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods[0]} /{route.RoutePattern.RawText!.Trim('/')}", Gives: route.Metadata.OfType<Microsoft.AspNetCore.Http.Metadata.IProducesResponseTypeMetadata>().Select(produces => produces.Type).OfType<Type>().ToList()))
            .ToList();
        Assert.Contains(routes, route => FieldsOf(route.Gives).Count > 0);

        var showing = routes.Where(route => FieldsOf(route.Gives).Any(field => StarterApp.ServiceDefaults.Payloads.PayloadSecretMasker.IsTaxNumberName(field))).Select(route => route.Name).ToHashSet(StringComparer.Ordinal);

        Assert.True(!showing.Except(MayShowOne.Keys).Any(), "These answers have a field named for a tax number; show its last digits, or list the route with the law that needs it:\n" + string.Join('\n', showing.Except(MayShowOne.Keys)));
        Assert.Empty(MayShowOne.Keys.Except(showing));
    }

    [Fact]
    public void AFieldNamedForOne_IsSeenAtAnyDepth()
    {
        Assert.Contains(FieldsOf([typeof(List<Payer>)]), StarterApp.ServiceDefaults.Payloads.PayloadSecretMasker.IsTaxNumberName);
        Assert.DoesNotContain(FieldsOf([typeof(CustomerDto)]), StarterApp.ServiceDefaults.Payloads.PayloadSecretMasker.IsTaxNumberName);
    }

    private sealed record Payer(string Name, Details[] Details);

    private sealed record Details(string TaxFileNumber);

    private static HashSet<string> FieldsOf(IEnumerable<Type> roots)
    {
        var (seen, names) = (new HashSet<Type>(), new HashSet<string>(StringComparer.Ordinal));
        var waiting = new Queue<Type>(roots);
        while (waiting.TryDequeue(out var type))
        {
            foreach (var part in type.IsArray ? [type.GetElementType()!] : type.GenericTypeArguments)
                waiting.Enqueue(part);
            if (type.Namespace?.StartsWith("StarterApp.", StringComparison.Ordinal) != true || type.IsEnum || !seen.Add(type))
                continue;
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property.PropertyType != typeof(bool)))
            {
                names.Add(property.Name);
                waiting.Enqueue(property.PropertyType);
            }
        }

        return names;
    }
}
