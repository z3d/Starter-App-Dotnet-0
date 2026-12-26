namespace StarterApp.Tests.Conventions;

// Reads the scripts in the order they run and finds a change of rows on a table whose policy is forced. The migrator owns the tables and is no superuser, so with no tenant bound such a change
// finds no rows and says nothing. A function is read where a script calls it. What one does when the application calls it, and what a trigger does, is not read.
internal static class ForcedRowPolicies
{
    private const string Table = @"(?:IF\s+EXISTS\s+)?(?:ONLY\s+)?(?<table>[\w.]+)";
    private const string Aliased = @"(?:ONLY\s+)?(?<table>[\w.]+)(?:\s+(?:AS\s+)?(?!(?:SET|WHERE|ON|JOIN|LEFT|RIGHT|INNER|CROSS|USING|GROUP|ORDER|UNION|LOOP)\b)\w+)?";

    private static readonly Regex Altered = new($@"\bALTER\s+TABLE\s+{Table}\s+(?<actions>[\s\S]*)$", RegexOptions.IgnoreCase);
    private static readonly Regex Dropped = new($@"\bDROP\s+TABLE\s+{Table}", RegexOptions.IgnoreCase);
    private static readonly Regex Renamed = new(@"^\s*RENAME\s+TO\s+(?<name>\w+)", RegexOptions.IgnoreCase);
    private static readonly Regex Moved = new(@"^\s*SET\s+SCHEMA\s+(?<name>\w+)", RegexOptions.IgnoreCase);
    private static readonly Regex Policed = new($@"\bCREATE\s+POLICY\s+\w+\s+ON\s+{Table}", RegexOptions.IgnoreCase);
    private static readonly Regex Force = new(@"(?<!\bNO\s+)\bFORCE\s+ROW\s+LEVEL\s+SECURITY", RegexOptions.IgnoreCase);
    private static readonly Regex Lift = new(@"\bNO\s+FORCE\s+ROW\s+LEVEL\s+SECURITY|\bDISABLE\s+ROW\s+LEVEL\s+SECURITY", RegexOptions.IgnoreCase);

    // A statement a DO block builds: EXECUTE format('ALTER TABLE %s FORCE ...', name), or EXECUTE 'ALTER TABLE ' || name || ' FORCE ...'.
    private static readonly Regex Built = new(@"\bEXECUTE\s+(?:format\s*\(\s*)?(?<sql>'(?:[^']|'')*%(?:[^']|'')*'|'(?:[^']|'')*'\s*\|\|[\s\S]*)", RegexOptions.IgnoreCase);
    private static readonly Regex Joined = new(@"'\s*\|\|[\s\S]*?(?:\|\|\s*'|$)");
    private static readonly Regex BuiltChange = new(@"^\s*(?:UPDATE|DELETE\s+FROM|INSERT\s+INTO|MERGE\s+INTO)\s+(?:ONLY\s+)?[\w.]*%", RegexOptions.IgnoreCase);
    private static readonly Regex Executed = new(@"\bEXECUTE\s+'", RegexOptions.IgnoreCase);
    private static readonly Regex AnyLiteral = new(@"'(?:[^']|'')*'");
    private static readonly Regex Literal = new(@"'(?<text>[\w.]+)'");
    private static readonly Regex Block = new(@"\bDO\s+(?:LANGUAGE\s+\w+\s+)?(?<tag>\$\w*\$)(?<body>[\s\S]*?)\k<tag>", RegexOptions.IgnoreCase);

    private static readonly Regex Change = new($@"\bUPDATE\s+{Aliased}\s+SET\b|\bDELETE\s+FROM\s+{Table}|\bMERGE\s+INTO\s+{Table}|\bINSERT\s+INTO\s+{Table}(?=[\s\S]*\bSELECT\b)|\bCREATE\s+(?:\w+\s+)*?(?:TABLE|VIEW)\s+[\w.\s]+?(?:\([\w\s,]*\)\s*)?AS\s+\(?\s*(?:SELECT|WITH|TABLE)\b|\bSELECT\b[\s\S]*?\bINTO\s+(?:TEMP\w*\s+|UNLOGGED\s+)?(?:TABLE\s+)?[\w.]+\s+FROM\b", RegexOptions.IgnoreCase);
    private static readonly Regex View = new(@"\bCREATE\s+(?:OR\s+REPLACE\s+)?(?:TEMP\w*\s+|RECURSIVE\s+)*VIEW\b", RegexOptions.IgnoreCase);
    private static readonly Regex Read = new($@"\b(?:FROM|JOIN|USING)\s+{Aliased}(?:\s*,\s*{Aliased})*|\)\s*(?:AS\s+)?\w+\s*,\s*{Aliased}", RegexOptions.IgnoreCase);
    private static readonly Regex LoopOver = new(@"\bFOR\s+[\w\s,]+?\s+IN\s+(?<query>(?:SELECT|WITH)\b[\s\S]*?)\bLOOP\b", RegexOptions.IgnoreCase);

