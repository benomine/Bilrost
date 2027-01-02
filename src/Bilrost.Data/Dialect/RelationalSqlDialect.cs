namespace Bilrost.Data;

/// <summary>
/// Shared SQL source for all relational providers. A concrete provider implements only a handful
/// of hooks (schema name, identifier quoting, column types, identity strategy, sequence DDL) and
/// inherits every INSERT/SELECT/UPDATE statement plus the idempotent DDL from this class.
/// </summary>
public abstract class RelationalSqlDialect : ISqlDialect
{
    private string? _insertJobInstanceSql;
    private string? _insertJobInstanceReturningSql;
    private string? _selectJobInstanceSql;
    private string? _selectJobInstanceByIdSql;
    private string? _selectJobExecutionSql;
    private string? _insertJobExecutionSql;
    private string? _insertJobExecutionReturningSql;
    private string? _updateJobExecutionSql;
    private string? _insertJobExecutionParamsSql;
    private string? _selectJobExecutionParamsSql;
    private string? _insertJobContextSql;
    private string? _updateJobContextSql;
    private string? _selectJobContextSql;
    private string? _insertStepExecutionSql;
    private string? _insertStepExecutionReturningSql;
    private string? _updateStepExecutionSql;
    private string? _selectStepExecutionsSql;
    private string? _selectStepExecutionByIdSql;
    private string? _insertStepContextSql;
    private string? _updateStepContextSql;
    private string? _selectStepContextSql;
    private string? _selectLatestJobExecutionForInstanceSql;
    private string? _selectJobInstancesPageSql;
    private string? _selectJobInstanceCountSql;
    private string? _selectJobExecutionsForInstanceSql;
    private string? _selectLastStepExecutionsSql;
    private string? _selectLastStepExecutionBeforeSql;
    private string? _selectJobCompleteSql;
    private string? _selectJobRunningSql;
    private string? _selectStepCompleteSql;
    private IReadOnlyList<string>? _createSchemaSql;
    private IReadOnlyList<string>? _dropSchemaSql;

    /// <summary>Schema that owns the batch tables. Providers usually take it from a constructor argument.</summary>
    public abstract string SchemaName { get; }

    /// <summary>Quoting rule: <c>"x"</c> (Postgres), <c>[x]</c> (SqlServer), <c>`x`</c>/raw (Sqlite).</summary>
    public abstract string QuoteIdentifier(string identifier);

    /// <summary>Column type for the unbounded <c>SHORT_CONTEXT</c> payload (NVARCHAR(MAX), TEXT).</summary>
    public abstract string TextType { get; }

    /// <summary>Column type for a bounded string of <paramref name="length"/> characters (VARCHAR(n)).</summary>
    public abstract string VarcharType(int length);

    /// <summary>Column type for 64-bit integers and status counters (BIGINT, INT8, INTEGER).</summary>
    public abstract string BigIntType { get; }

    /// <summary>Column type for a single-character flag, used by <c>IDENTIFYING</c> (CHAR(1)).</summary>
    public abstract string CharType { get; }

    /// <summary>Column type for timestamps (DATETIME2, TIMESTAMP WITH TIME ZONE, TEXT for Sqlite).</summary>
    public abstract string TimestampType { get; }

    /// <summary>Column type for exact numbers (DECIMAL(18,2), NUMERIC).</summary>
    public virtual string DecimalType => "DECIMAL(18,2)";

    /// <summary>Column type for a true/false flag (BOOLEAN, BIT).</summary>
    public virtual string BooleanType => "BOOLEAN";

    /// <summary>Column type for a 16-byte identifier (UUID, UNIQUEIDENTIFIER, TEXT for Sqlite).</summary>
    public virtual string GuidType => "TEXT";

    /// <summary>Column type for a date without a time (DATE, TEXT for Sqlite).</summary>
    public virtual string DateType => "DATE";

    /// <summary>Column type for a time of day (TIME, TEXT for Sqlite).</summary>
    public virtual string TimeType => "TIME";

