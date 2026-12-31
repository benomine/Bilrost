namespace Bifrost.Data.Postgres;

/// <summary>
/// PostgreSQL dialect: double-quoted identifiers, schema qualification, sequences for ids,
/// <c>TIMESTAMPTZ</c> timestamps, and TEXT columns for the persisted execution context.
/// Every INSERT/SELECT/UPDATE statement and the idempotent DDL are inherited from
/// <see cref="RelationalSqlDialect"/>; this class supplies only the engine-specific hooks.
/// </summary>
public sealed class PostgresSqlDialect : RelationalSqlDialect
{
    private readonly string _schemaName;

    /// <summary>Creates a dialect that owns the given schema (default <c>bifrost</c>). The schema name is
    /// used verbatim, so its case is preserved in every quoted identifier.</summary>
    public PostgresSqlDialect(string schemaName)
    {
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        _schemaName = schemaName;
    }

    /// <inheritdoc/>
    public override string SchemaName => _schemaName;

    /// <inheritdoc/>
    public override string QuoteIdentifier(string identifier)
        => $"\"{identifier}\"";

    /// <summary>
    /// Context columns are <c>TEXT</c>: the serialized JSON payload is sent as a string parameter, and
    /// Postgres rejects an uncast text parameter into a <c>JSONB</c> column (SQLSTATE 42804).
    /// </summary>
    protected override string TextType => "TEXT";

    /// <inheritdoc/>
    protected override string VarcharType(int length) => $"VARCHAR({length.ToString(System.Globalization.CultureInfo.InvariantCulture)})";

    /// <inheritdoc/>
    protected override string BigIntType => "BIGINT";

    /// <inheritdoc/>
    protected override string CharType => "CHAR(1)";

    /// <inheritdoc/>
    protected override string TimestampType => "TIMESTAMPTZ";

    /// <summary>Postgres produces row ids from a named sequence before the insert.</summary>
    public override IdentityStrategy IdentityStrategy => IdentityStrategy.Sequence;

    /// <summary>
    /// Selects the next value of a schema-qualified sequence, preserving the case of both names:
    /// <c>SELECT nextval('bifrost."BATCH_JOB_SEQ"')</c>. The single-quoted argument is the sequence's
    /// fully qualified name with each part double-quoted.
    /// </summary>
    public override string NextIdSql(string sequenceName)
        => $"SELECT nextval('{QuoteIdentifier(SchemaName)}.{QuoteIdentifier(sequenceName)}')";

    /// <inheritdoc/>
    protected override string CreateSchemaStatement => $"CREATE SCHEMA IF NOT EXISTS {QuoteIdentifier(SchemaName)}";

    /// <inheritdoc/>
    protected override string DropSchemaStatement => $"DROP SCHEMA IF EXISTS {QuoteIdentifier(SchemaName)} CASCADE";

    /// <summary>Idempotent CREATE SEQUENCE for the three batch sequences, qualified by the schema.</summary>
    protected override IEnumerable<string> CreateSequenceSql =>
    [
        $"CREATE SEQUENCE IF NOT EXISTS {Qualify(BifrostTables.JobSequence)}",
        $"CREATE SEQUENCE IF NOT EXISTS {Qualify(BifrostTables.StepSequence)}",
    ];

    /// <summary>Idempotent DROP SEQUENCE for the three batch sequences, qualified by the schema.</summary>
    protected override IEnumerable<string> DropSequenceSql =>
    [
        $"DROP SEQUENCE IF EXISTS {Qualify(BifrostTables.JobSequence)}",
        $"DROP SEQUENCE IF EXISTS {Qualify(BifrostTables.StepSequence)}",
    ];

    /// <summary>Logical upper bound for the context payload; <c>JSONB</c> is not size-limited, so this is a
    /// generous ceiling that keeps the persisted context well within Postgres's TOAST range.</summary>
    public override int MaxContextBytes { get; } = 1_048_576;

    /// <summary>Postgres has a native JSON column (<c>JSONB</c>).</summary>
    public override bool SupportsJsonColumn => true;
}