    // An empty value unbinds again.
    private static readonly Regex Bind = new(@"\bset_config\s*\(\s*'app\.tenant_id'\s*,\s*(?<value>''\s*,)?", RegexOptions.IgnoreCase);

    private static readonly Regex Routine = new(@"\bCREATE\s+(?:OR\s+REPLACE\s+)?(?:FUNCTION|PROCEDURE)\s+(?<name>[\w.]+)[^$]*?\bAS\s+(?<tag>\$\w*\$)(?<body>[\s\S]*?)\k<tag>", RegexOptions.IgnoreCase);
    private static readonly Regex Caller = new(@"(?:^|\b(?:BEGIN|THEN|LOOP|ELSE)\b)\s*(?:SELECT|PERFORM|CALL|INSERT|UPDATE|WITH)\b|:=", RegexOptions.IgnoreCase);
    private static readonly Regex Called = new(@"(?<name>[\w.]+)\s*\(");
    private static readonly Regex Comment = new(@"^\s*COMMENT\s+ON\b", RegexOptions.IgnoreCase);
    private static readonly Regex SearchPath = new(@"\bSET\s+(?:LOCAL\s+|SESSION\s+)?search_path\s*(?:=|\bTO\b)\s*(?<path>[^;]+)|\bset_config\s*\(\s*'search_path'\s*,\s*'(?<path>[^']*)'|\b(?<none>RESET\s+search_path)", RegexOptions.IgnoreCase);

    // A role that is not held to the policies changes what it likes; one the scripts make without BYPASSRLS is held to them.
    private static readonly Regex RoleSet = new(@"^\s*(?:SET\s+(?:LOCAL\s+|SESSION\s+)?ROLE\s+(?:TO\s+)?'?(?<role>\w+)|(?<reset>RESET\s+ROLE))", RegexOptions.IgnoreCase);
    private static readonly Regex RoleMade = new(@"\b(?:CREATE|ALTER)\s+ROLE\s+(?<role>\w+)(?<options>[^;]*)", RegexOptions.IgnoreCase);

    public static IReadOnlyList<string> Failures(IEnumerable<(string Name, string Sql)> scripts) => Found(scripts).Select(failure => failure.Told).ToList();