    /// <summary>
    /// Column type for one mapped field: the <paramref name="dbType"/> declared by its
    /// <c>[Field]</c> attribute, sized by <paramref name="width"/> when the width is known. This is how a
    /// record's field layout turns into a <c>CREATE TABLE</c> body on this engine.
    /// </summary>
    public virtual string ColumnType(System.Data.DbType dbType, int? width) => dbType switch
    {
        System.Data.DbType.Byte or System.Data.DbType.SByte or System.Data.DbType.Int16
            or System.Data.DbType.UInt16 or System.Data.DbType.Int32 or System.Data.DbType.UInt32
            or System.Data.DbType.Int64 or System.Data.DbType.UInt64 => BigIntType,
        System.Data.DbType.Decimal or System.Data.DbType.Currency => DecimalType,
        System.Data.DbType.Boolean => BooleanType,
        System.Data.DbType.Guid => GuidType,
        System.Data.DbType.Date => DateType,
        System.Data.DbType.Time => TimeType,
        System.Data.DbType.DateTime or System.Data.DbType.DateTimeOffset => TimestampType,
        System.Data.DbType.String or System.Data.DbType.AnsiString
            or System.Data.DbType.StringFixedLength or System.Data.DbType.AnsiStringFixedLength
            when width is > 0 => VarcharType(width.Value),
        _ => TextType,
    };

    /// <summary>Table name qualified by a schema declared on the record; falls back to the dialect schema
    /// when the record declares none.</summary>
    public virtual string Qualify(string? schema, string table)
        => string.IsNullOrWhiteSpace(schema) ? Qualify(table) : $"{QuoteIdentifier(schema)}.{QuoteIdentifier(table)}";

    /// <summary>How row ids are produced for this engine.</summary>
    public abstract IdentityStrategy IdentityStrategy { get; }

    /// <summary>
    /// Selects the next value of the given sequence/counter for this engine, e.g.
    /// <c>SELECT NEXT VALUE FOR batch.BATCH_JOB_SEQ</c> (SqlServer),
    /// <c>SELECT nextval('batch.batch_job_seq')</c> (Postgres),
    /// <c>UPDATE ... RETURNING</c> (Sqlite counter table).
    /// </summary>
    public abstract string NextIdSql(string sequenceName);

    /// <summary>Interface view of <see cref="NextIdSql(string)"/> for the job sequence.</summary>
    string ISqlDialect.NextIdSql => NextIdSql(BilrostTables.JobSequence);

    /// <summary>Schema-qualified, quoted table name. Override for engines with a different separator.</summary>
    public virtual string Qualify(string table) => $"{QuoteIdentifier(SchemaName)}.{QuoteIdentifier(table)}";

    /// <summary>Statement that creates the schema; null when the engine has no schema concept (Sqlite).</summary>
    protected virtual string? CreateSchemaStatement => null;

    /// <summary>Statement that drops the schema; null when the engine has no schema concept.</summary>
    protected virtual string? DropSchemaStatement => null;

    /// <summary>Idempotent statements that create the batch sequences; empty for autoincrement engines.</summary>
    protected virtual IEnumerable<string> CreateSequenceSql => [];

    /// <summary>Idempotent statements that drop the batch sequences; empty for autoincrement engines.</summary>
    protected virtual IEnumerable<string> DropSequenceSql => [];

    /// <summary>Idempotent CREATE TABLE wrapper. SqlServer overrides it with an <c>OBJECT_ID</c> guard.</summary>
    protected virtual string CreateTableSql(string qualifiedTable, string body)
        => $"CREATE TABLE IF NOT EXISTS {qualifiedTable} ({body})";

    /// <summary>Idempotent DROP TABLE wrapper.</summary>
    protected virtual string DropTableSql(string qualifiedTable)
        => $"DROP TABLE IF EXISTS {qualifiedTable}";

    /// <summary>
    /// Idempotent CREATE TABLE for a mapped record: one column per mapped field, typed by its declared
    /// database type and width, with a table-level primary key over the fields marked
    /// <c>[KeyField]</c>. The generated <c>DbColumns</c> of a record feed this directly.
    /// </summary>
    public string CreateTableSql(string? schema, string table, IReadOnlyList<TableColumn> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);

