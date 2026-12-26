namespace StarterApp.Tests.Conventions;

public class MigrationCompatibilityConventionTests
{
    // Renaming an embedded script changes its DbUp journal name and re-runs it, so the history before the rule keeps its names.
    private const int FirstEnforcedScript = 10;

    private static readonly string ScriptsDirectory = Path.Combine(TestPaths.RepoRoot, "src", "StarterApp.DbMigrator", "Scripts");

    private static readonly Regex ExpandOrContract = new(@"^\d{4}_(?<kind>Expand|Contract)_[A-Za-z][A-Za-z0-9]*\.sql$");
    private static readonly Regex Completes = new(@"^\s*--\s*completes:\s*(?<script>\d{4}_Expand_[A-Za-z0-9]+\.sql)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
    private static readonly Regex CreatedTable = new(@"\bCREATE\s+(?:UNLOGGED\s+)?TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?(?<table>[\w.]+)", RegexOptions.IgnoreCase);
    private static readonly Regex AddsConstraint = new(@"^\s*ADD\s+(?:CONSTRAINT\s+\w+\s+)?(?<kind>UNIQUE|CHECK|PRIMARY\s+KEY)\b", RegexOptions.IgnoreCase);
    // The previous build writes only an enum's names, so a column held to a list of names, its old rows not read, is the one check it survives.
    private static readonly Regex NamesCheck = new(@"^\s*ADD\s+CONSTRAINT\s+(?<name>\w+)\s+CHECK\s*\(\s*(?<column>\w+)\s+IN\s*\(\s*'\w+'(?:\s*,\s*'\w+')*\s*\)\s*\)\s*NOT\s+VALID\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex NamesList = new(@"\bCHECK\s*\(\s*(?:\w+\s+IS\s+NULL\s+OR\s+)?(?<column>\w+)\s+IN\s*\(\s*'(?<value>[^']*)'(?:\s*,\s*'(?<value>[^']*)')*\s*\)\s*\)", RegexOptions.IgnoreCase);
    private static readonly Regex TableNamed = new(@"\b(?:CREATE\s+(?:UNLOGGED\s+)?|ALTER\s+)TABLE\s+(?:IF\s+(?:NOT\s+)?EXISTS\s+)?(?:ONLY\s+)?(?<table>[\w.]+)", RegexOptions.IgnoreCase);
    private static readonly Regex UniqueIndex = new(@"\bCREATE\s+UNIQUE\s+INDEX\s+(?:CONCURRENTLY\s+)?(?:IF\s+NOT\s+EXISTS\s+)?\w+\s+ON\s+(?<table>[\w.]+)", RegexOptions.IgnoreCase);
    private static readonly Regex RowSecurityOn = new(@"\bALTER\s+TABLE\s+(?:IF\s+EXISTS\s+)?(?:ONLY\s+)?(?<table>[\w.]+)\s[^;]*?\b(?:ENABLE|FORCE)\s+ROW\s+LEVEL\s+SECURITY", RegexOptions.IgnoreCase);
    private static readonly Regex AddedColumn = new(@"\bADD\s+(?:COLUMN\s+)?(?:IF\s+NOT\s+EXISTS\s+)?(?!CONSTRAINT\b)(?<definition>[^,;]+)", RegexOptions.IgnoreCase);
    // A function's body runs when something calls it, not when the migration creates it; a DO block's runs now and is still checked.
    private static readonly Regex FunctionBody = new(@"(?<=\bCREATE\s+(?:OR\s+REPLACE\s+)?(?:FUNCTION|PROCEDURE)\b[^$]*?)\bAS\s+(?<tag>\$\w*\$)[\s\S]*?\k<tag>", RegexOptions.IgnoreCase);

    private static readonly (Regex Pattern, string Statement)[] Forbidden =
    [
        (new Regex(@"\bDROP\s+TABLE\b", RegexOptions.IgnoreCase), "DROP TABLE"),
        (new Regex(@"\bALTER\s+TABLE\b[^;]*\bDROP\s+(?:COLUMN\s+)?(?!CONSTRAINT\b|DEFAULT\b|NOT\s+NULL\b|IDENTITY\b|EXPRESSION\b)\w", RegexOptions.IgnoreCase), "DROP COLUMN"),
        (new Regex(@"\bDROP\s+VIEW\b", RegexOptions.IgnoreCase), "DROP VIEW"),
        (new Regex(@"\bDROP\s+SCHEMA\b", RegexOptions.IgnoreCase), "DROP SCHEMA"),
        (new Regex(@"\bDROP\s+CONSTRAINT\s+(?:IF\s+EXISTS\s+)?pk_", RegexOptions.IgnoreCase), "DROP CONSTRAINT pk_ (a changed primary key)"),
        (new Regex(@"\bALTER\s+TABLE\b[^;]*\bRENAME\b", RegexOptions.IgnoreCase), "ALTER TABLE ... RENAME"),
        (new Regex(@"\bALTER\s+TABLE\b[^;]*\bALTER\s+(?:COLUMN\s+)?\w+\s+(?:SET\s+DATA\s+)?TYPE\b", RegexOptions.IgnoreCase), "ALTER COLUMN ... TYPE"),
        (new Regex(@"\bSET\s+NOT\s+NULL\b", RegexOptions.IgnoreCase), "SET NOT NULL"),
        (new Regex(@"(?:^|;)\s*TRUNCATE\b", RegexOptions.IgnoreCase), "TRUNCATE"),
        (new Regex(@"\bDELETE\s+FROM\b", RegexOptions.IgnoreCase), "DELETE FROM"),
    ];

    [Fact]
    public void ScriptsUnderTheRule_AreNamedExpandOrContract()
    {
        var failures = EnforcedScripts()
            .Where(file => !ExpandOrContract.IsMatch(Path.GetFileName(file)))
            .Select(file => $"  {Path.GetFileName(file)} must be named NNNN_Expand_Name.sql or NNNN_Contract_Name.sql.")
            .ToList();

        Assert.True(failures.Count == 0,
            "A migration is one phase of an expand/contract change, and says which in its name:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void ScriptsUnderTheRule_SurviveTheBuildStillRunningDuringTheRollout()
    {
        var failures = EnforcedScripts()
            .Where(file => ExpandOrContract.IsMatch(Path.GetFileName(file)))
            .SelectMany(file => Check(Kind(file), File.ReadAllText(file), ExpandScriptExistsBefore(file))
                .Select(failure => $"  {Path.GetFileName(file)}: {failure}"))
            .ToList();

        Assert.True(failures.Count == 0,
            "The migrator runs before the new build starts, so the previous build serves against the new schema until the rollout ends:\n" +
            string.Join("\n", failures));
    }

    [Fact]
    public void TheHistoryBeforeTheRule_PassesAsExpand()
    {
        var failures = Directory.GetFiles(ScriptsDirectory, "*.sql")
            .Where(file => ScriptNumber(file) < FirstEnforcedScript)
            .SelectMany(file => Check("Expand", File.ReadAllText(file), _ => true)
                .Select(failure => $"  {Path.GetFileName(file)}: {failure}"))
            .ToList();

        Assert.True(failures.Count == 0,
            "The deny list flags a shipped script, so it is wider than the rule it enforces:\n" + string.Join("\n", failures));
    }

    [Theory]
    [InlineData("DROP TABLE customers;", "DROP TABLE")]
    [InlineData("ALTER TABLE customers DROP COLUMN phone;", "DROP COLUMN")]
    [InlineData("ALTER TABLE customers DROP phone;", "DROP COLUMN")]
    [InlineData("DROP VIEW customer_summary;", "DROP VIEW")]
    [InlineData("DROP SCHEMA archive CASCADE;", "DROP SCHEMA")]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT pk_customers;", "pk_")]
    [InlineData("ALTER TABLE customers RENAME COLUMN phone TO telephone;", "RENAME")]
    [InlineData("ALTER TABLE customers RENAME TO people;", "RENAME")]
    [InlineData("ALTER TABLE customers ALTER COLUMN phone TYPE varchar(32);", "TYPE")]
    [InlineData("ALTER TABLE customers ALTER phone SET DATA TYPE text;", "TYPE")]
    [InlineData("ALTER TABLE customers ALTER COLUMN phone SET NOT NULL;", "SET NOT NULL")]
    [InlineData("TRUNCATE customers;", "TRUNCATE")]
    [InlineData("SELECT 1;\nTRUNCATE TABLE customers;", "TRUNCATE")]
    [InlineData("DELETE FROM customers WHERE phone IS NULL;", "DELETE FROM")]
    [InlineData("DO $$ BEGIN DELETE FROM customers WHERE phone IS NULL; END $$;", "DELETE FROM")]
    [InlineData("CREATE FUNCTION f() RETURNS void LANGUAGE sql AS $fn$ SELECT 1 $fn$;\nDROP TABLE customers;", "DROP TABLE")]
    [InlineData("ALTER TABLE customers ADD COLUMN phone varchar(32) NOT NULL;", "NOT NULL without DEFAULT")]
    [InlineData("ALTER TABLE customers ADD phone varchar(32) NOT NULL;", "NOT NULL without DEFAULT")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT uq_customers_phone UNIQUE (phone);", "UNIQUE")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_phone CHECK (phone <> '');", "CHECK")]
    [InlineData("CREATE UNIQUE INDEX ix_customers_phone ON customers (phone);", "UNIQUE")]
    [InlineData("ALTER TABLE customers ENABLE ROW LEVEL SECURITY;", "row-level security")]
    [InlineData("ALTER TABLE customers ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY;", "row-level security")]
    [InlineData("ALTER TABLE ONLY customers FORCE ROW LEVEL SECURITY;", "row-level security")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company'));", "CHECK")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person') AND phone <> '') NOT VALID;", "CHECK")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_phone CHECK (phone <> '') NOT VALID;", "CHECK")]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT ck_customers_kind, ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company'));", "CHECK")]
    [InlineData("ALTER TABLE customers ADD COLUMN note text NULL DEFAULT 'a, b', ADD CONSTRAINT ck_customers_phone CHECK (phone <> '');", "CHECK")]
    [InlineData("ALTER TABLE customers ADD CHECK (phone <> '');", "CHECK")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company')) NOT VALID;\nALTER TABLE customers VALIDATE CONSTRAINT ck_customers_kind;", "same script")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company')) NOT VALID;\nALTER TABLE orders ADD CONSTRAINT ck_orders_status CHECK (status IN ('Open', 'Shut')) NOT VALID;", "one table")]
    public void AnExpandScript_RefusesWhatThePreviousBuildCannotSurvive(string sql, string expected)
    {
        var failures = Check("Expand", sql, _ => true);

        Assert.Contains(failures, failure => failure.Contains(expected, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("ALTER TABLE customers ADD COLUMN phone varchar(32) NULL;")]
    [InlineData("ALTER TABLE customers ADD COLUMN phone varchar(32) NOT NULL CONSTRAINT df_customers_phone DEFAULT '';")]
    [InlineData("CREATE TABLE people (id uuid NOT NULL, CONSTRAINT pk_people PRIMARY KEY (id), CONSTRAINT uq_people_id UNIQUE (id));\nCREATE UNIQUE INDEX ix_people_id ON people (id);")]
    [InlineData("CREATE INDEX ix_customers_phone ON customers (phone);")]
    [InlineData("CREATE TRIGGER trg_entries_no_truncate BEFORE TRUNCATE ON entries FOR EACH STATEMENT EXECUTE FUNCTION refuse_change();")]
    [InlineData("DROP INDEX IF EXISTS ix_customers_phone;")]
    [InlineData("UPDATE customers SET phone = '' WHERE phone IS NULL;")]
    [InlineData("ALTER TABLE customers ALTER COLUMN phone DROP DEFAULT;")]
    [InlineData("ALTER TABLE customers ALTER COLUMN phone DROP NOT NULL;")]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT uq_customers_phone;")]
    [InlineData("-- DROP TABLE customers; is only a comment\nCREATE INDEX ix_customers_phone ON customers (phone);")]
    [InlineData("CREATE FUNCTION s.drop_old(months integer) RETURNS integer LANGUAGE plpgsql AS $fn$\nBEGIN\n    EXECUTE format('DROP TABLE %s', 's.t_old');\n    RETURN 1;\nEND\n$fn$;")]
    [InlineData("CREATE OR REPLACE FUNCTION s.f() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN DELETE FROM s.t; RETURN NULL; END $$;")]
    [InlineData("CREATE TABLE invoices (tenant_id varchar(100) NOT NULL);\nALTER TABLE invoices ENABLE ROW LEVEL SECURITY, FORCE ROW LEVEL SECURITY;")]
    [InlineData("CREATE POLICY tenant_isolation_customers ON customers USING (tenant_id = 'a') WITH CHECK (tenant_id = 'a');")]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT ck_customers_kind;\nALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company')) NOT VALID;")]
    [InlineData("ALTER TABLE customers DROP CONSTRAINT ck_customers_kind, ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person', 'Company')) NOT VALID;")]
    [InlineData("ALTER TABLE customers ADD CONSTRAINT ck_customers_kind CHECK (kind IN ('Person')) NOT VALID;\nALTER TABLE customers ADD CONSTRAINT ck_customers_state CHECK (state IN ('On', 'Off')) NOT VALID;")]
    public void AnExpandScript_AllowsWhatThePreviousBuildSurvives(string sql)
    {
        Assert.Empty(Check("Expand", sql, _ => true));
    }

    [Fact]
    public void AnExpandScript_NeverTakesANameAwayFromAColumnsCheck()
    {
        var failures = NamesTakenAway(Directory.GetFiles(ScriptsDirectory, "*.sql").Order(StringComparer.Ordinal).Select(file => (Path.GetFileName(file), File.ReadAllText(file))));

        Assert.True(failures.Count == 0,
            "The previous build still writes a name the new build has given up, and is refused until the rollout ends; a Contract script takes a name away in a later release:\n" + string.Join("\n", failures));
    }

    [Theory]
    [InlineData("0011_Expand_Kinds.sql", "'Person', 'Company'", false)]
    [InlineData("0011_Expand_Kinds.sql", "'Company', 'Person', 'Trust'", false)]
    [InlineData("0011_Expand_Kinds.sql", "'Person', 'Trust'", true)]
    [InlineData("0011_Contract_Kinds.sql", "'Person'", false)]
    public void ANameTakenAway_IsSeenFromTheLastCheckTheColumnHad(string script, string names, bool refused)
    {
        var added = $"ALTER TABLE public.customers DROP CONSTRAINT ck_customers_kind, ADD CONSTRAINT ck_customers_kind CHECK (kind IN ({names})) NOT VALID;";

        var failures = NamesTakenAway(
        [
            ("0001_CreateTables.sql", "CREATE TABLE shops (kind text, CHECK (kind IN ('Kiosk')));\nCREATE TABLE customers (kind text NOT NULL, CONSTRAINT ck_customers_kind CHECK (kind IS NULL OR kind IN ('Person', 'Company')));"),
            (script, added),
        ]);

        Assert.Equal(refused, failures.Count == 1);
        Assert.Equal(refused, failures.Any(failure => failure.Contains("no longer allows Company", StringComparison.Ordinal)));
    }

    [Fact]
    public void AContractScript_NamesTheExpandScriptItCompletes()
    {
        Assert.Contains(Check("Contract", "DROP TABLE customers;", _ => true), failure => failure.Contains("completes:", StringComparison.Ordinal));
        Assert.Contains(Check("Contract", "-- completes: 0010_Expand_Phone.sql\nDROP TABLE customers;", _ => false), failure => failure.Contains("earlier", StringComparison.Ordinal));
        Assert.Empty(Check("Contract", "-- completes: 0010_Expand_Phone.sql\nDROP TABLE customers;", _ => true));
    }

    [Fact]
    public void ScriptsOutsideATransaction_AreMarkedAndHoldOneStatement()
    {
        var failures = Directory.GetFiles(ScriptsDirectory, "*.sql")
            .SelectMany(file => TransactionModeFailures(File.ReadAllText(file)).Select(failure => $"  {Path.GetFileName(file)}: {failure}"))
            .ToList();

        Assert.True(failures.Count == 0,
            "Each script runs in its own transaction unless its first line is the no-transaction header:\n" + string.Join("\n", failures));
    }

    [Theory]
    [InlineData("CREATE INDEX CONCURRENTLY ix_customers_phone ON customers (phone);", "header")]
    [InlineData("-- migrator: no-transaction\nCREATE INDEX CONCURRENTLY ix_a ON customers (a);\nCREATE INDEX CONCURRENTLY ix_b ON customers (b);", "one statement")]
    [InlineData("-- migrator: no-transaction\nCREATE INDEX ix_customers_phone ON customers (phone);\nALTER TABLE customers ADD COLUMN note text NULL;", "one statement")]
    [InlineData("-- migrator: no-transaction\nDROP INDEX CONCURRENTLY sales.ix_customers_phone;", "IF EXISTS")]
    public void TheTransactionModeCheck_RefusesWhatCannotRun(string sql, string expected)
    {
        Assert.Contains(TransactionModeFailures(sql), failure => failure.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("-- migrator: no-transaction\nCREATE INDEX CONCURRENTLY ix_customers_phone ON customers (phone);")]
    [InlineData("-- migrator: no-transaction\nDROP INDEX CONCURRENTLY IF EXISTS sales.ix_customers_phone;")]
    [InlineData("CREATE INDEX ix_customers_phone ON customers (phone);\nALTER TABLE customers ADD COLUMN note text NULL;")]
    [InlineData("-- migrator: no-transaction\nCREATE INDEX CONCURRENTLY ix_customers_phone ON customers (phone) WHERE note <> 'a;b';")]
    public void TheTransactionModeCheck_AllowsWhatRuns(string sql)
    {
        Assert.Empty(TransactionModeFailures(sql));
    }

    // A plain CREATE INDEX holds a lock that blocks every write to its table until the build ends, and a script's statements share one transaction,
    // so several of them hold their locks together. An index on a table that already holds rows is built CONCURRENTLY, one a script.
    private static readonly Regex AnyIndex = new(@"\bCREATE\s+(?:UNIQUE\s+)?INDEX\s+(?<concurrently>CONCURRENTLY\s+)?(?:IF\s+NOT\s+EXISTS\s+)?\w+\s+ON\s+(?:ONLY\s+)?(?<table>[\w.]+)", RegexOptions.IgnoreCase);

    // No applied script breaks the check; a script named here would be one that ran before the check and is never edited.
    private static readonly string[] IndexesBuiltBeforeTheCheck = [];

    [Fact]
    public void AnIndexOnATableThatAlreadyExists_IsBuiltConcurrently()
    {
        var failures = EnforcedScripts()
            .Where(file => !IndexesBuiltBeforeTheCheck.Contains(Path.GetFileName(file)))
            .SelectMany(file => BlockingIndexFailures(File.ReadAllText(file)).Select(failure => $"  {Path.GetFileName(file)}: {failure}"))
            .ToList();

        Assert.True(failures.Count == 0,
            "An index on a table an earlier script created is built with CREATE INDEX CONCURRENTLY, in a script of its own under the no-transaction header:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void AScriptExcusedFromTheIndexCheck_IsStillOneThatNeedsIt()
    {
        Assert.All(IndexesBuiltBeforeTheCheck, name => Assert.NotEmpty(BlockingIndexFailures(File.ReadAllText(Path.Combine(ScriptsDirectory, name)))));
    }

    [Theory]
    [InlineData("CREATE INDEX ix_customers_phone ON customers (phone);")]
    [InlineData("CREATE UNIQUE INDEX ux_customers_phone ON public.customers (phone);")]
    [InlineData("CREATE TABLE people (id uuid NOT NULL);\nCREATE INDEX ix_customers_phone ON customers (phone);")]
    public void TheIndexCheck_RefusesAPlainIndexOnAnExistingTable(string sql)
    {
        Assert.Single(BlockingIndexFailures(sql));
    }

    [Theory]
    [InlineData("-- migrator: no-transaction\nCREATE INDEX CONCURRENTLY ix_customers_phone ON customers (phone);")]
    [InlineData("CREATE TABLE people (id uuid NOT NULL);\nCREATE INDEX ix_people_id ON people (id);")]
    [InlineData("CREATE UNLOGGED TABLE people (id uuid NOT NULL);\nCREATE INDEX ix_people_id ON people (id);")]
    [InlineData("-- CREATE INDEX ix_customers_phone ON customers (phone); is only a comment\nALTER TABLE customers ADD COLUMN note text NULL;")]
    public void TheIndexCheck_AllowsAConcurrentBuildAndAnIndexOnANewTable(string sql)
    {
        Assert.Empty(BlockingIndexFailures(sql));
    }

    // A validated ADD FOREIGN KEY reads every row while the script's transaction blocks writes to both tables; VALIDATE CONSTRAINT later blocks none.
    private static readonly Regex AlteredTable = new(@"\bALTER\s+TABLE\s+(?:IF\s+EXISTS\s+)?(?:ONLY\s+)?(?<table>[\w.]+)\s+(?<actions>[\s\S]*)$", RegexOptions.IgnoreCase);
    // An unfinished literal is left as it is, so the statement inside EXECUTE '...' in a DO block is still read.
    private static readonly Regex StringLiteral = new(@"'(?:[^']|'')*'");
    private static readonly Regex NotValidAtTheEnd = new(@"\bNOT\s+VALID(?:\s+(?:NOT\s+DEFERRABLE|DEFERRABLE|INITIALLY\s+DEFERRED|INITIALLY\s+IMMEDIATE))*\s*$", RegexOptions.IgnoreCase);
    private static readonly Regex NamedForeignKey = new(@"^\s*ADD\s+CONSTRAINT\s+(?<name>\w+)\s+FOREIGN\s+KEY\b", RegexOptions.IgnoreCase);

    // No applied script breaks the check; a script named here would be one that ran before the check and is never edited.
    private static readonly string[] ForeignKeysAddedBeforeTheCheck = [];

    [Fact]
    public void AForeignKeyOnATableThatAlreadyExists_IsAddedNotValidAndValidatedByALaterScript()
    {
        var scripts = EnforcedScripts().Select(file => (Path.GetFileName(file), File.ReadAllText(file))).ToList();
        Assert.NotEmpty(scripts);

        var failures = ForeignKeyFailuresIn(scripts, ForeignKeysAddedBeforeTheCheck);

        Assert.True(failures.Count == 0,
            "A foreign key on a table an earlier script created is added NOT VALID, and a later script runs ALTER TABLE ... VALIDATE CONSTRAINT. That holds for a Contract script as for an Expand one: adding the key validated reads every row while writes to both tables wait, whichever phase the script is:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void AScriptExcusedFromTheForeignKeyCheck_IsStillOneThatNeedsIt()
    {
        var failures = ForeignKeyFailuresIn(EnforcedScripts().Select(file => (Path.GetFileName(file), File.ReadAllText(file))).ToList(), []);

        Assert.All(ForeignKeysAddedBeforeTheCheck, name => Assert.Contains(failures, failure => failure.StartsWith($"  {name}: ", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("0020_Expand_OrderCustomer.sql")]
    [InlineData("0020_Contract_OrderCustomer.sql")]
    public void TheForeignKeyCheck_HoldsAContractScriptAsItHoldsAnExpandScript(string name)
    {
        const string validated = "-- completes: 0010_Expand_Orders.sql\nALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id);";
        const string notValid = "-- completes: 0010_Expand_Orders.sql\nALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;";
        (string, string) validates = ("0021_Contract_ValidateOrderCustomer.sql", "-- completes: 0020_Expand_OrderCustomer.sql\nALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id;");

        Assert.Contains(name, Assert.Single(ForeignKeyFailuresIn([(name, validated)], [])), StringComparison.Ordinal);
        Assert.Contains("VALIDATE CONSTRAINT", Assert.Single(ForeignKeyFailuresIn([(name, notValid)], [])), StringComparison.Ordinal);
        Assert.Empty(ForeignKeyFailuresIn([(name, notValid), validates], []));
        Assert.Empty(ForeignKeyFailuresIn([(name, validated)], [name]));
    }

    [Theory]
    [InlineData("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id;", true)]
    [InlineData("ALTER TABLE IF EXISTS ONLY public.orders\n    VALIDATE CONSTRAINT fk_orders_customer_id;", true)]
    [InlineData("ALTER TABLE \"orders\" VALIDATE CONSTRAINT \"fk_orders_customer_id\";", true)]
    [InlineData("-- ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id;\nALTER TABLE orders ADD COLUMN note text NULL;", false)]
    [InlineData("/* ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id; */\nALTER TABLE orders ADD COLUMN note text NULL;", false)]
    [InlineData("ALTER TABLE shipments VALIDATE CONSTRAINT fk_orders_customer_id;", false)]
    [InlineData("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id_old;", false)]
    [InlineData("ALTER TABLE orders ADD COLUMN note text NULL;\nALTER TABLE shipments VALIDATE CONSTRAINT fk_orders_customer_id;", false)]
    [InlineData("CREATE FUNCTION validate_later() RETURNS void LANGUAGE plpgsql AS $fn$ BEGIN ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id; END $fn$;", false)]
    public void ANotValidKey_IsValidatedOnlyByALaterStatementOnItsOwnTable(string later, bool validates)
    {
        (string, string)[] scripts =
        [
            ("0020_Expand_OrderCustomer.sql", "ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;"),
            ("0021_Expand_ValidateOrderCustomer.sql", later),
        ];

        Assert.Equal(validates, ForeignKeyFailuresIn(scripts, []).Count == 0);
    }

    [Theory]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id);", "NOT VALID")]
    [InlineData("ALTER TABLE ONLY sales.orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES sales.customers (id) ON DELETE CASCADE;", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;", "without a name")]
    [InlineData("ALTER TABLE orders ADD COLUMN customer_id uuid NULL CONSTRAINT fk_orders_customer_id REFERENCES customers (id);", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD customer_id uuid NULL REFERENCES customers (id);", "NOT VALID")]
    [InlineData("ALTER TABLE orders\n    ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID,\n    ADD CONSTRAINT fk_orders_shop_id FOREIGN KEY (shop_id) REFERENCES shops (id);", "fk_orders_shop_id")]
    [InlineData("CREATE TABLE shops (id uuid NOT NULL);\nALTER TABLE orders ADD CONSTRAINT fk_orders_shop_id FOREIGN KEY (shop_id) REFERENCES shops (id);", "NOT VALID")]
    [InlineData("DO $$ BEGIN ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id); END $$;", "NOT VALID")]
    [InlineData("DO $$ BEGIN IF true THEN ALTER TABLE orders ADD COLUMN customer_id uuid NULL REFERENCES customers (id); END IF; END $$;", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) DEFERRABLE INITIALLY DEFERRED;", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD COLUMN customer_id uuid DEFAULT 'NOT VALID' REFERENCES customers (id);", "NOT VALID")]
    [InlineData("DO $$ BEGIN EXECUTE 'ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id)'; END $$;", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;\nALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id;", "same script")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID, VALIDATE CONSTRAINT fk_orders_customer_id;", "same script")]
    [InlineData("INSERT INTO notes (body) VALUES ('--'); ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id);", "NOT VALID")]
    [InlineData("INSERT INTO notes (body) VALUES ('/*'); ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id); SELECT '*/';", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD COLUMN note text NOT NULL DEFAULT 'a;b', ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id);", "NOT VALID")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;\nALTER TABLE orders ADD COLUMN note text NOT NULL DEFAULT 'a;b', VALIDATE CONSTRAINT fk_orders_customer_id;", "same script")]
    public void TheForeignKeyCheck_RefusesAValidatedKeyOnAnExistingTable(string sql, string expected)
    {
        var failures = ForeignKeyFailures(sql, (_, _) => true);

        Assert.Single(failures);
        Assert.Contains(expected, failures[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TheForeignKeyCheck_RefusesANotValidKeyThatNoLaterScriptValidates()
    {
        const string sql = "ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;";

        Assert.Contains("VALIDATE CONSTRAINT fk_orders_customer_id", Assert.Single(ForeignKeyFailures(sql, (_, _) => false)), StringComparison.Ordinal);
        Assert.Empty(ForeignKeyFailures(sql, (table, name) => table == "orders" && name == "fk_orders_customer_id"));
    }

    [Theory]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID;")]
    [InlineData("ALTER TABLE orders ADD COLUMN customer_id uuid NULL;\nALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) ON DELETE RESTRICT NOT VALID;")]
    [InlineData("CREATE TABLE orders (id uuid NOT NULL, customer_id uuid NOT NULL REFERENCES customers (id), CONSTRAINT fk_orders_shop_id FOREIGN KEY (shop_id) REFERENCES shops (id));")]
    [InlineData("CREATE TABLE IF NOT EXISTS sales.orders (id uuid NOT NULL, customer_id uuid NOT NULL);\nALTER TABLE sales.orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES sales.customers (id);")]
    [InlineData("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customer_id;")]
    [InlineData("-- ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id); is only a comment\nALTER TABLE orders ADD COLUMN note text NULL;")]
    [InlineData("CREATE FUNCTION s.f() RETURNS void LANGUAGE plpgsql AS $fn$ BEGIN EXECUTE 'ALTER TABLE s.t ADD CONSTRAINT fk_t_u FOREIGN KEY (u) REFERENCES s.u (id)'; END $fn$;")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID DEFERRABLE INITIALLY DEFERRED;")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID NOT DEFERRABLE INITIALLY IMMEDIATE;")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) DEFERRABLE NOT VALID;")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT ck_orders_note CHECK (note <> 'REFERENCES customers');")]
    [InlineData("ALTER TABLE orders ADD CONSTRAINT ck_orders_references CHECK (\"references\" > 0);")]
    [InlineData("ALTER TABLE orders ADD COLUMN note text NOT NULL DEFAULT 'see references, one, two';")]
    [InlineData("ALTER TABLE orders ADD COLUMN note text NOT NULL DEFAULT ('references');")]
    [InlineData("DO $$ BEGIN EXECUTE 'ALTER TABLE orders ADD CONSTRAINT fk_orders_customer_id FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID'; END $$;")]
    public void TheForeignKeyCheck_AllowsANotValidKeyAndAKeyOnANewTable(string sql)
    {
        Assert.Empty(ForeignKeyFailures(sql, (_, _) => true));
    }

    internal static IReadOnlyList<string> ForeignKeyFailures(string sql, Func<string, string, bool> validatedByALaterScript)
    {
        var body = FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' ");
        var created = CreatedTable.Matches(body).Select(match => match.Groups["table"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();

        foreach (var statement in Statements(body))
        {
            var altered = AlteredTable.Match(statement);
            if (!altered.Success || created.Contains(altered.Groups["table"].Value.ToLowerInvariant()))
                continue;

            var table = altered.Groups["table"].Value;
            foreach (var action in TopLevelActions(StringLiteral.Replace(altered.Groups["actions"].Value, "''")).Select(action => action.TrimEnd().TrimEnd('\'')).Where(ReferencesAnotherTable))
            {
                var named = NamedForeignKey.Match(action);
                var notValid = NotValidAtTheEnd.IsMatch(action);
                if (named.Success && notValid)
                {
                    if (ValidatesConstraint(sql, table, named.Groups["name"].Value))
                        failures.Add($"{named.Groups["name"].Value} on {table} is added NOT VALID and validated in the same script, which reads every row in the transaction that added it; validate it in a later script.");
                    else if (!validatedByALaterScript(table, named.Groups["name"].Value))
                        failures.Add($"{named.Groups["name"].Value} on {table} is added NOT VALID, but no later script runs ALTER TABLE {table} VALIDATE CONSTRAINT {named.Groups["name"].Value}.");
                }
                else if (notValid)
                    failures.Add($"a foreign key on {table} is added NOT VALID without a name, so no later script can validate it; name it with ADD CONSTRAINT.");
                else
                    failures.Add($"a foreign key on {table} is added validated ('{Regex.Replace(action.Trim(), @"\s+", " ")}'), which reads every row while both tables are locked; add it with ADD CONSTRAINT ... NOT VALID and validate it in a later script.");
            }
        }

        return failures;
    }

    internal static string WithoutFunctionBodies(string sql) =>
        FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' ");

    // A semicolon inside a string literal is text too: split on it and what follows the literal loses its ALTER TABLE.
    internal static IEnumerable<string> Statements(string sql) =>
        Regex.Matches(sql, @"(?:'(?:[^']|'')*'|[^;'])+|'").Select(match => match.Value);

    // A comment marker inside a string literal is text, so literals are matched first and kept.
    internal static string WithoutComments(string sql) =>
        Regex.Replace(sql, @"'(?:[^']|'')*'|--[^\r\n]*|/\*[\s\S]*?\*/", match => match.Value[0] == '\'' ? match.Value : "");

    private static bool ReferencesAnotherTable(string action) =>
        Regex.Matches(action, @"\bREFERENCES\b", RegexOptions.IgnoreCase)
            .Any(match => action[..match.Index].Count(character => character == '(') == action[..match.Index].Count(character => character == ')'));

    private static IEnumerable<string> TopLevelActions(string actions)
    {
        var depth = 0;
        var start = 0;
        for (var i = 0; i < actions.Length; i++)
        {
            depth += actions[i] switch { '(' => 1, ')' => -1, _ => 0 };
            if (actions[i] == ',' && depth == 0)
            {
                yield return actions[start..i];
                start = i + 1;
            }
        }
        yield return actions[start..];
    }

    internal static IReadOnlyList<string> ForeignKeyFailuresIn(IReadOnlyList<(string Name, string Sql)> scripts, IReadOnlyCollection<string> excused) =>
        scripts
            .Where(script => !excused.Contains(script.Name))
            .SelectMany(script => ForeignKeyFailures(script.Sql, (table, name) => scripts
                    .Where(later => string.CompareOrdinal(later.Name, script.Name) > 0)
                    .Any(later => ValidatesConstraint(later.Sql, table, name)))
                .Select(failure => $"  {script.Name}: {failure}"))
            .ToList();

    private static bool ValidatesConstraint(string sql, string table, string name) =>
        Statements(FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' "))
            .Select(statement => AlteredTable.Match(statement))
            .Any(altered => altered.Success
                && SameTable(altered.Groups["table"].Value, table)
                && Regex.IsMatch(altered.Groups["actions"].Value, $@"\bVALIDATE\s+CONSTRAINT\s+{Regex.Escape(name)}(?!\w)", RegexOptions.IgnoreCase));

    private static bool SameTable(string one, string other) =>
        string.Equals(Unqualified(one), Unqualified(other), StringComparison.OrdinalIgnoreCase);

    private static string Unqualified(string table) =>
        table.StartsWith("public.", StringComparison.OrdinalIgnoreCase) ? table["public.".Length..] : table;

    internal static IReadOnlyList<string> BlockingIndexFailures(string sql)
    {
        var body = FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' ");
        var created = CreatedTable.Matches(body).Select(match => match.Groups["table"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        return AnyIndex.Matches(body)
            .Where(match => !match.Groups["concurrently"].Success && !created.Contains(match.Groups["table"].Value.ToLowerInvariant()))
            .Select(match => $"a plain CREATE INDEX on {match.Groups["table"].Value} blocks its writes while it builds; use CREATE INDEX CONCURRENTLY in its own script.")
            .ToList();
    }

    internal static IReadOnlyList<string> TransactionModeFailures(string sql)
    {
        var body = WithoutComments(sql);
        var statements = Statements(body).Count(statement => !string.IsNullOrWhiteSpace(statement));
        var outside = DatabaseMigrationEngine.RunsOutsideATransaction(sql);

        if (!outside && Regex.IsMatch(body, @"\bCONCURRENTLY\b", RegexOptions.IgnoreCase))
            return [$"CONCURRENTLY cannot run inside a transaction; start the script with the header '{DatabaseMigrationEngine.NoTransactionHeader}'."];
        if (outside && statements != 1)
            return [$"a script outside a transaction holds one statement, so a failure cannot leave it half applied; it has {statements}."];
        // Cut short, a drop leaves the index invalid; the migrator then asks for it to be dropped by hand, and the script fails for want of it.
        if (outside && Regex.IsMatch(body, @"\bDROP\s+INDEX\s+CONCURRENTLY\s+(?!IF\s+EXISTS\b)", RegexOptions.IgnoreCase))
            return ["DROP INDEX CONCURRENTLY says IF EXISTS, so the script can be finished after it was cut short and its index dropped by hand."];
        return [];
    }

    internal static IReadOnlyList<string> Check(string kind, string sql, Func<string, bool> expandScriptExistsBefore)
    {
        var failures = new List<string>();

        if (kind == "Contract")
        {
            var completes = Completes.Match(sql);
            if (!completes.Success)
                failures.Add("a Contract script names the Expand script it completes in a header comment: '-- completes: 0010_Expand_Name.sql'.");
            else if (!expandScriptExistsBefore(completes.Groups["script"].Value))
                failures.Add($"it completes {completes.Groups["script"].Value}, which is not an earlier script.");

            return failures;
        }

        var body = FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' ");
        var created = CreatedTable.Matches(body).Select(match => match.Groups["table"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);

        failures.AddRange(Forbidden
            .Where(rule => rule.Pattern.IsMatch(body))
            .Select(rule => $"{rule.Statement} is not allowed in an Expand script; it belongs in a Contract script in a later release."));

        failures.AddRange(AddedColumn.Matches(body)
            .Select(match => match.Groups["definition"].Value.Trim())
            .Where(definition => Regex.IsMatch(definition, @"\bNOT\s+NULL\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(definition, @"\bDEFAULT\b", RegexOptions.IgnoreCase))
            .Select(definition => $"ADD COLUMN {definition} is NOT NULL without DEFAULT, so the previous build's inserts fail."));

        var onExistingTables = AlterActions(body).Where(altered => !created.Contains(altered.Table.ToLowerInvariant())).ToList();
        failures.AddRange(onExistingTables
            .Where(altered => AddsConstraint.IsMatch(altered.Action) && !NamesCheck.IsMatch(altered.Action))
            .Select(altered => $"a new {AddsConstraint.Match(altered.Action).Groups["kind"].Value.ToUpperInvariant()} constraint on {altered.Table}, which the previous build still writes."));

        var namesChecks = onExistingTables.Where(altered => NamesCheck.IsMatch(altered.Action)).ToList();
        failures.AddRange(namesChecks
            .Select(altered => (altered.Table, Name: NamesCheck.Match(altered.Action).Groups["name"].Value))
            .Where(check => ValidatesConstraint(sql, check.Table, check.Name))
            .Select(check => $"{check.Name} on {check.Table} is added NOT VALID and validated in the same script, which reads every row in the transaction that added it; validate it in a later script."));
        if (namesChecks.Select(altered => Unqualified(altered.Table).ToLowerInvariant()).Distinct().Count() > 1)
            failures.Add("checks added to several tables in one script, which blocks every read and write of the tables it has altered while it waits for the next; one table a script.");

        failures.AddRange(RowSecurityOn.Matches(body)
            .Where(match => !created.Contains(match.Groups["table"].Value.ToLowerInvariant()))
            .Select(match => $"row-level security switched on for {match.Groups["table"].Value}, which the previous build still reads without binding a tenant."));

        failures.AddRange(UniqueIndex.Matches(body)
            .Where(match => !created.Contains(match.Groups["table"].Value.ToLowerInvariant()))
            .Select(match => $"a new UNIQUE index on {match.Groups["table"].Value}, which the previous build still writes."));

        return failures;
    }

    // A literal that is one word is kept, since it may be an enum's name; any other could hold a comma or a bracket.
    private static IEnumerable<(string Table, string Action)> AlterActions(string body) =>
        Statements(body)
            .Select(statement => AlteredTable.Match(statement))
            .Where(altered => altered.Success)
            .SelectMany(altered => TopLevelActions(StringLiteral.Replace(altered.Groups["actions"].Value, literal => Regex.IsMatch(literal.Value, @"^'\w+'$") ? literal.Value : "''"))
                .Select(action => (altered.Groups["table"].Value, action)));

    // Schema, table and column of every names check an Expand script added to a table that was already there.
    internal static IReadOnlyList<(string Script, string Column)> NamesChecksOnExistingTables() =>
        EnforcedScripts()
            .Where(file => Kind(file) == "Expand")
            .SelectMany(file =>
            {
                var body = FunctionBody.Replace(WithoutComments(File.ReadAllText(file)).Replace("\"", ""), "AS '' ");
                var created = CreatedTable.Matches(body).Select(match => match.Groups["table"].Value.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
                return AlterActions(body)
                    .Where(altered => NamesCheck.IsMatch(altered.Action) && !created.Contains(altered.Table.ToLowerInvariant()))
                    .Select(altered => (Path.GetFileName(file), $"{(altered.Table.Contains('.') ? altered.Table : "public." + altered.Table)}.{NamesCheck.Match(altered.Action).Groups["column"].Value}".ToLowerInvariant()));
            })
            .ToList();

    internal static IReadOnlyList<string> NamesTakenAway(IEnumerable<(string Name, string Sql)> scripts)
    {
        var allowed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var (name, sql) in scripts)
        {
            var body = FunctionBody.Replace(WithoutComments(sql).Replace("\"", ""), "AS '' ");
            foreach (Match check in NamesList.Matches(body))
            {
                if (TableNamed.Matches(body[..check.Index]).LastOrDefault() is not { } table)
                    continue;

                var column = $"{Unqualified(table.Groups["table"].Value)}.{check.Groups["column"].Value}".ToLowerInvariant();
                var names = check.Groups["value"].Captures.Select(capture => capture.Value).ToHashSet(StringComparer.Ordinal);
                if (name.Contains("_Expand_", StringComparison.Ordinal) && allowed.TryGetValue(column, out var before) && before.Except(names).ToList() is { Count: > 0 } gone)
                    failures.Add($"  {name}: the check on {column} no longer allows {string.Join(", ", gone.Order(StringComparer.Ordinal))}");
                allowed[column] = names;
            }
        }

        return failures;
    }

    private static IEnumerable<string> EnforcedScripts() =>
        Directory.GetFiles(ScriptsDirectory, "*.sql").Where(file => ScriptNumber(file) >= FirstEnforcedScript).OrderBy(file => file, StringComparer.Ordinal);

    private static int ScriptNumber(string file) =>
        int.TryParse(Path.GetFileName(file).AsSpan(0, 4), out var number) ? number : 0;

    private static string Kind(string file) =>
        ExpandOrContract.Match(Path.GetFileName(file)).Groups["kind"].Value;

    private static Func<string, bool> ExpandScriptExistsBefore(string contractFile) =>
        expandName => File.Exists(Path.Combine(ScriptsDirectory, expandName)) && ScriptNumber(expandName) < ScriptNumber(contractFile);
}
