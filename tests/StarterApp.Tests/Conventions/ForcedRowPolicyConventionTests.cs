namespace StarterApp.Tests.Conventions;

public class ForcedRowPolicyConventionTests
{
    private const string Forced = "CREATE POLICY p ON billing.debits USING (true); ALTER TABLE billing.debits ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY; ";

    [Fact]
    public void AScriptThatChangesRowsOfAForcedTable_LiftsThePolicyOrBindsEachTenant()
    {
        var scripts = Directory.GetFiles(Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.DbMigrator", "Scripts"), "*.sql").Order(StringComparer.Ordinal).Select(file => (Path.GetFileName(file), File.ReadAllText(file)));

        var failures = ForcedRowPolicies.Failures(scripts);

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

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
