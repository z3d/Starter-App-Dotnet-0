namespace StarterApp.Tests.Infrastructure.Migrator;

public class RenamedScriptsTests
{
    private const string Things = "0001_Expand_Things.sql";
    private const string Orders = "0002_Expand_Orders.sql";
    private const string ThingsRenamed = "0007_Expand_Things.sql";

    [Fact]
    public void EveryRenamedScript_IsHereUnderItsNewName_AndGoneUnderItsOld()
    {
        var scripts = DatabaseMigrationEngine.EmbeddedScripts(typeof(DatabaseMigrationEngine).Assembly).Select(script => script.Name).ToList();

        Assert.Empty(RenamedScripts.Failures(scripts, RenamedScripts.All));
    }

    [Fact]
    public void ARenameToANameTheBuildHas_FromANameItNoLongerHas_IsAccepted()
    {
        Assert.Empty(RenamedScripts.Failures(["A.Scripts." + ThingsRenamed, "A.Scripts." + Orders], [(Things, ThingsRenamed)]));
        Assert.Empty(RenamedScripts.Failures(["A.Scripts." + ThingsRenamed], [(Things, ThingsRenamed), ("0003_Expand_Things.sql", ThingsRenamed)]));
        Assert.Empty(RenamedScripts.Failures(["New.Scripts." + Things], [("Old.Scripts." + Things, "New.Scripts." + Things)]));
        Assert.Empty(RenamedScripts.Failures(["A.Scripts.1" + Things], [(Things, "1" + Things)]));
    }

    [Fact]
    public void ASwap_IsRefused_NamingBothScripts()
    {
        var failures = RenamedScripts.Failures(["A.Scripts." + Things, "A.Scripts." + Orders], [(Things, Orders), (Orders, Things)]);

        Assert.Equal(2, failures.Count);
        Assert.Contains(failures, failure => failure.Contains($"'{Things}' as an old name", StringComparison.Ordinal));
        Assert.Contains(failures, failure => failure.Contains($"'{Orders}' as an old name", StringComparison.Ordinal));
    }

    [Fact]
    public void ANameThatIsOnlyTheEndOfAScriptsName_IsNotThatScript()
    {
        string[] build = ["A.Scripts." + ThingsRenamed];

        Assert.Contains("no script named", Assert.Single(RenamedScripts.Failures(build, [("Old.Scripts." + Things, "Scripts." + ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Contains("still has a script", Assert.Single(RenamedScripts.Failures(["A.Scripts." + Things, "B.Scripts." + ThingsRenamed], [("A.Scripts." + Things, "B.Scripts." + ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Empty(RenamedScripts.Failures(["A.Scripts." + Things, "B.Scripts." + ThingsRenamed], [("Scripts." + Things, "B.Scripts." + ThingsRenamed)]));
    }

    [Fact]
    public void AnEntryThatGivesOneFileNameAndOneWholeName_IsRefused()
    {
        string[] build = ["A.Scripts." + ThingsRenamed];

        Assert.Contains("both as file names or both as whole", Assert.Single(RenamedScripts.Failures(build, [("Old.Scripts." + Things, ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Contains("both as file names or both as whole", Assert.Single(RenamedScripts.Failures(build, [(Things, "A.Scripts." + ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Contains("both as file names or both as whole", Assert.Single(RenamedScripts.Failures(build, [(Things, "sql")])), StringComparison.Ordinal);
    }

    [Fact]
    public void AChain_IsRefused_AtTheNameTheBuildDoesNotHave()
    {
        var failure = Assert.Single(RenamedScripts.Failures(["A.Scripts." + Orders], [(Things, ThingsRenamed), (ThingsRenamed, Orders)]));

        Assert.Contains($"no script named {ThingsRenamed}", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOldNameTheBuildStillHas_ANewNameItDoesNotHave_ARepeatedOldName_AndNoRename_AreRefused()
    {
        Assert.Contains("still has a script of that name", Assert.Single(RenamedScripts.Failures(["A.Scripts." + Things, "A.Scripts." + Orders], [(Things, Orders)])), StringComparison.Ordinal);
        Assert.Contains("no script named", Assert.Single(RenamedScripts.Failures(["A.Scripts." + Orders], [(Things, ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Contains("2 times", Assert.Single(RenamedScripts.Failures(["A.Scripts." + ThingsRenamed, "A.Scripts." + Orders], [(Things, ThingsRenamed), (Things, Orders)])), StringComparison.Ordinal);
        Assert.Contains("no rename", Assert.Single(RenamedScripts.Failures(["A.Scripts." + Things], [(Things, Things)])), StringComparison.Ordinal);
        Assert.Contains("no rename", Assert.Single(RenamedScripts.Failures(["A.Scripts." + Things], [("", Things)])), StringComparison.Ordinal);
    }

    [Fact]
    public void AFileNameTwoScriptsOfTheBuildHave_IsRefused_AndTheWholeNameIsAccepted()
    {
        string[] build = ["A.Scripts." + ThingsRenamed, "B.Scripts." + ThingsRenamed];

        Assert.Contains("2 scripts", Assert.Single(RenamedScripts.Failures(build, [(Things, ThingsRenamed)])), StringComparison.Ordinal);
        Assert.Empty(RenamedScripts.Failures(build, [("A.Scripts." + Things, "A.Scripts." + ThingsRenamed)]));
    }
}
