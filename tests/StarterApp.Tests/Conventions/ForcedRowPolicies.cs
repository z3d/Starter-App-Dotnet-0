namespace StarterApp.Tests.Conventions;

// Reads the scripts in the order they run and finds a change of rows on a table whose policy is forced. The migrator owns the tables and is no superuser, so with no tenant bound such a change
// finds no rows and says nothing. What a function does when it is called later is not read.
internal static class ForcedRowPolicies
{
    private const string Table = @"(?:IF\s+EXISTS\s+)?(?:ONLY\s+)?(?<table>[\w.]+)";
    private const string Aliased = @"(?:ONLY\s+)?(?<table>[\w.]+)(?:\s+(?:AS\s+)?(?!(?:SET|WHERE|ON|JOIN|LEFT|RIGHT|INNER|CROSS|USING|GROUP|ORDER|UNION|LOOP)\b)\w+)?";

    private static readonly Regex Altered = new($@"\bALTER\s+TABLE\s+{Table}\s+(?<actions>[\s\S]*)$", RegexOptions.IgnoreCase);
    private static readonly Regex Dropped = new($@"\bDROP\s+TABLE\s+{Table}", RegexOptions.IgnoreCase);
    private static readonly Regex Renamed = new(@"^\s*RENAME\s+TO\s+(?<name>\w+)", RegexOptions.IgnoreCase);
    private static readonly Regex Policed = new($@"\bCREATE\s+POLICY\s+\w+\s+ON\s+{Table}", RegexOptions.IgnoreCase);
    private static readonly Regex Force = new(@"(?<!\bNO\s+)\bFORCE\s+ROW\s+LEVEL\s+SECURITY", RegexOptions.IgnoreCase);
    private static readonly Regex Lift = new(@"\bNO\s+FORCE\s+ROW\s+LEVEL\s+SECURITY|\bDISABLE\s+ROW\s+LEVEL\s+SECURITY", RegexOptions.IgnoreCase);

    // A statement a DO block builds: EXECUTE format('ALTER TABLE %s FORCE ...', name).
    private static readonly Regex Built = new(@"\bEXECUTE\s+(?:format\s*\(\s*)?'(?<sql>(?:[^']|'')*%(?:[^']|'')*)'", RegexOptions.IgnoreCase);
    private static readonly Regex BuiltChange = new(@"^\s*(?:UPDATE|DELETE\s+FROM|INSERT\s+INTO|MERGE\s+INTO)\s+(?:ONLY\s+)?[\w.]*%", RegexOptions.IgnoreCase);
    private static readonly Regex Literal = new(@"'(?<text>[\w.]+)'");
    private static readonly Regex Block = new(@"\bDO\s+(?:LANGUAGE\s+\w+\s+)?(?<tag>\$\w*\$)(?<body>[\s\S]*?)\k<tag>", RegexOptions.IgnoreCase);

    private static readonly Regex Change = new($@"\bUPDATE\s+{Aliased}\s+SET\b|\bDELETE\s+FROM\s+{Table}|\bMERGE\s+INTO\s+{Table}|\bINSERT\s+INTO\s+{Table}(?=[\s\S]*\bSELECT\b)", RegexOptions.IgnoreCase);
    private static readonly Regex Read = new($@"\b(?:FROM|JOIN|USING)\s+{Aliased}(?:\s*,\s*{Aliased})*", RegexOptions.IgnoreCase);
    private static readonly Regex LoopOver = new(@"\bFOR\s+[\w\s,]+?\s+IN\s+(?<query>(?:SELECT|WITH)\b[\s\S]*?)\bLOOP\b", RegexOptions.IgnoreCase);

    // An empty value unbinds again.
    private static readonly Regex Bind = new(@"\bset_config\s*\(\s*'app\.tenant_id'\s*,\s*(?<value>''\s*,)?", RegexOptions.IgnoreCase);

