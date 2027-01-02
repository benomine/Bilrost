using System.Globalization;

namespace Bilrost.Data.SqlServer;

/// <summary>
/// SQL Server dialect: bracket-quoted identifiers, schema qualification, sequences for row ids,
/// <c>DATETIME2</c> timestamps, and <c>NVARCHAR(MAX)</c> for the persisted execution context.
/// Every INSERT/SELECT/UPDATE statement and the idempotent DDL skeleton are inherited from
/// <see cref="RelationalSqlDialect"/>; this class supplies only the engine-specific hooks:
/// quoting, column types, the sequence-based identity strategy, the schema-guarded DDL, and the
/// <c>OFFSET/FETCH</c> pagination clauses that SQL Server requires in place of <c>LIMIT/OFFSET</c>.
/// </summary>
public sealed class SqlServerSqlDialect : RelationalSqlDialect
{
    private readonly string _schemaName;

    /// <summary>Creates a dialect that owns the given schema (default <c>bilrost</c>). The schema name is
    /// used verbatim, so its case is preserved in every bracket-quoted identifier.</summary>
    public SqlServerSqlDialect(string schemaName)
    {
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        _schemaName = schemaName;
    }

    /// <inheritdoc/>
    public override string SchemaName => _schemaName;

    /// <inheritdoc/>
    public override string QuoteIdentifier(string identifier)
        => $"[{identifier}]";

    /// <summary>Unbounded Unicode text for the <c>SHORT_CONTEXT</c> payload: <c>NVARCHAR(MAX)</c>.</summary>
    public override string TextType => "NVARCHAR(MAX)";

    /// <inheritdoc/>
    public override string VarcharType(int length)
        => $"NVARCHAR({length.ToString(CultureInfo.InvariantCulture)})";

    /// <inheritdoc/>
    public override string BigIntType => "BIGINT";

    /// <inheritdoc/>
    public override string CharType => "CHAR(1)";

    /// <summary>SQL Server stores a 16-byte identifier as <c>UNIQUEIDENTIFIER</c>.</summary>
    public override string GuidType => "UNIQUEIDENTIFIER";

    /// <summary>SQL Server stores a true/false flag as <c>BIT</c>.</summary>
    public override string BooleanType => "BIT";

    /// <inheritdoc/>
    public override string TimestampType => "DATETIME2";

    /// <summary>SQL Server produces row ids from named sequences before the insert; there is no
    /// <c>RETURNING</c> clause, so the id comes from <see cref="NextIdSql(string)"/>.</summary>
    public override IdentityStrategy IdentityStrategy => IdentityStrategy.Sequence;

    /// <summary>
    /// Selects the next value of a schema-qualified sequence:
    /// <c>SELECT NEXT VALUE FOR [bilrost].[BATCH_JOB_SEQ]</c>. Both parts are bracket-quoted, so the
    /// case of the schema and sequence names is preserved.
    /// </summary>
    public override string NextIdSql(string sequenceName)
        => $"SELECT NEXT VALUE FOR {Qualify(sequenceName)}";

    /// <summary>
    /// Idempotent schema creation. SQL Server has no <c>CREATE SCHEMA IF NOT EXISTS</c>, so the guard
    /// checks <c>sys.schemas</c> and runs the statement through <c>EXEC</c>, which keeps
    /// <c>CREATE SCHEMA</c> as the first statement of a batch inside the dynamic call.
    /// </summary>
    protected override string CreateSchemaStatement =>
        $"IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'{_schemaName}') EXEC(N'CREATE SCHEMA {QuoteIdentifier(_schemaName)}')";

    /// <summary>Idempotent schema drop; the batch tables are dropped by the statement list before it.</summary>
    protected override string DropSchemaStatement =>
        $"IF EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'{_schemaName}') EXEC(N'DROP SCHEMA {QuoteIdentifier(_schemaName)}')";

    /// <summary>Idempotent <c>CREATE SEQUENCE</c> for the job and step sequences, guarded by
    /// <c>sys.sequences</c>; SQL Server has no <c>CREATE SEQUENCE IF NOT EXISTS</c>.</summary>
    protected override IEnumerable<string> CreateSequenceSql =>
    [
        GuardedCreateSequence(BilrostTables.JobSequence),
        GuardedCreateSequence(BilrostTables.StepSequence),
    ];

    /// <summary>Idempotent <c>DROP SEQUENCE</c> for the job and step sequences, guarded by
    /// <c>sys.sequences</c>.</summary>
    protected override IEnumerable<string> DropSequenceSql =>
    [
        GuardedDropSequence(BilrostTables.JobSequence),
        GuardedDropSequence(BilrostTables.StepSequence),
    ];

    /// <summary>
    /// Idempotent <c>CREATE TABLE</c> wrapper. SQL Server has no <c>CREATE TABLE IF NOT EXISTS</c>,
    /// so the table is created only when <c>OBJECT_ID(qualifiedTable, 'U')</c> returns null.
    /// </summary>
    protected override string CreateTableSql(string qualifiedTable, string body)
        => $"""
           IF OBJECT_ID(N'{qualifiedTable}', N'U') IS NULL
               CREATE TABLE {qualifiedTable} ({body})
           """;

    /// <summary>Idempotent <c>DROP TABLE</c>, guarded by the same <c>OBJECT_ID</c> check.</summary>
    protected override string DropTableSql(string qualifiedTable)
        => $"IF OBJECT_ID(N'{qualifiedTable}', N'U') IS NOT NULL DROP TABLE {qualifiedTable}";

    /// <summary>Empty: SQL Server has no <c>RETURNING</c> clause, and the sequence strategy supplies
    /// the id before the insert, so nothing comes back from the insert itself.</summary>
    protected override string ReturningIdSql(string idColumn) => string.Empty;

    /// <summary>
    /// Rows/offsets clause for the explorer's paginated queries. SQL Server requires the offset
    /// clause first: <c>OFFSET @p2 ROWS FETCH NEXT @p1 ROWS ONLY</c>, appended after the query's
    /// own <c>ORDER BY</c>.
    /// </summary>
    protected override string PagingClause(string limitParameter, string offsetParameter)
        => $" OFFSET {offsetParameter} ROWS FETCH NEXT {limitParameter} ROWS ONLY";

    /// <summary>Keeps the first row of an ordered query; the queries that use it already carry an
    /// <c>ORDER BY</c>, which SQL Server's <c>OFFSET/FETCH</c> requires.</summary>
    protected override string LimitOneClause => " OFFSET 0 ROWS FETCH NEXT 1 ROWS ONLY";

    /// <summary>Upper bound for the context payload: one megabyte, a realistic ceiling for an
    /// <c>NVARCHAR(MAX)</c> column that keeps rows out of the LOB-heavy 2 GB range.</summary>
    public override int MaxContextBytes { get; } = 1_048_576;

    /// <summary>SQL Server 2016 and later store the context as a native <c>JSON</c> column.</summary>
    public override bool SupportsJsonColumn => true;

    private string GuardedCreateSequence(string sequenceName)
        => $"IF NOT EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'{sequenceName}' AND schema_id = SCHEMA_ID(N'{_schemaName}')) EXEC(N'CREATE SEQUENCE {Qualify(sequenceName)}')";

    private string GuardedDropSequence(string sequenceName)
        => $"IF EXISTS (SELECT 1 FROM sys.sequences WHERE name = N'{sequenceName}' AND schema_id = SCHEMA_ID(N'{_schemaName}')) EXEC(N'DROP SEQUENCE {Qualify(sequenceName)}')";
}