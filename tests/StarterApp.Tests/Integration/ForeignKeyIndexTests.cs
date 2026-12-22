using Dapper;

namespace StarterApp.Tests.Integration;

[Collection("Integration Tests")]
[Trait("Category", "Integration")]
public class ForeignKeyIndexTests
{
    // A foreign key's columns lead an index, or follow tenant_id at its head; otherwise deleting a parent row, or joining to it, scans the child table.
    private const string UnindexedForeignKeysSql = """
        SELECT format('%s.%s on (%s)', c.conrelid::regclass, c.conname,
                      (SELECT string_agg(a.attname, ', ' ORDER BY k.ord) FROM unnest(c.conkey) WITH ORDINALITY AS k(attnum, ord)
                       JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum))
        FROM pg_constraint c
        JOIN pg_namespace n ON n.oid = c.connamespace
        WHERE c.contype = 'f'
          AND n.nspname NOT IN ('pg_catalog', 'information_schema')
          AND (@schema::text IS NULL OR n.nspname = @schema)
          AND NOT EXISTS (
              SELECT 1 FROM pg_index i
              WHERE i.indrelid = c.conrelid
                AND (((i.indkey::int2[])[0:cardinality(c.conkey) - 1] @> c.conkey AND (i.indkey::int2[])[0:cardinality(c.conkey) - 1] <@ c.conkey)
                  OR ((i.indkey::int2[])[0] = (SELECT a.attnum FROM pg_attribute a WHERE a.attrelid = c.conrelid AND a.attname = 'tenant_id')
                      AND (i.indkey::int2[])[1:cardinality(c.conkey)] @> c.conkey AND (i.indkey::int2[])[1:cardinality(c.conkey)] <@ c.conkey)))
        ORDER BY 1
        """;

    // A key named here needs no index of its own; each entry says why.
    private static readonly string[] Excused = [];

    private readonly ApiTestFixture _fixture;

    public ForeignKeyIndexTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task EveryForeignKey_LeadsAnIndex()
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();

        var keys = await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM pg_constraint WHERE contype = 'f'");
        Assert.True(keys > 0, "The schema has no foreign key, so this test checks nothing.");

        var unindexed = (await connection.QueryAsync<string>(UnindexedForeignKeysSql, new { schema = (string?)null }))
            .Where(key => !Excused.Any(name => key.Contains(name, StringComparison.Ordinal)))
            .ToList();

        Assert.True(unindexed.Count == 0,
            "These foreign keys lead no index, so deleting a parent row or joining to it scans the child table. Index the columns (after tenant_id is fine), or name the key in Excused with the reason:\n  " +
            string.Join("\n  ", unindexed));
    }

    [Fact]
    public async Task TheCheck_FindsAnUnindexedKey_AndPassesItOnceIndexed()
    {
        await using var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("""
            CREATE SCHEMA fk_index_probe;
            CREATE TABLE fk_index_probe.parents (id integer PRIMARY KEY);
            CREATE TABLE fk_index_probe.children (id integer PRIMARY KEY, tenant_id text NOT NULL, parent_id integer NOT NULL,
                CONSTRAINT fk_children_parent_id FOREIGN KEY (parent_id) REFERENCES fk_index_probe.parents (id));
            """, transaction: transaction);

        var before = (await connection.QueryAsync<string>(UnindexedForeignKeysSql, new { schema = "fk_index_probe" }, transaction)).ToList();
        await connection.ExecuteAsync("CREATE INDEX ix_children_tenant_id ON fk_index_probe.children (tenant_id)", transaction: transaction);
        var tenantAlone = (await connection.QueryAsync<string>(UnindexedForeignKeysSql, new { schema = "fk_index_probe" }, transaction)).ToList();
        await connection.ExecuteAsync("CREATE INDEX ix_children_tenant_id_parent_id ON fk_index_probe.children (tenant_id, parent_id)", transaction: transaction);
        var after = (await connection.QueryAsync<string>(UnindexedForeignKeysSql, new { schema = "fk_index_probe" }, transaction)).ToList();
        await transaction.RollbackAsync();

        Assert.Equal(["fk_index_probe.children.fk_children_parent_id on (parent_id)"], before);
        Assert.Equal(before, tenantAlone);
        Assert.Empty(after);
    }
}