    public static IReadOnlyList<string> Failures(IEnumerable<(string Name, string Sql)> scripts)
    {
        var forced = new HashSet<string>(StringComparer.Ordinal);
        var policed = new HashSet<string>(StringComparer.Ordinal);
        var failures = new List<string>();
        foreach (var (name, sql) in scripts)
        {
            var body = MigrationCompatibilityConventionTests.WithoutFunctionBodies(sql);
            var blocks = Block.Matches(body).Select(match => (match.Index, End: match.Index + match.Length, Text: match.Groups["body"].Value)).ToList();
            var lifted = new HashSet<string>(StringComparer.Ordinal);
            var isBound = false;
            var at = 0;
            foreach (var statement in body.Split(';'))
            {
                var start = at;
                at += statement.Length + 1;
                var block = blocks.FirstOrDefault(candidate => candidate.Index < start + statement.Length && candidate.End > start).Text;
                // Each block and each statement outside one is a transaction's worth of its own; a loop binds each tenant.
                isBound = block is not null && isBound;

                policed.UnionWith(Policed.Matches(statement).Select(Named));
                foreach (var table in LoopOver.Matches(statement).SelectMany(loop => Tables(Read, loop.Groups["query"].Value)).Where(IsForced))
                    failures.Add($"{name} loops over the rows of {table}, whose policy is forced, so it loops over none.");
                if (Bind.Match(statement) is { Success: true } bind)
                    isBound = !bind.Groups["value"].Success && Regex.IsMatch(block ?? string.Empty, @"\bLOOP\b", RegexOptions.IgnoreCase);

                if (Built.Match(statement) is { Success: true } built)
                    ReadBuilt(built.Groups["sql"].Value, block ?? statement, name);
                else if (Altered.Match(statement) is { Success: true } altered)
                    ReadAltered(Named(altered), altered.Groups["actions"].Value);
                else if (!isBound && Change.IsMatch(statement))
                    failures.AddRange(Tables(Change, statement).Concat(Tables(Read, statement)).Where(IsForced).Distinct(StringComparer.Ordinal).Select(table => Told(name, table)));

                foreach (var table in Dropped.Matches(statement).Select(Named))
                {
                    forced.Remove(table);
                    lifted.Remove(table);
                }
            }

            failures.AddRange(lifted.Select(table => $"{name} switches the force off on {table} and not on again: ALTER TABLE {table} FORCE ROW LEVEL SECURITY."));

            bool IsForced(string table) => forced.Contains(table) && !lifted.Contains(table);

            void ReadAltered(string table, string actions)
            {
                if (Lift.IsMatch(actions) && forced.Contains(table))
                    lifted.Add(table);
                if (Force.IsMatch(actions))
                {
                    forced.Add(table);
                    lifted.Remove(table);
                }

                if (Renamed.Match(actions) is { Success: true } renamed && forced.Remove(table))
                    forced.Add(table.Contains('.', StringComparison.Ordinal) ? $"{table[..table.LastIndexOf('.')]}.{renamed.Groups["name"].Value.ToLowerInvariant()}" : renamed.Groups["name"].Value.ToLowerInvariant());
            }

            // The names are those the block spells out; with none, it asks the catalogue, and may mean any table that has a policy.
            void ReadBuilt(string builtSql, string source, string script)
            {
                var spelled = Literal.Matches(source).Select(match => Unqualified(match.Groups["text"].Value)).ToHashSet(StringComparer.Ordinal);
                if (Lift.IsMatch(builtSql))
                    lifted.UnionWith(Meant(forced));
                else if (Force.IsMatch(builtSql))
                {
                    var tables = Meant(policed).ToList();
                    forced.UnionWith(tables);
                    lifted.ExceptWith(tables);
                }
                else if (!isBound && BuiltChange.IsMatch(builtSql))
                {
                    failures.AddRange(Meant(forced).Where(IsForced).Select(table => Told(script, table)));
                }

                IEnumerable<string> Meant(HashSet<string> known) => known.Overlaps(spelled) ? known.Where(spelled.Contains) : known;
            }
        }

        return failures.Distinct(StringComparer.Ordinal).ToList();
    }

    private static string Told(string script, string table) =>
        $"{script} changes rows by what is in {table}, whose policy is forced, so the migrator finds none and nothing is changed. Lift it for the change (ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY, then FORCE again in the same script), or bind each tenant in a loop (set_config('app.tenant_id', ...)).";

    private static IEnumerable<string> Tables(Regex pattern, string sql) =>
        pattern.Matches(sql).SelectMany(match => match.Groups["table"].Captures).Select(capture => Unqualified(capture.Value));

    private static string Named(Match match) => Unqualified(match.Groups["table"].Value);

    private static string Unqualified(string table) =>
        table.ToLowerInvariant() is var lower && lower.StartsWith("public.", StringComparison.Ordinal) ? lower["public.".Length..] : lower;
}
