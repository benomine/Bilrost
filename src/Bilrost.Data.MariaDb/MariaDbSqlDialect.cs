namespace Bilrost.Data.MariaDb;

/// <summary>
/// MariaDB dialect: backtick-quoted identifiers, a prefix-based schema convention (MySQL has no
/// schema objects inside a database), <c>AUTO_INCREMENT</c> row ids read back through
/// <c>LAST_INSERT_ID()</c>, <c>DATETIME(6)</c> timestamps, and a counter table that emulates the two
/// batch sequences with the classic <c>UPDATE ... SET value = LAST_INSERT_ID(value + 1)</c> trick. Every
/// INSERT/SELECT/UPDATE statement is inherited from <see cref="RelationalSqlDialect"/>; this class
/// supplies the engine-specific hooks: quoting, column types, the identity strategy, the counter-table
/// DDL, and the insert clause that returns the generated id.
/// </summary>
public sealed class MariaDbSqlDialect : RelationalSqlDialect
{
    private readonly string _schemaName;

    /// <summary>Creates a dialect whose tables carry the <c>{schemaName}_</c> prefix, e.g.
    /// <c>`bilrost_BATCH_JOB_INSTANCE`</c>, inside the database targeted by the connection string. The
    /// schema name is used verbatim, so its case is preserved.</summary>
    public MariaDbSqlDialect(string schemaName)
    {
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        _schemaName = schemaName;
    }

    /// <inheritdoc/>
    public override string SchemaName => _schemaName;

    /// <inheritdoc/>
    public override string QuoteIdentifier(string identifier)
        => $"`{identifier}`";

    /// <summary>Unbounded text for the <c>SHORT_CONTEXT</c> payload.</summary>
    protected override string TextType => "LONGTEXT";

    /// <inheritdoc/>
    protected override string VarcharType(int length) => $"VARCHAR({length})";

    /// <inheritdoc/>
    protected override string BigIntType => "BIGINT";

    /// <inheritdoc/>
    protected override string CharType => "CHAR(1)";

    /// <summary>Microsecond-precision timestamps; the engine stores UTC instants.</summary>
    protected override string TimestampType => "DATETIME(6)";

    /// <summary>MySQL generates row ids with <c>AUTO_INCREMENT</c>; the id comes back through
    /// <c>SELECT LAST_INSERT_ID()</c> appended to the insert.</summary>
    public override IdentityStrategy IdentityStrategy => IdentityStrategy.AutoIncrement;

    /// <summary>
    /// Atomically increments and returns one counter row with the MySQL sequence trick:
    /// <c>UPDATE `bilrost_BATCH_SEQUENCE` SET `value` = LAST_INSERT_ID(`value` + 1) WHERE `name` = 'BATCH_JOB_SEQ'; SELECT LAST_INSERT_ID()</c>.
    /// The sequence name is inlined as a literal, so the statement runs with no parameters. The
    /// counter value is stored in the session's last-insert-id, so concurrent updates cannot read a
    /// neighbour's value.
    /// </summary>
    public override string NextIdSql(string sequenceName)
        => $"UPDATE {Qualify(SequenceTable)} SET {Col(SequenceValue)} = LAST_INSERT_ID({Col(SequenceValue)} + 1) WHERE {Col(SequenceName)} = '{sequenceName}'; SELECT LAST_INSERT_ID()";

    /// <summary>MySQL has no <c>RETURNING</c>: the generated id comes from the session's
    /// <c>LAST_INSERT_ID()</c> in a second statement of the same command.</summary>
    protected override string ReturningIdSql(string idColumn) => "; SELECT LAST_INSERT_ID()";

    /// <summary>MySQL has no schema objects; the prefix convention replaces them, so there is nothing to create.</summary>
    protected override string? CreateSchemaStatement => null;

    /// <summary>MySQL has no schema objects; there is nothing to drop.</summary>
    protected override string? DropSchemaStatement => null;

    /// <summary>
    /// Idempotent counter-table DDL: one <c>BATCH_SEQUENCE</c> table keyed by sequence name, plus a
    /// seeding insert. <c>INSERT IGNORE</c> keeps the seeding idempotent across runs.
    /// </summary>
    protected override IEnumerable<string> CreateSequenceSql =>
    [
        CreateTableSql(Qualify(SequenceTable), $"{Col(SequenceName)} VARCHAR(64) NOT NULL PRIMARY KEY, {Col(SequenceValue)} BIGINT NOT NULL"),
        $"INSERT IGNORE INTO {Qualify(SequenceTable)} ({Col(SequenceName)}, {Col(SequenceValue)}) VALUES ('{BilrostTables.JobSequence}', 0), ('{BilrostTables.StepSequence}', 0)",
    ];

    /// <summary>Idempotent drop of the counter table; the batch tables are dropped by the statement list before it.</summary>
    protected override IEnumerable<string> DropSequenceSql =>
    [
        DropTableSql(Qualify(SequenceTable)),
    ];

    /// <summary>Upper bound for the context payload: one megabyte, shared with Postgres, Sql Server, and SQLite.</summary>
    public override int MaxContextBytes { get; } = 1_048_576;

    /// <summary>MariaDb has a JSON column type, but the batch context is stored as <c>LONGTEXT</c>, so no JSON column is used.</summary>
    public override bool SupportsJsonColumn => false;

    /// <summary>
    /// Schema prefix convention: MySQL has no schema objects inside a database, so the schema name is
    /// glued to the table name with an underscore, e.g. <c>`bilrost_BATCH_JOB_INSTANCE`</c>, and the whole
    /// identifier is quoted with backticks.
    /// </summary>
    public override string Qualify(string table) => $"`{_schemaName}_{table}`";

    /// <summary>
    /// Idempotent CREATE TABLE wrapper. The id column of the three id-generating tables is rewritten to
    /// carry <c>AUTO_INCREMENT</c>, the table-level primary key that the base class already emits makes
    /// it a valid autoincrement key, and the table is created as InnoDB with the utf8mb4 charset.
    /// </summary>
    protected override string CreateTableSql(string qualifiedTable, string body)
        => $"CREATE TABLE IF NOT EXISTS {qualifiedTable} ({WithAutoIncrement(qualifiedTable, body)}) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4";

    /// <summary>Name of the counter table that emulates the batch sequences.</summary>
    private const string SequenceTable = "BATCH_SEQUENCE";

    private const string SequenceName = "name";

    private const string SequenceValue = "value";

    private static string Col(string name) => "`" + name + "`";

    /// <summary>Adds <c>AUTO_INCREMENT</c> to the first column when the table is one of the three
    /// id-generating batch tables; the context and parameter tables keep their supplied ids.</summary>
    private static string WithAutoIncrement(string qualifiedTable, string body)
    {
        if (!qualifiedTable.Contains(BilrostTables.JobInstance, StringComparison.Ordinal)
            && !qualifiedTable.Contains(BilrostTables.JobExecution, StringComparison.Ordinal)
            && !qualifiedTable.Contains(BilrostTables.StepExecution, StringComparison.Ordinal))
        {
            return body;
        }

        var separator = body.IndexOf(',');
        if (separator <= 0)
        {
            return body;
        }

        return string.Concat(body.AsSpan(0, separator), " AUTO_INCREMENT", body.AsSpan(separator));
    }
}