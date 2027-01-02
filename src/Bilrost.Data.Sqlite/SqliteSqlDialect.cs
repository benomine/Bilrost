namespace Bilrost.Data.Sqlite;

/// <summary>
/// SQLite dialect: double-quoted identifiers, a prefix-based schema convention (SQLite has no schema
/// objects), autoincrement row ids, ISO-8601 UTC timestamps stored as <c>TEXT</c>, and a counter table
/// that emulates the two batch sequences. Every INSERT/SELECT/UPDATE statement is inherited from
/// <see cref="RelationalSqlDialect"/>; this class supplies only the engine-specific hooks: quoting,
/// column types, the identity strategy, the counter-table DDL, and the id-marked primary keys that
/// make the base-class inserts work in both shapes (id supplied, and id generated via
/// <c>INSERT ... RETURNING</c>).
/// </summary>
public sealed class SqliteSqlDialect : RelationalSqlDialect
{
    private readonly string _schemaName;

    /// <summary>Creates a dialect whose tables carry the <c>{schemaName}_</c> prefix, e.g.
    /// <c>"bilrost_BATCH_JOB_INSTANCE"</c>. The schema name is used verbatim, so its case is preserved.</summary>
    public SqliteSqlDialect(string schemaName)
    {
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        _schemaName = schemaName;
    }

    /// <inheritdoc/>
    public override string SchemaName => _schemaName;

    /// <inheritdoc/>
    public override string QuoteIdentifier(string identifier)
        => $"\"{identifier}\"";

    /// <summary>Unbounded text for the <c>SHORT_CONTEXT</c> payload: SQLite has no length limits, so
    /// bounded strings are also declared as <c>TEXT</c>.</summary>
    public override string TextType => "TEXT";

    /// <inheritdoc/>
    public override string VarcharType(int length) => TextType;

    /// <inheritdoc/>
    public override string BigIntType => "INTEGER";

    /// <inheritdoc/>
    public override string CharType => "CHAR(1)";


    /// <summary>Timestamps are ISO-8601 UTC text, which SQLite sorts and compares lexicographically.</summary>
    public override string TimestampType => "TEXT";

    /// <summary>SQLite has no date affinity; a date without a time is ISO-8601 text.</summary>
    public override string DateType => "TEXT";

    /// <summary>SQLite has no time-of-day affinity; the value is stored as text.</summary>
    public override string TimeType => "TEXT";

    /// <summary>SQLite has no UUID type; a GUID is stored as its text form.</summary>
    public override string GuidType => "TEXT";

    /// <summary>Exact numbers use SQLite's NUMERIC affinity, which keeps integers as integers.</summary>
    public override string DecimalType => "NUMERIC";

    /// <summary>SQLite has no boolean type; the flag is stored as an integer 0/1.</summary>
    public override string BooleanType => "INTEGER";

    /// <summary>SQLite produces row ids from the autoincrement primary key at insert time; the id comes
    /// back through the base class's <c>INSERT ... RETURNING</c> statements.</summary>
    public override IdentityStrategy IdentityStrategy => IdentityStrategy.AutoIncrement;

    /// <summary>
    /// Atomically increments and returns the counter row of one sequence:
    /// <c>UPDATE "bilrost_BATCH_SEQUENCE" SET "value" = "value" + 1 WHERE "name" = 'BATCH_JOB_SEQ' RETURNING "value"</c>.
    /// The sequence name is inlined as a single-quoted literal, so the statement runs with no parameters,
    /// exactly how <see cref="RelationalJobRepository"/> calls it. SQLite requires version 3.24+ for
    /// <c>UPDATE ... RETURNING</c>; Microsoft.Data.Sqlite bundles a newer SQLite.
    /// </summary>
    public override string NextIdSql(string sequenceName)
        => $"UPDATE {Qualify(SequenceTable)} SET {Col(SequenceValue)} = {Col(SequenceValue)} + 1 WHERE {Col(SequenceName)} = '{sequenceName}' RETURNING {Col(SequenceValue)}";

    /// <summary>SQLite has no schema objects; the prefix convention replaces them, so there is nothing to create.</summary>
    protected override string? CreateSchemaStatement => null;