        var body = new System.Text.StringBuilder();
        var keys = new List<string>();
        foreach (var column in columns)
        {
            if (body.Length > 0)
            {
                body.Append(", ");
            }

            body.Append(QuoteIdentifier(column.Name)).Append(' ').Append(ColumnType(column.DbType, column.Width));
            if (column.IsKey)
            {
                keys.Add(QuoteIdentifier(column.Name));
            }
        }

        if (keys.Count > 0)
        {
            body.Append(", PRIMARY KEY (").Append(string.Join(", ", keys)).Append(')');
        }

        return CreateTableSql(Qualify(schema, table), body.ToString());
    }

    /// <summary>Idempotent DROP TABLE for the table of a mapped record.</summary>
    public string DropTableSql(string? schema, string table) => DropTableSql(Qualify(schema, table));

    /// <summary>Clause appended to an insert so the generated key comes back in the result set.
    /// SqlServer overrides it with an empty string (sequence strategy).</summary>
    protected virtual string ReturningIdSql(string idColumn) => $" RETURNING {QuoteIdentifier(idColumn)}";

    /// <summary>Rows/offsets clause for the explorer's paginated queries.</summary>
    protected virtual string PagingClause(string limitParameter, string offsetParameter)
        => $" LIMIT {limitParameter} OFFSET {offsetParameter}";

    /// <summary>Clause that keeps only the first row of an ordered query.</summary>
    protected virtual string LimitOneClause => " LIMIT 1";

    /// <summary>Bytes accepted by the context column; providers lower it for engines with hard limits.</summary>
    public virtual int MaxContextBytes { get; } = 64_000;

    /// <summary>True when a native JSON column is available (Postgres, SqlServer 2016+).</summary>
    public virtual bool SupportsJsonColumn => true;

    /// <inheritdoc/>
    public string InsertJobInstanceSql => _insertJobInstanceSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobInstance)} ({Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.Version)}, {Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)}) VALUES (@p0, 1, @p1, @p2)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobInstanceReturningSql => _insertJobInstanceReturningSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobInstance)} ({Col(BilrostTables.Version)}, {Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)}) VALUES (1, @p0, @p1)" + ReturningIdSql(BilrostTables.JobInstanceId);

    /// <inheritdoc/>
    public string SelectJobInstanceSql => _selectJobInstanceSql ??=
        $"SELECT {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)} FROM {Qualify(BilrostTables.JobInstance)} WHERE {Col(BilrostTables.JobName)} = @p0 AND {Col(BilrostTables.JobKey)} = @p1";

    /// <summary>Job instance lookup by primary key, used when loading an execution by id.</summary>
    public string SelectJobInstanceByIdSql => _selectJobInstanceByIdSql ??=
        $"SELECT {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)} FROM {Qualify(BilrostTables.JobInstance)} WHERE {Col(BilrostTables.JobInstanceId)} = @p0";

    /// <inheritdoc/>
    public string SelectJobExecutionSql => _selectJobExecutionSql ??= JobExecutionSelect + $" WHERE {Col(BilrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobExecutionSql => _insertJobExecutionSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobExecution)} ({Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.Version)}, {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.CreateTime)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.JobConfigurationLocation)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobExecutionReturningSql => _insertJobExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobExecution)} ({Col(BilrostTables.Version)}, {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.CreateTime)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.JobConfigurationLocation)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)" + ReturningIdSql(BilrostTables.JobExecutionId);

    /// <inheritdoc/>
    public string UpdateJobExecutionSql => _updateJobExecutionSql ??=
        $"UPDATE {Qualify(BilrostTables.JobExecution)} SET {Col(BilrostTables.Status)} = @p0, {Col(BilrostTables.StartTime)} = @p1, {Col(BilrostTables.EndTime)} = @p2, {Col(BilrostTables.ExitCode)} = @p3, {Col(BilrostTables.ExitMessage)} = @p4, {Col(BilrostTables.JobConfigurationLocation)} = @p5, {Col(BilrostTables.Version)} = {Col(BilrostTables.Version)} + 1 WHERE {Col(BilrostTables.JobExecutionId)} = @p6";

    /// <inheritdoc/>
    public string InsertJobExecutionParamsSql => _insertJobExecutionParamsSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobExecutionParams)} ({Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.KeyName)}, {Col(BilrostTables.TypeCode)}, {Col(BilrostTables.Value)}, {Col(BilrostTables.Identifying)}) VALUES (@p0, @p1, @p2, @p3, @p4)";

    /// <inheritdoc/>
    public string SelectJobExecutionParamsSql => _selectJobExecutionParamsSql ??=
        $"SELECT {Col(BilrostTables.KeyName)}, {Col(BilrostTables.TypeCode)}, {Col(BilrostTables.Value)}, {Col(BilrostTables.Identifying)} FROM {Qualify(BilrostTables.JobExecutionParams)} WHERE {Col(BilrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobContextSql => _insertJobContextSql ??=
        $"INSERT INTO {Qualify(BilrostTables.JobExecutionContext)} ({Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateJobContextSql => _updateJobContextSql ??=
        $"UPDATE {Qualify(BilrostTables.JobExecutionContext)} SET {Col(BilrostTables.ShortContext)} = @p0 WHERE {Col(BilrostTables.JobExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectJobContextSql => _selectJobContextSql ??=
        $"SELECT {Col(BilrostTables.ShortContext)} FROM {Qualify(BilrostTables.JobExecutionContext)} WHERE {Col(BilrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepExecutionSql => _insertStepExecutionSql ??=
        $"INSERT INTO {Qualify(BilrostTables.StepExecution)} ({Col(BilrostTables.StepExecutionId)}, {Col(BilrostTables.Version)}, {Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.StepName)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.CommitCount)}, {Col(BilrostTables.ReadCount)}, {Col(BilrostTables.FilterCount)}, {Col(BilrostTables.WriteCount)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.ReadSkipCount)}, {Col(BilrostTables.WriteSkipCount)}, {Col(BilrostTables.ProcessSkipCount)}, {Col(BilrostTables.RollbackCount)}, {Col(BilrostTables.LastUpdated)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15, @p16)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertStepExecutionReturningSql => _insertStepExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BilrostTables.StepExecution)} ({Col(BilrostTables.Version)}, {Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.StepName)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.CommitCount)}, {Col(BilrostTables.ReadCount)}, {Col(BilrostTables.FilterCount)}, {Col(BilrostTables.WriteCount)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.ReadSkipCount)}, {Col(BilrostTables.WriteSkipCount)}, {Col(BilrostTables.ProcessSkipCount)}, {Col(BilrostTables.RollbackCount)}, {Col(BilrostTables.LastUpdated)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15)" + ReturningIdSql(BilrostTables.StepExecutionId);

    /// <inheritdoc/>
    public string UpdateStepExecutionSql => _updateStepExecutionSql ??=
        $"UPDATE {Qualify(BilrostTables.StepExecution)} SET {Col(BilrostTables.Status)} = @p0, {Col(BilrostTables.EndTime)} = @p1, {Col(BilrostTables.CommitCount)} = @p2, {Col(BilrostTables.ReadCount)} = @p3, {Col(BilrostTables.FilterCount)} = @p4, {Col(BilrostTables.WriteCount)} = @p5, {Col(BilrostTables.ExitCode)} = @p6, {Col(BilrostTables.ExitMessage)} = @p7, {Col(BilrostTables.ReadSkipCount)} = @p8, {Col(BilrostTables.WriteSkipCount)} = @p9, {Col(BilrostTables.ProcessSkipCount)} = @p10, {Col(BilrostTables.RollbackCount)} = @p11, {Col(BilrostTables.LastUpdated)} = @p12, {Col(BilrostTables.Version)} = {Col(BilrostTables.Version)} + 1 WHERE {Col(BilrostTables.StepExecutionId)} = @p13";

    /// <inheritdoc/>
    public string SelectStepExecutionsSql => _selectStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BilrostTables.JobExecutionId)} = @p0 ORDER BY {Col(BilrostTables.StepExecutionId)}";

    /// <summary>Single step execution by primary key.</summary>
    public string SelectStepExecutionByIdSql => _selectStepExecutionByIdSql ??=
        StepExecutionSelect + $" WHERE {Col(BilrostTables.StepExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepContextSql => _insertStepContextSql ??=
        $"INSERT INTO {Qualify(BilrostTables.StepExecutionContext)} ({Col(BilrostTables.StepExecutionId)}, {Col(BilrostTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateStepContextSql => _updateStepContextSql ??=
        $"UPDATE {Qualify(BilrostTables.StepExecutionContext)} SET {Col(BilrostTables.ShortContext)} = @p0 WHERE {Col(BilrostTables.StepExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectStepContextSql => _selectStepContextSql ??=
        $"SELECT {Col(BilrostTables.ShortContext)} FROM {Qualify(BilrostTables.StepExecutionContext)} WHERE {Col(BilrostTables.StepExecutionId)} = @p0";

    /// <summary>Newest execution of an instance; drives restart and the job context lookup.</summary>
    public string SelectLatestJobExecutionForInstanceSql => _selectLatestJobExecutionForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BilrostTables.JobInstanceId)} = @p0 ORDER BY {Col(BilrostTables.JobExecutionId)} DESC" + LimitOneClause;

    /// <summary>Paginated job instance list for <c>IJobExplorer.GetJobInstances(jobName, offset, limit)</c>: @p0 name, @p1 limit, @p2 offset.</summary>
    public string SelectJobInstancesPageSql => _selectJobInstancesPageSql ??=
        $"SELECT {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)} FROM {Qualify(BilrostTables.JobInstance)} WHERE {Col(BilrostTables.JobName)} = @p0 ORDER BY {Col(BilrostTables.JobInstanceId)} DESC{PagingClause("@p1", "@p2")}";

    /// <summary>Number of instances of a job.</summary>
    public string SelectJobInstanceCountSql => _selectJobInstanceCountSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BilrostTables.JobInstance)} WHERE {Col(BilrostTables.JobName)} = @p0";

    /// <summary>All executions of an instance, newest first.</summary>
    public string SelectJobExecutionsForInstanceSql => _selectJobExecutionsForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BilrostTables.JobInstanceId)} = @p0 ORDER BY {Col(BilrostTables.JobExecutionId)} DESC";

    /// <summary>Last step execution of every job execution.</summary>
    public string SelectLastStepExecutionsSql => _selectLastStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BilrostTables.StepExecutionId)} IN (SELECT MAX({Col(BilrostTables.StepExecutionId)}) FROM {Qualify(BilrostTables.StepExecution)} GROUP BY {Col(BilrostTables.JobExecutionId)}) ORDER BY {Col(BilrostTables.JobExecutionId)}";

    /// <summary>Prior execution of the same step on the same job instance: @p0 job instance,
    /// @p1 step name, @p2 id upper bound. A re-run with the same parameters creates a new job
    /// execution, so the lookup must cross executions, exactly like the in-memory repository.</summary>
    public string SelectLastStepExecutionBeforeSql => _selectLastStepExecutionBeforeSql ??=
        StepExecutionSelect + $" WHERE {Col(BilrostTables.StepName)} = @p1 AND {Col(BilrostTables.JobExecutionId)} IN (SELECT {Col(BilrostTables.JobExecutionId)} FROM {Qualify(BilrostTables.JobExecution)} WHERE {Col(BilrostTables.JobInstanceId)} = @p0) AND {Col(BilrostTables.StepExecutionId)} < @p2 ORDER BY {Col(BilrostTables.StepExecutionId)} DESC" + LimitOneClause;

    /// <summary>True when the instance has an execution with the given status: @p0 instance, @p1 status.</summary>
    public string SelectJobCompleteSql => _selectJobCompleteSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BilrostTables.JobExecution)} WHERE {Col(BilrostTables.JobInstanceId)} = @p0 AND {Col(BilrostTables.Status)} = @p1";

    /// <summary>True when the instance has a running execution: @p0 instance, @p1 status.</summary>
    public string SelectJobRunningSql => _selectJobRunningSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BilrostTables.JobExecution)} WHERE {Col(BilrostTables.JobInstanceId)} = @p0 AND {Col(BilrostTables.Status)} = @p1";

    /// <summary>Status of one step execution.</summary>
    public string SelectStepCompleteSql => _selectStepCompleteSql ??=
        $"SELECT {Col(BilrostTables.Status)} FROM {Qualify(BilrostTables.StepExecution)} WHERE {Col(BilrostTables.StepExecutionId)} = @p0";

    /// <summary>Idempotent DDL: schema, then tables in dependency order, then sequences.</summary>
    public IReadOnlyList<string> CreateSchemaSql => _createSchemaSql ??= BuildCreateSchemaSql();

    /// <summary>Idempotent teardown: sequences, then tables in reverse dependency order, then schema.</summary>
    public IReadOnlyList<string> DropSchemaSql => _dropSchemaSql ??= BuildDropSchemaSql();

    private string Col(string name) => QuoteIdentifier(name);

    private string JobExecutionSelect =>
        $"SELECT {Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.Version)}, {Col(BilrostTables.JobInstanceId)}, {Col(BilrostTables.CreateTime)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.JobConfigurationLocation)} FROM {Qualify(BilrostTables.JobExecution)}";

    private string StepExecutionSelect =>
        $"SELECT {Col(BilrostTables.StepExecutionId)}, {Col(BilrostTables.Version)}, {Col(BilrostTables.JobExecutionId)}, {Col(BilrostTables.StepName)}, {Col(BilrostTables.StartTime)}, {Col(BilrostTables.EndTime)}, {Col(BilrostTables.Status)}, {Col(BilrostTables.CommitCount)}, {Col(BilrostTables.ReadCount)}, {Col(BilrostTables.FilterCount)}, {Col(BilrostTables.WriteCount)}, {Col(BilrostTables.ExitCode)}, {Col(BilrostTables.ExitMessage)}, {Col(BilrostTables.ReadSkipCount)}, {Col(BilrostTables.WriteSkipCount)}, {Col(BilrostTables.ProcessSkipCount)}, {Col(BilrostTables.RollbackCount)}, {Col(BilrostTables.LastUpdated)} FROM {Qualify(BilrostTables.StepExecution)}";

    private IReadOnlyList<string> BuildCreateSchemaSql()
    {
        var statements = new List<string>(12);
        if (CreateSchemaStatement is not null)
        {
            statements.Add(CreateSchemaStatement);
        }

        statements.Add(CreateTableSql(Qualify(BilrostTables.JobInstance),
            $"{Col(BilrostTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BilrostTables.Version)} {BigIntType} NOT NULL, {Col(BilrostTables.JobName)} {VarcharType(100)} NOT NULL, {Col(BilrostTables.JobKey)} {VarcharType(256)} NOT NULL, PRIMARY KEY ({Col(BilrostTables.JobInstanceId)}), UNIQUE ({Col(BilrostTables.JobName)}, {Col(BilrostTables.JobKey)})"));

        statements.Add(CreateTableSql(Qualify(BilrostTables.JobExecution),
            $"{Col(BilrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.Version)} {BigIntType} NOT NULL, {Col(BilrostTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BilrostTables.CreateTime)} {TimestampType} NOT NULL, {Col(BilrostTables.StartTime)} {TimestampType}, {Col(BilrostTables.EndTime)} {TimestampType}, {Col(BilrostTables.Status)} {BigIntType} NOT NULL, {Col(BilrostTables.ExitCode)} {VarcharType(25)}, {Col(BilrostTables.ExitMessage)} {VarcharType(2500)}, {Col(BilrostTables.JobConfigurationLocation)} {VarcharType(2500)}, PRIMARY KEY ({Col(BilrostTables.JobExecutionId)}), FOREIGN KEY ({Col(BilrostTables.JobInstanceId)}) REFERENCES {Qualify(BilrostTables.JobInstance)} ({Col(BilrostTables.JobInstanceId)})"));

        statements.Add(CreateTableSql(Qualify(BilrostTables.JobExecutionParams),
            $"{Col(BilrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.KeyName)} {VarcharType(100)} NOT NULL, {Col(BilrostTables.TypeCode)} {VarcharType(6)} NOT NULL, {Col(BilrostTables.Value)} {VarcharType(250)}, {Col(BilrostTables.Identifying)} {CharType} NOT NULL, FOREIGN KEY ({Col(BilrostTables.JobExecutionId)}) REFERENCES {Qualify(BilrostTables.JobExecution)} ({Col(BilrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BilrostTables.JobExecutionContext),
            $"{Col(BilrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BilrostTables.JobExecutionId)}), FOREIGN KEY ({Col(BilrostTables.JobExecutionId)}) REFERENCES {Qualify(BilrostTables.JobExecution)} ({Col(BilrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BilrostTables.StepExecution),
            $"{Col(BilrostTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.Version)} {BigIntType} NOT NULL, {Col(BilrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.StepName)} {VarcharType(100)} NOT NULL, {Col(BilrostTables.StartTime)} {TimestampType}, {Col(BilrostTables.EndTime)} {TimestampType}, {Col(BilrostTables.Status)} {BigIntType} NOT NULL, {Col(BilrostTables.CommitCount)} {BigIntType} NOT NULL, {Col(BilrostTables.ReadCount)} {BigIntType} NOT NULL, {Col(BilrostTables.FilterCount)} {BigIntType} NOT NULL, {Col(BilrostTables.WriteCount)} {BigIntType} NOT NULL, {Col(BilrostTables.ExitCode)} {VarcharType(25)}, {Col(BilrostTables.ExitMessage)} {VarcharType(2500)}, {Col(BilrostTables.ReadSkipCount)} {BigIntType} NOT NULL, {Col(BilrostTables.WriteSkipCount)} {BigIntType} NOT NULL, {Col(BilrostTables.ProcessSkipCount)} {BigIntType} NOT NULL, {Col(BilrostTables.RollbackCount)} {BigIntType} NOT NULL, {Col(BilrostTables.LastUpdated)} {TimestampType}, PRIMARY KEY ({Col(BilrostTables.StepExecutionId)}), FOREIGN KEY ({Col(BilrostTables.JobExecutionId)}) REFERENCES {Qualify(BilrostTables.JobExecution)} ({Col(BilrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BilrostTables.StepExecutionContext),
            $"{Col(BilrostTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BilrostTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BilrostTables.StepExecutionId)}), FOREIGN KEY ({Col(BilrostTables.StepExecutionId)}) REFERENCES {Qualify(BilrostTables.StepExecution)} ({Col(BilrostTables.StepExecutionId)})"));

        foreach (var sequence in CreateSequenceSql)
        {
            statements.Add(sequence);
        }

        return statements;
    }

    private IReadOnlyList<string> BuildDropSchemaSql()
    {
        var statements = new List<string>(12);
        foreach (var sequence in DropSequenceSql)
        {
            statements.Add(sequence);
        }

        statements.Add(DropTableSql(Qualify(BilrostTables.StepExecutionContext)));
        statements.Add(DropTableSql(Qualify(BilrostTables.StepExecution)));
        statements.Add(DropTableSql(Qualify(BilrostTables.JobExecutionContext)));
        statements.Add(DropTableSql(Qualify(BilrostTables.JobExecutionParams)));
        statements.Add(DropTableSql(Qualify(BilrostTables.JobExecution)));
        statements.Add(DropTableSql(Qualify(BilrostTables.JobInstance)));

        if (DropSchemaStatement is not null)
        {
            statements.Add(DropSchemaStatement);
        }

        return statements;
    }
}