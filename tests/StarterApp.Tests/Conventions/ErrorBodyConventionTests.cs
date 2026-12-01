namespace StarterApp.Tests.Conventions;

public class ErrorBodyConventionTests
{
    internal static readonly Regex ErrorResultWithBody = new(
        @"\b(?:Typed)?Results\s*\.\s*(?<helper>BadRequest|NotFound|Conflict|UnprocessableEntity)\s*(?:<[^>()]*>)?\s*\((?>\s*)(?!\))",
        RegexOptions.CultureInvariant);

    [Fact]
    public void ErrorResults_CarryNoBodyOfTheirOwn()
    {
        var sources = Directory.EnumerateFiles(Path.Combine(TestPaths.RepoRoot, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(file))
            .ToList();

        Assert.NotEmpty(sources);

        var failures = new List<string>();
        foreach (var file in sources)
        {
            var text = File.ReadAllText(file);
            foreach (Match match in ErrorResultWithBody.Matches(text))
            {
                var line = text.AsSpan(0, match.Index).Count('\n') + 1;
                failures.Add($"{Path.GetRelativePath(TestPaths.RepoRoot, file)}:{line} Results.{match.Groups["helper"].Value}(...) sends its argument as the body");
            }
        }

        Assert.True(failures.Count == 0,
            "An error response is application/problem+json. Return the status with no body and UseStatusCodePages writes the problem, " +
            "or put the detail in Results.Problem(detail: ..., statusCode: ...) or Results.ValidationProblem(...):\n" +
            string.Join("\n", failures));
    }

    [Theory]
    [InlineData("return Results.BadRequest(\"ID in URL does not match\");")]
    [InlineData("return Results.BadRequest($\"Invalid status '{status}'\");")]
    [InlineData("return TypedResults.NotFound(new { id });")]
    [InlineData("return Results.Conflict(error);")]
    [InlineData("return Results.UnprocessableEntity<string>(message);")]
    [InlineData("return Results . BadRequest (\n    message);")]
    public void TheBodyPattern_SeesAnErrorResultWithABody(string code) => Assert.Matches(ErrorResultWithBody, code);

    [Theory]
    [InlineData("return Results.NotFound();")]
    [InlineData("return TypedResults.BadRequest( );")]
    [InlineData("return Results.Problem(detail: message, statusCode: StatusCodes.Status400BadRequest);")]
    [InlineData("return Results.ValidationProblem(errors);")]
    [InlineData("return Results.Ok(result);")]
    [InlineData("Results<Ok<OrderDto>, NotFound> response")]
    public void TheBodyPattern_LeavesEmptyResultsAndProblemsAlone(string code) => Assert.DoesNotMatch(ErrorResultWithBody, code);

    private static bool IsBuildOutput(string file) =>
        Path.GetRelativePath(TestPaths.RepoRoot, file)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment is "bin" or "obj");
}
