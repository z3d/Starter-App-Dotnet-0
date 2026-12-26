using System.Text;
using Microsoft.AspNetCore.Http.Metadata;

namespace StarterApp.Tests.Infrastructure.Validation;

public class MaskedValuesMiddlewareTests
{
    [Theory]
    [InlineData("taxFileNumber", "***TAXNUM***", true)]
    [InlineData("note", " ***SECRET*** ", true)]
    [InlineData("taxFileNumber", "***782", true)]
    [InlineData("taxFileNumber", "\u2022\u2022\u2022782", true)]
    [InlineData("taxFileNumber", "xxx xxx 782", true)]
    [InlineData("taxIdentificationNumber", "078-**-****", true)]
    [InlineData("reference", "\u2022\u2022\u2022\u2022 4242", true)]
    [InlineData("taxFileNumber", "ending 782", true)]
    [InlineData("taxFileNumber", "Ends in 782", true)]
    [InlineData("card", "**** 4242", true)]
    [InlineData("note", "* 2024", false)]
    [InlineData("note", "\u2022 2024", false)]
    [InlineData("note", "ending 2024", false)]
    [InlineData("taxFileNumber", "123 456 782", false)]
    [InlineData("nino", "QQ 12 34 56 C", false)]
    [InlineData("note", "The archive shows ***TAXNUM*** there", false)]
    [InlineData("note", "**Bold** and 5 * 12", false)]
    [InlineData("note", "***", false)]
    [InlineData("name", "XXX 12", false)]
    public void AMask_IsKnownFromAValue(string field, string value, bool isAMask)
    {
        Assert.Equal(isAMask, MaskedValuesMiddleware.IsAMask(field, value));
    }

    [Theory]
    [InlineData("""{"name":"Ada","holders":[{"taxFileNumber":"***782"}]}""", typeof(Save), "holders[0].taxFileNumber")]
    [InlineData("""{"name":"Ada","holders":[{"taxFileNumber":"123456782"}]}""", typeof(Save), null)]
    [InlineData("""{"name":""", typeof(Save), null)]
    [InlineData("""{"said":{"taxFileNumber":"***782"}}""", typeof(Ask), null)]
    [InlineData("""{"taxFileNumber":"***782"}""", typeof(Plain), "taxFileNumber")]
    public async Task ACommandWithOne_IsRefused_AndNotHandled(string body, Type request, string? refused)
    {
        var handled = false;
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AcceptsMetadata(["application/json"], request)), "save"));

        await new MaskedValuesMiddleware(_ =>
        {
            handled = true;
            return Task.CompletedTask;
        }).InvokeAsync(context);

        Assert.Equal(refused is null, handled);
        Assert.Equal(0, context.Request.Body.Position);
        if (refused is null)
            return;
        Assert.Equal(400, context.Response.StatusCode);
        Assert.Contains(refused, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()), StringComparison.Ordinal);
    }

    private sealed class Save : ICommand;

    private sealed class Plain;

    private sealed class Ask : IQuery<string>;
}
