namespace StarterApp.Tests.Conventions;

public class ForcedRowPolicyConventionTests
{
    private const string Forced = "CREATE POLICY p ON billing.debits USING (true); ALTER TABLE billing.debits ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY; ";

    [Fact]
    public void AScriptThatChangesRowsOfAForcedTable_LiftsThePolicyOrBindsEachTenant()
    {
        var scripts = Directory.GetFiles(Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.DbMigrator", "Scripts"), "*.sql").Order(StringComparer.Ordinal).Select(file => (Path.GetFileName(file), File.ReadAllText(file)));

        var failures = Unexcused(ForcedRowPolicies.Found(scripts), ForcedRowPolicyExemptions.Reasons);

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    [Fact]
    public void AnExemption_SaysWhy_AndIsNeeded()
    {
        var found = ForcedRowPolicies.Found([("0001.sql", Forced), ("0002.sql", "DELETE FROM billing.debits;")]);

        Assert.Single(Unexcused(found, new Dictionary<(string Script, string Table), string>()));
        Assert.Empty(Unexcused(found, new Dictionary<(string Script, string Table), string> { [("0002.sql", "billing.debits")] = "It was empty everywhere." }));
        Assert.Contains("no reason", Assert.Single(Unexcused(found, new Dictionary<(string Script, string Table), string> { [("0002.sql", "billing.debits")] = " " })), StringComparison.Ordinal);
        Assert.Equal(2, Unexcused(found, new Dictionary<(string Script, string Table), string> { [("0003.sql", "billing.debits")] = "It was empty everywhere." }).Count);
    }

    private static List<string> Unexcused(IReadOnlyList<(string Script, string Table, string Told)> found, IReadOnlyDictionary<(string Script, string Table), string> reasons) =>
    [
        .. found.Where(failure => !reasons.ContainsKey((failure.Script, failure.Table))).Select(failure => failure.Told),
        .. reasons.Where(reason => string.IsNullOrWhiteSpace(reason.Value)).Select(reason => $"{reason.Key} is exempt for no reason."),
        .. reasons.Keys.Except(found.Select(failure => (failure.Script, failure.Table))).Select(unneeded => $"{unneeded} is exempt and needs no exemption: take it out."),
    ];

    [Theory]
    [InlineData("UPDATE billing.debits SET asked_at = made_at WHERE status = 'Pending';")]
    [InlineData("UPDATE ONLY billing.debits AS d SET asked_at = d.made_at;")]
    [InlineData("DELETE FROM billing.debits WHERE status = 'Void';")]
    [InlineData("INSERT INTO billing.asked (id) SELECT id FROM billing.debits;")]
    [InlineData("UPDATE billing.invoices i SET paid = true FROM billing.other o, billing.debits d WHERE d.id = i.id;")]
    [InlineData("WITH late AS (SELECT id FROM billing.debits) DELETE FROM billing.invoices WHERE id IN (SELECT id FROM late);")]
    [InlineData("DO $$ BEGIN UPDATE billing.debits SET a = 1; END $$;")]
    [InlineData("DO $$ BEGIN EXECUTE 'UPDATE billing.debits SET a = 1'; END $$;")]
    [InlineData("DO $$ DECLARE t text; BEGIN FOREACH t IN ARRAY ARRAY['billing.debits'] LOOP EXECUTE format('UPDATE %s SET a = 1', t); END LOOP; END $$;")]
    [InlineData("DO $$ BEGIN PERFORM set_config('app.tenant_id', 'one', true); UPDATE billing.debits SET a = 1; END $$;")]
    [InlineData("DO $$ DECLARE t uuid; BEGIN FOR t IN SELECT id FROM tenants LOOP PERFORM set_config('app.tenant_id', t::text, true); END LOOP; PERFORM set_config('app.tenant_id', '', true); UPDATE billing.debits SET a = 1; END $$;")]
    [InlineData("DO $$ DECLARE t uuid; BEGIN FOR t IN SELECT DISTINCT tenant_id FROM billing.debits LOOP PERFORM set_config('app.tenant_id', t::text, true); UPDATE billing.invoices SET a = 1; END LOOP; END $$;")]
    [InlineData("ALTER TABLE billing.debits NO FORCE ROW LEVEL SECURITY; UPDATE billing.debits SET a = 1;")]
    [InlineData("ALTER TABLE billing.debits NO FORCE ROW LEVEL SECURITY; ALTER TABLE billing.debits FORCE ROW LEVEL SECURITY; UPDATE billing.debits SET a = 1;")]
    [InlineData("SET search_path TO billing, public; UPDATE debits SET a = 1;")]
    [InlineData("SELECT set_config('search_path', 'billing', true); DELETE FROM debits;")]
    [InlineData("DO $$ DECLARE t text; BEGIN FOREACH t IN ARRAY ARRAY['billing.debits'] LOOP EXECUTE 'UPDATE ' || t || ' SET a = 1'; END LOOP; END $$;")]
    [InlineData("CREATE FUNCTION f() RETURNS void LANGUAGE sql AS $$ UPDATE billing.debits SET a = 1 $$; SELECT f();")]
    [InlineData("CREATE PROCEDURE g() LANGUAGE plpgsql AS $$ BEGIN UPDATE billing.debits SET a = 1; END $$; CREATE FUNCTION f() RETURNS void LANGUAGE plpgsql AS $$ BEGIN CALL g(); END $$; DO $$ BEGIN PERFORM f(); END $$;")]
    [InlineData("CREATE TABLE billing.old AS SELECT * FROM billing.debits;")]
    [InlineData("CREATE MATERIALIZED VIEW billing.sums AS SELECT sum(a) FROM billing.debits;")]
    [InlineData("SELECT id INTO billing.old FROM billing.debits;")]
    [InlineData("UPDATE billing.debits SET note = 'one; two' WHERE a = 1;")]
    [InlineData("UPDATE billing.invoices SET note = 'one; two' FROM billing.debits d WHERE d.a = 1;")]
    [InlineData("ALTER TABLE billing.debits SET SCHEMA archive; UPDATE archive.debits SET a = 1;")]
    [InlineData("ALTER TABLE billing.debits SET SCHEMA public; UPDATE debits SET a = 1;")]
    [InlineData("UPDATE billing.invoices i SET paid = true FROM (SELECT 1 AS n) AS one, billing.debits d WHERE d.id = i.id;")]
    [InlineData("CREATE ROLE clerk NOLOGIN NOBYPASSRLS; SET ROLE clerk; UPDATE billing.debits SET a = 1; RESET ROLE;")]
    [InlineData("SET ROLE keeper; RESET ROLE; UPDATE billing.debits SET a = 1;")]
    public void AChangeThatWouldFindNoRows_IsRefused(string sql)
    {
        Assert.NotEmpty(ForcedRowPolicies.Failures([("0001.sql", Forced), ("0002.sql", sql)]));
    }

    [Theory]
    [InlineData("ALTER TABLE billing.debits NO FORCE ROW LEVEL SECURITY; UPDATE billing.debits SET a = 1; ALTER TABLE billing.debits FORCE ROW LEVEL SECURITY;")]
    [InlineData("DO $$ DECLARE t uuid; BEGIN FOR t IN SELECT id FROM tenants LOOP PERFORM set_config('app.tenant_id', t::text, true); UPDATE billing.debits SET a = 1; END LOOP; PERFORM set_config('app.tenant_id', '', true); END $$;")]
    [InlineData("DO $$ DECLARE t text; BEGIN FOREACH t IN ARRAY ARRAY['billing.debits'] LOOP EXECUTE format('ALTER TABLE %s NO FORCE ROW LEVEL SECURITY', t); END LOOP; UPDATE billing.debits SET a = 1; FOREACH t IN ARRAY ARRAY['billing.debits'] LOOP EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', t); END LOOP; END $$;")]
    [InlineData("INSERT INTO billing.kinds (name) VALUES ('Debit');")]
    [InlineData("UPDATE billing.invoices SET a = 1;")]
    [InlineData("CREATE FUNCTION f() RETURNS void LANGUAGE sql AS $$ UPDATE billing.debits SET a = 1 $$;")]
    [InlineData("CREATE TRIGGER t BEFORE UPDATE OR DELETE ON billing.debits FOR EACH ROW EXECUTE FUNCTION f();")]
    [InlineData("-- UPDATE billing.debits SET a = 1;\nALTER TABLE billing.debits ADD COLUMN a int NULL;")]
    [InlineData("DROP TABLE billing.debits; CREATE TABLE billing.debits (id int); UPDATE billing.debits SET id = 1;")]
    [InlineData("CREATE PROCEDURE f() LANGUAGE plpgsql AS $$ BEGIN UPDATE billing.debits SET a = 1; END $$;")]
    [InlineData("CREATE FUNCTION f() RETURNS void LANGUAGE sql AS $$ UPDATE billing.debits SET a = 1 $$; REVOKE ALL ON FUNCTION f() FROM PUBLIC; CREATE TRIGGER t AFTER INSERT ON billing.invoices FOR EACH ROW EXECUTE FUNCTION f();")]
    [InlineData("CREATE ROLE keeper NOLOGIN BYPASSRLS; SET ROLE keeper; UPDATE billing.debits SET a = 1; RESET ROLE;")]
    [InlineData("SET LOCAL ROLE keeper; DELETE FROM billing.debits;")]
    [InlineData("COMMENT ON TABLE billing.debits IS 'Before an UPDATE billing.debits SET a = 1; bind the tenant';")]
    [InlineData("INSERT INTO billing.notes (text) VALUES ('DELETE FROM billing.debits; SELECT 1 FROM billing.debits');")]
    [InlineData("CREATE VIEW billing.late AS SELECT * FROM billing.debits;")]
    [InlineData("SET search_path TO other; UPDATE debits SET a = 1;")]
    public void AChangeThatFindsItsRows_IsAllowed(string sql)
    {
        Assert.Empty(ForcedRowPolicies.Failures([("0001.sql", Forced), ("0002.sql", sql)]));
    }

    [Theory]
    [InlineData("DO $$ DECLARE t text; BEGIN FOREACH t IN ARRAY ARRAY['billing.debits', 'billing.invoices'] LOOP EXECUTE format('ALTER TABLE %s FORCE ROW LEVEL SECURITY', t); END LOOP; END $$;")]
    [InlineData("DO $$ DECLARE t text; BEGIN FOR t IN SELECT oid::regclass FROM pg_class WHERE relrowsecurity LOOP EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY', t); END LOOP; END $$;")]
    [InlineData("ALTER TABLE billing.debits ENABLE ROW LEVEL SECURITY;\nALTER TABLE ONLY billing.debits FORCE ROW LEVEL SECURITY;")]
    public void ATableForcedInALoopOrOnALineOfItsOwn_IsKnownToBe(string force)
    {
        var failures = ForcedRowPolicies.Failures([("0001.sql", "CREATE POLICY p ON billing.debits USING (true);"), ("0002.sql", force), ("0003.sql", "UPDATE billing.debits SET a = 1;")]);

        Assert.Contains("0003.sql changes rows by what is in billing.debits", Assert.Single(failures), StringComparison.Ordinal);
    }

    [Fact]
    public void ARenamedTable_IsStillForced()
    {
        Assert.Contains("billing.payments", Assert.Single(ForcedRowPolicies.Failures([("0001.sql", Forced), ("0002.sql", "ALTER TABLE billing.debits RENAME TO payments; UPDATE billing.payments SET a = 1;")])), StringComparison.Ordinal);
    }
}