    public static IReadOnlyList<(string Script, string Table, string Told)> Found(IEnumerable<(string Name, string Sql)> scripts)
    {
        var forced = new HashSet<string>(StringComparer.Ordinal);
        var policed = new HashSet<string>(StringComparer.Ordinal);
        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var routines = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<(string Script, string Table, string Told)>();
        foreach (var (name, sql) in scripts)
        {
            foreach (Match routine in Routine.Matches(MigrationCompatibilityConventionTests.WithoutComments(sql).Replace("\"", "", StringComparison.Ordinal)))
                routines[Unqualified(routine.Groups["name"].Value)] = routine.Groups["body"].Value;
            foreach (Match made in RoleMade.Matches(sql))
            {
                if (Regex.IsMatch(made.Groups["options"].Value, @"\bBYPASSRLS\b|(?<!NO)\bSUPERUSER\b", RegexOptions.IgnoreCase))
                    held.Remove(made.Groups["role"].Value);
                else if (Regex.IsMatch(made.Value, @"^CREATE|\bNOBYPASSRLS\b", RegexOptions.IgnoreCase))
                    held.Add(made.Groups["role"].Value);
            }

            var body = MigrationCompatibilityConventionTests.WithoutFunctionBodies(sql);
            var blocks = Block.Matches(body).Select(match => (match.Index, End: match.Index + match.Length, Text: match.Groups["body"].Value)).ToList();
            var lifted = new HashSet<string>(StringComparer.Ordinal);
            var path = new List<string>();
            var isBound = false;
            var isFree = false;
            var at = 0;
            foreach (var whole in MigrationCompatibilityConventionTests.Statements(body))
            {
                var start = body.IndexOf(whole, at, StringComparison.Ordinal);
                at = start + whole.Length;
                if (Comment.IsMatch(whole))
                    continue;
                var block = blocks.FirstOrDefault(candidate => candidate.Index < at && candidate.End > start).Text;
                // Each block and each statement outside one is a transaction's worth of its own; a loop binds each tenant.
                isBound = block is not null && isBound;

                if (SearchPath.Match(whole) is { Success: true } looked)
                    path = [.. looked.Groups["path"].Value.Split(',').Select(schema => schema.Trim(' ', '\'', '\r', '\n', '\t').ToLowerInvariant()).Where(schema => schema.Length > 0 && schema is not ("public" or "pg_catalog" or "$user" or "default"))];
                if (RoleSet.Match(whole) is { Success: true } role)
                    isFree = !role.Groups["reset"].Success && !string.Equals(role.Groups["role"].Value, "NONE", StringComparison.OrdinalIgnoreCase) && !held.Contains(role.Groups["role"].Value);

                // What a literal says is done by nobody, unless it is executed.
                var statement = Executed.IsMatch(whole) || Bind.IsMatch(whole) || Built.IsMatch(whole) ? whole : AnyLiteral.Replace(whole, "''");
                policed.UnionWith(Policed.Matches(statement).Select(match => Resolved(Named(match))));
                foreach (var table in LoopOver.Matches(statement).SelectMany(loop => Tables(Read, loop.Groups["query"].Value)).Select(Resolved).Where(IsForced))
                    failures.Add((name, table, $"{name} loops over the rows of {table}, whose policy is forced, so it loops over none."));
                if (Bind.Match(statement) is { Success: true } bind)
                    isBound = !bind.Groups["value"].Success && Regex.IsMatch(block ?? string.Empty, @"\bLOOP\b", RegexOptions.IgnoreCase);

                if (Built.Match(statement) is { Success: true } built)
                    ReadBuilt(Joined.Replace(built.Groups["sql"].Value, "%").Trim('\''), block ?? statement, name);
                else if (Altered.Match(statement) is { Success: true } altered)
                    ReadAltered(Resolved(Named(altered)), altered.Groups["actions"].Value);
                else if (!isBound && !isFree)
                {
                    ReadChange(statement);
                    if (Caller.IsMatch(statement))
                        ReadCalled(statement, []);
                }

                foreach (var table in Dropped.Matches(statement).Select(match => Resolved(Named(match))))
                {
                    forced.Remove(table);
                    lifted.Remove(table);
                }
            }

            failures.AddRange(lifted.Select(table => (name, table, $"{name} switches the force off on {table} and not on again: ALTER TABLE {table} FORCE ROW LEVEL SECURITY.")));

            // A name without a schema is looked for in the schemas of the search path.
            string Resolved(string table) => table.Contains('.', StringComparison.Ordinal) || path.Count == 0
                ? table
                : path.Select(schema => $"{schema}.{table}").FirstOrDefault(known => forced.Contains(known) || policed.Contains(known)) ?? (forced.Contains(table) || policed.Contains(table) ? table : $"{path[0]}.{table}");

            void ReadChange(string changing)
            {
                if (Change.IsMatch(changing) && !View.IsMatch(changing))
                    failures.AddRange(Tables(Change, changing).Concat(Tables(Read, changing)).Select(Resolved).Where(IsForced).Distinct(StringComparer.Ordinal).Select(table => (name, table, Told(name, table))));
            }

            // A function that binds the tenant for itself is not followed.
            void ReadCalled(string calling, HashSet<string> seen)
            {
                foreach (var called in Called.Matches(calling).Select(match => Unqualified(match.Groups["name"].Value)))
                {
                    if (!routines.TryGetValue(called, out var text) || !seen.Add(called) || Bind.IsMatch(text))
                        continue;
                    foreach (var inside in MigrationCompatibilityConventionTests.Statements(text))
                    {
                        ReadChange(inside);
                        ReadCalled(inside, seen);
                    }
                }
            }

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

                if (Moved.Match(actions) is { Success: true } moved && forced.Remove(table))
                    forced.Add(Unqualified($"{moved.Groups["name"].Value}.{table[(table.LastIndexOf('.') + 1)..]}"));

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
                else if (!isBound && !isFree && BuiltChange.IsMatch(builtSql))
                {
                    failures.AddRange(Meant(forced).Where(IsForced).Select(table => (script, table, Told(script, table))));
                }

                IEnumerable<string> Meant(HashSet<string> known) => known.Overlaps(spelled) ? known.Where(spelled.Contains) : known;
            }
        }

        return failures.Distinct().ToList();
    }

    private static string Told(string script, string table) =>
        $"{script} changes rows by what is in {table}, whose policy is forced, so the migrator finds none and nothing is changed. Lift it for the change (ALTER TABLE {table} NO FORCE ROW LEVEL SECURITY, then FORCE again in the same script), or bind each tenant in a loop (set_config('app.tenant_id', ...)).";

    private static IEnumerable<string> Tables(Regex pattern, string sql) =>
        pattern.Matches(sql).SelectMany(match => match.Groups["table"].Captures).Select(capture => Unqualified(capture.Value));

    private static string Named(Match match) => Unqualified(match.Groups["table"].Value);

    private static string Unqualified(string table) =>
        table.ToLowerInvariant() is var lower && lower.StartsWith("public.", StringComparison.Ordinal) ? lower["public.".Length..] : lower;
}