    /// <summary>SQLite has no schema objects; there is nothing to drop.</summary>
    protected override string? DropSchemaStatement => null;

    /// <summary>
    /// Idempotent counter-table DDL: one <c>BATCH_SEQUENCE</c> table keyed by sequence name, plus an
    /// insert that seeds the job and step counters at zero only when they are absent. The
    /// <c>INSERT OR IGNORE</c> keeps the seeding idempotent across runs.
    /// </summary>
    protected override IEnumerable<string> CreateSequenceSql =>
    [
        CreateTableSql(Qualify(SequenceTable), $"{Col(SequenceName)} TEXT PRIMARY KEY, {Col(SequenceValue)} INTEGER NOT NULL"),
        $"INSERT OR IGNORE INTO {Qualify(SequenceTable)} ({Col(SequenceName)}, {Col(SequenceValue)}) VALUES ('{BilrostTables.JobSequence}', 0), ('{BilrostTables.StepSequence}', 0)",
    ];

    /// <summary>Idempotent drop of the counter table; the batch tables are dropped by the statement list before it.</summary>
    protected override IEnumerable<string> DropSequenceSql =>
    [
        DropTableSql(Qualify(SequenceTable)),
    ];

    /// <summary>
    /// Idempotent CREATE TABLE wrapper. The body built by the base class lists the id column as
    /// <c>{id} INTEGER NOT NULL ... PRIMARY KEY ({id})</c>; SQLite only lets an omitted id auto-generate
    /// when the column is a strict rowid alias, so the first column is rewritten to
    /// <c>"ID" INTEGER PRIMARY KEY AUTOINCREMENT</c> and its trailing table-level primary key is removed.
    /// </summary>
    protected override string CreateTableSql(string qualifiedTable, string body)
        => $"CREATE TABLE IF NOT EXISTS {qualifiedTable} ({RewriteIdColumn(body)})";

    /// <summary>Upper bound for the context payload: one megabyte. SQLite accepts arbitrarily large TEXT,
    /// so this is a generous ceiling shared with the Postgres and Sql Server modules.</summary>
    public override int MaxContextBytes { get; } = 1_048_576;

    /// <summary>SQLite has no native JSON column type; the context is stored as TEXT. SQLite 3.38+ ships
    /// the <c>json()</c> functions, so querying the payload is possible, but the column itself is text.</summary>
    public override bool SupportsJsonColumn => true;

    /// <summary>
    /// Schema prefix convention: SQLite has no schema objects, so the schema name is glued to the table
    /// name with an underscore, e.g. <c>"bilrost_BATCH_JOB_INSTANCE"</c>, and the whole identifier is quoted.
    /// </summary>
    public override string Qualify(string table) => $"\"{_schemaName}_{table}\"";

    /// <summary>Name of the counter table that emulates the batch sequences.</summary>
    private const string SequenceTable = "BATCH_SEQUENCE";

    private const string SequenceName = "name";

    private const string SequenceValue = "value";

    private static string Col(string name) => "\"" + name + "\"";

    /// <summary>Rewrites the leading id column of a base-class table body into an
    /// <c>INTEGER PRIMARY KEY AUTOINCREMENT</c> rowid alias and drops the redundant table-level primary key.</summary>
    private static string RewriteIdColumn(string body)
    {
        var separator = body.IndexOf(',');
        if (separator <= 0)
        {
            return body;
        }

        var firstColumn = body[..separator];
        var rest = body[(separator + 1)..];
        var open = firstColumn.IndexOf('(');
        var close = firstColumn.LastIndexOf(')');
        if (open < 0 || close <= open)
        {
            return body;
        }

        var idColumn = firstColumn.Substring(open + 1, close - open - 1);
        var rewritten = $"\"{idColumn}\" INTEGER PRIMARY KEY AUTOINCREMENT";
        var tableKeyPrefix = $", PRIMARY KEY (\"{idColumn}\")";
        if (rest.StartsWith(tableKeyPrefix, StringComparison.Ordinal))
        {
            rest = rest[tableKeyPrefix.Length..];
        }

        return rewritten + rest;
    }
}