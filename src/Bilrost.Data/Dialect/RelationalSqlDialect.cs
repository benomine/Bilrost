namespace Bifrost.Data;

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
    protected abstract string TextType { get; }

    /// <summary>Column type for a bounded string of <paramref name="length"/> characters (VARCHAR(n)).</summary>
    protected abstract string VarcharType(int length);

    /// <summary>Column type for 64-bit integers and status counters (BIGINT, INT8, INTEGER).</summary>
    protected abstract string BigIntType { get; }

    /// <summary>Column type for a single-character flag, used by <c>IDENTIFYING</c> (CHAR(1)).</summary>
    protected abstract string CharType { get; }

    /// <summary>Column type for timestamps (DATETIME2, TIMESTAMP WITH TIME ZONE, TEXT for Sqlite).</summary>
    protected abstract string TimestampType { get; }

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
    string ISqlDialect.NextIdSql => NextIdSql(BifrostTables.JobSequence);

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
        $"INSERT INTO {Qualify(BifrostTables.JobInstance)} ({Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.Version)}, {Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)}) VALUES (@p0, 1, @p1, @p2)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobInstanceReturningSql => _insertJobInstanceReturningSql ??=
        $"INSERT INTO {Qualify(BifrostTables.JobInstance)} ({Col(BifrostTables.Version)}, {Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)}) VALUES (1, @p0, @p1)" + ReturningIdSql(BifrostTables.JobInstanceId);

    /// <inheritdoc/>
    public string SelectJobInstanceSql => _selectJobInstanceSql ??=
        $"SELECT {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)} FROM {Qualify(BifrostTables.JobInstance)} WHERE {Col(BifrostTables.JobName)} = @p0 AND {Col(BifrostTables.JobKey)} = @p1";

    /// <summary>Job instance lookup by primary key, used when loading an execution by id.</summary>
    public string SelectJobInstanceByIdSql => _selectJobInstanceByIdSql ??=
        $"SELECT {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)} FROM {Qualify(BifrostTables.JobInstance)} WHERE {Col(BifrostTables.JobInstanceId)} = @p0";

    /// <inheritdoc/>
    public string SelectJobExecutionSql => _selectJobExecutionSql ??= JobExecutionSelect + $" WHERE {Col(BifrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobExecutionSql => _insertJobExecutionSql ??=
        $"INSERT INTO {Qualify(BifrostTables.JobExecution)} ({Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.Version)}, {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.CreateTime)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.JobConfigurationLocation)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobExecutionReturningSql => _insertJobExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BifrostTables.JobExecution)} ({Col(BifrostTables.Version)}, {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.CreateTime)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.JobConfigurationLocation)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)" + ReturningIdSql(BifrostTables.JobExecutionId);

    /// <inheritdoc/>
    public string UpdateJobExecutionSql => _updateJobExecutionSql ??=
        $"UPDATE {Qualify(BifrostTables.JobExecution)} SET {Col(BifrostTables.Status)} = @p0, {Col(BifrostTables.StartTime)} = @p1, {Col(BifrostTables.EndTime)} = @p2, {Col(BifrostTables.ExitCode)} = @p3, {Col(BifrostTables.ExitMessage)} = @p4, {Col(BifrostTables.JobConfigurationLocation)} = @p5, {Col(BifrostTables.Version)} = {Col(BifrostTables.Version)} + 1 WHERE {Col(BifrostTables.JobExecutionId)} = @p6";

    /// <inheritdoc/>
    public string InsertJobExecutionParamsSql => _insertJobExecutionParamsSql ??=
        $"INSERT INTO {Qualify(BifrostTables.JobExecutionParams)} ({Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.KeyName)}, {Col(BifrostTables.TypeCode)}, {Col(BifrostTables.Value)}, {Col(BifrostTables.Identifying)}) VALUES (@p0, @p1, @p2, @p3, @p4)";

    /// <inheritdoc/>
    public string SelectJobExecutionParamsSql => _selectJobExecutionParamsSql ??=
        $"SELECT {Col(BifrostTables.KeyName)}, {Col(BifrostTables.TypeCode)}, {Col(BifrostTables.Value)}, {Col(BifrostTables.Identifying)} FROM {Qualify(BifrostTables.JobExecutionParams)} WHERE {Col(BifrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobContextSql => _insertJobContextSql ??=
        $"INSERT INTO {Qualify(BifrostTables.JobExecutionContext)} ({Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateJobContextSql => _updateJobContextSql ??=
        $"UPDATE {Qualify(BifrostTables.JobExecutionContext)} SET {Col(BifrostTables.ShortContext)} = @p0 WHERE {Col(BifrostTables.JobExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectJobContextSql => _selectJobContextSql ??=
        $"SELECT {Col(BifrostTables.ShortContext)} FROM {Qualify(BifrostTables.JobExecutionContext)} WHERE {Col(BifrostTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepExecutionSql => _insertStepExecutionSql ??=
        $"INSERT INTO {Qualify(BifrostTables.StepExecution)} ({Col(BifrostTables.StepExecutionId)}, {Col(BifrostTables.Version)}, {Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.StepName)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.CommitCount)}, {Col(BifrostTables.ReadCount)}, {Col(BifrostTables.FilterCount)}, {Col(BifrostTables.WriteCount)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.ReadSkipCount)}, {Col(BifrostTables.WriteSkipCount)}, {Col(BifrostTables.ProcessSkipCount)}, {Col(BifrostTables.RollbackCount)}, {Col(BifrostTables.LastUpdated)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15, @p16)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertStepExecutionReturningSql => _insertStepExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BifrostTables.StepExecution)} ({Col(BifrostTables.Version)}, {Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.StepName)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.CommitCount)}, {Col(BifrostTables.ReadCount)}, {Col(BifrostTables.FilterCount)}, {Col(BifrostTables.WriteCount)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.ReadSkipCount)}, {Col(BifrostTables.WriteSkipCount)}, {Col(BifrostTables.ProcessSkipCount)}, {Col(BifrostTables.RollbackCount)}, {Col(BifrostTables.LastUpdated)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15)" + ReturningIdSql(BifrostTables.StepExecutionId);

    /// <inheritdoc/>
    public string UpdateStepExecutionSql => _updateStepExecutionSql ??=
        $"UPDATE {Qualify(BifrostTables.StepExecution)} SET {Col(BifrostTables.Status)} = @p0, {Col(BifrostTables.EndTime)} = @p1, {Col(BifrostTables.CommitCount)} = @p2, {Col(BifrostTables.ReadCount)} = @p3, {Col(BifrostTables.FilterCount)} = @p4, {Col(BifrostTables.WriteCount)} = @p5, {Col(BifrostTables.ExitCode)} = @p6, {Col(BifrostTables.ExitMessage)} = @p7, {Col(BifrostTables.ReadSkipCount)} = @p8, {Col(BifrostTables.WriteSkipCount)} = @p9, {Col(BifrostTables.ProcessSkipCount)} = @p10, {Col(BifrostTables.RollbackCount)} = @p11, {Col(BifrostTables.LastUpdated)} = @p12, {Col(BifrostTables.Version)} = {Col(BifrostTables.Version)} + 1 WHERE {Col(BifrostTables.StepExecutionId)} = @p13";

    /// <inheritdoc/>
    public string SelectStepExecutionsSql => _selectStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BifrostTables.JobExecutionId)} = @p0 ORDER BY {Col(BifrostTables.StepExecutionId)}";

    /// <summary>Single step execution by primary key.</summary>
    public string SelectStepExecutionByIdSql => _selectStepExecutionByIdSql ??=
        StepExecutionSelect + $" WHERE {Col(BifrostTables.StepExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepContextSql => _insertStepContextSql ??=
        $"INSERT INTO {Qualify(BifrostTables.StepExecutionContext)} ({Col(BifrostTables.StepExecutionId)}, {Col(BifrostTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateStepContextSql => _updateStepContextSql ??=
        $"UPDATE {Qualify(BifrostTables.StepExecutionContext)} SET {Col(BifrostTables.ShortContext)} = @p0 WHERE {Col(BifrostTables.StepExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectStepContextSql => _selectStepContextSql ??=
        $"SELECT {Col(BifrostTables.ShortContext)} FROM {Qualify(BifrostTables.StepExecutionContext)} WHERE {Col(BifrostTables.StepExecutionId)} = @p0";

    /// <summary>Newest execution of an instance; drives restart and the job context lookup.</summary>
    public string SelectLatestJobExecutionForInstanceSql => _selectLatestJobExecutionForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BifrostTables.JobInstanceId)} = @p0 ORDER BY {Col(BifrostTables.JobExecutionId)} DESC" + LimitOneClause;

    /// <summary>Paginated job instance list for <c>IJobExplorer.GetJobInstances(jobName, offset, limit)</c>: @p0 name, @p1 limit, @p2 offset.</summary>
    public string SelectJobInstancesPageSql => _selectJobInstancesPageSql ??=
        $"SELECT {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)} FROM {Qualify(BifrostTables.JobInstance)} WHERE {Col(BifrostTables.JobName)} = @p0 ORDER BY {Col(BifrostTables.JobInstanceId)} DESC{PagingClause("@p1", "@p2")}";

    /// <summary>Number of instances of a job.</summary>
    public string SelectJobInstanceCountSql => _selectJobInstanceCountSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BifrostTables.JobInstance)} WHERE {Col(BifrostTables.JobName)} = @p0";

    /// <summary>All executions of an instance, newest first.</summary>
    public string SelectJobExecutionsForInstanceSql => _selectJobExecutionsForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BifrostTables.JobInstanceId)} = @p0 ORDER BY {Col(BifrostTables.JobExecutionId)} DESC";

    /// <summary>Last step execution of every job execution.</summary>
    public string SelectLastStepExecutionsSql => _selectLastStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BifrostTables.StepExecutionId)} IN (SELECT MAX({Col(BifrostTables.StepExecutionId)}) FROM {Qualify(BifrostTables.StepExecution)} GROUP BY {Col(BifrostTables.JobExecutionId)}) ORDER BY {Col(BifrostTables.JobExecutionId)}";

    /// <summary>Prior execution of the same step on the same job instance: @p0 job instance,
    /// @p1 step name, @p2 id upper bound. A re-run with the same parameters creates a new job
    /// execution, so the lookup must cross executions, exactly like the in-memory repository.</summary>
    public string SelectLastStepExecutionBeforeSql => _selectLastStepExecutionBeforeSql ??=
        StepExecutionSelect + $" WHERE {Col(BifrostTables.StepName)} = @p1 AND {Col(BifrostTables.JobExecutionId)} IN (SELECT {Col(BifrostTables.JobExecutionId)} FROM {Qualify(BifrostTables.JobExecution)} WHERE {Col(BifrostTables.JobInstanceId)} = @p0) AND {Col(BifrostTables.StepExecutionId)} < @p2 ORDER BY {Col(BifrostTables.StepExecutionId)} DESC" + LimitOneClause;

    /// <summary>True when the instance has an execution with the given status: @p0 instance, @p1 status.</summary>
    public string SelectJobCompleteSql => _selectJobCompleteSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BifrostTables.JobExecution)} WHERE {Col(BifrostTables.JobInstanceId)} = @p0 AND {Col(BifrostTables.Status)} = @p1";

    /// <summary>True when the instance has a running execution: @p0 instance, @p1 status.</summary>
    public string SelectJobRunningSql => _selectJobRunningSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BifrostTables.JobExecution)} WHERE {Col(BifrostTables.JobInstanceId)} = @p0 AND {Col(BifrostTables.Status)} = @p1";

    /// <summary>Status of one step execution.</summary>
    public string SelectStepCompleteSql => _selectStepCompleteSql ??=
        $"SELECT {Col(BifrostTables.Status)} FROM {Qualify(BifrostTables.StepExecution)} WHERE {Col(BifrostTables.StepExecutionId)} = @p0";

    /// <summary>Idempotent DDL: schema, then tables in dependency order, then sequences.</summary>
    public IReadOnlyList<string> CreateSchemaSql => _createSchemaSql ??= BuildCreateSchemaSql();

    /// <summary>Idempotent teardown: sequences, then tables in reverse dependency order, then schema.</summary>
    public IReadOnlyList<string> DropSchemaSql => _dropSchemaSql ??= BuildDropSchemaSql();

    private string Col(string name) => QuoteIdentifier(name);

    private string JobExecutionSelect =>
        $"SELECT {Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.Version)}, {Col(BifrostTables.JobInstanceId)}, {Col(BifrostTables.CreateTime)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.JobConfigurationLocation)} FROM {Qualify(BifrostTables.JobExecution)}";

    private string StepExecutionSelect =>
        $"SELECT {Col(BifrostTables.StepExecutionId)}, {Col(BifrostTables.Version)}, {Col(BifrostTables.JobExecutionId)}, {Col(BifrostTables.StepName)}, {Col(BifrostTables.StartTime)}, {Col(BifrostTables.EndTime)}, {Col(BifrostTables.Status)}, {Col(BifrostTables.CommitCount)}, {Col(BifrostTables.ReadCount)}, {Col(BifrostTables.FilterCount)}, {Col(BifrostTables.WriteCount)}, {Col(BifrostTables.ExitCode)}, {Col(BifrostTables.ExitMessage)}, {Col(BifrostTables.ReadSkipCount)}, {Col(BifrostTables.WriteSkipCount)}, {Col(BifrostTables.ProcessSkipCount)}, {Col(BifrostTables.RollbackCount)}, {Col(BifrostTables.LastUpdated)} FROM {Qualify(BifrostTables.StepExecution)}";

    private IReadOnlyList<string> BuildCreateSchemaSql()
    {
        var statements = new List<string>(12);
        if (CreateSchemaStatement is not null)
        {
            statements.Add(CreateSchemaStatement);
        }

        statements.Add(CreateTableSql(Qualify(BifrostTables.JobInstance),
            $"{Col(BifrostTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BifrostTables.Version)} {BigIntType} NOT NULL, {Col(BifrostTables.JobName)} {VarcharType(100)} NOT NULL, {Col(BifrostTables.JobKey)} {VarcharType(256)} NOT NULL, PRIMARY KEY ({Col(BifrostTables.JobInstanceId)}), UNIQUE ({Col(BifrostTables.JobName)}, {Col(BifrostTables.JobKey)})"));

        statements.Add(CreateTableSql(Qualify(BifrostTables.JobExecution),
            $"{Col(BifrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.Version)} {BigIntType} NOT NULL, {Col(BifrostTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BifrostTables.CreateTime)} {TimestampType} NOT NULL, {Col(BifrostTables.StartTime)} {TimestampType}, {Col(BifrostTables.EndTime)} {TimestampType}, {Col(BifrostTables.Status)} {BigIntType} NOT NULL, {Col(BifrostTables.ExitCode)} {VarcharType(25)}, {Col(BifrostTables.ExitMessage)} {VarcharType(2500)}, {Col(BifrostTables.JobConfigurationLocation)} {VarcharType(2500)}, PRIMARY KEY ({Col(BifrostTables.JobExecutionId)}), FOREIGN KEY ({Col(BifrostTables.JobInstanceId)}) REFERENCES {Qualify(BifrostTables.JobInstance)} ({Col(BifrostTables.JobInstanceId)})"));

        statements.Add(CreateTableSql(Qualify(BifrostTables.JobExecutionParams),
            $"{Col(BifrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.KeyName)} {VarcharType(100)} NOT NULL, {Col(BifrostTables.TypeCode)} {VarcharType(6)} NOT NULL, {Col(BifrostTables.Value)} {VarcharType(250)}, {Col(BifrostTables.Identifying)} {CharType} NOT NULL, FOREIGN KEY ({Col(BifrostTables.JobExecutionId)}) REFERENCES {Qualify(BifrostTables.JobExecution)} ({Col(BifrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BifrostTables.JobExecutionContext),
            $"{Col(BifrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BifrostTables.JobExecutionId)}), FOREIGN KEY ({Col(BifrostTables.JobExecutionId)}) REFERENCES {Qualify(BifrostTables.JobExecution)} ({Col(BifrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BifrostTables.StepExecution),
            $"{Col(BifrostTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.Version)} {BigIntType} NOT NULL, {Col(BifrostTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.StepName)} {VarcharType(100)} NOT NULL, {Col(BifrostTables.StartTime)} {TimestampType}, {Col(BifrostTables.EndTime)} {TimestampType}, {Col(BifrostTables.Status)} {BigIntType} NOT NULL, {Col(BifrostTables.CommitCount)} {BigIntType} NOT NULL, {Col(BifrostTables.ReadCount)} {BigIntType} NOT NULL, {Col(BifrostTables.FilterCount)} {BigIntType} NOT NULL, {Col(BifrostTables.WriteCount)} {BigIntType} NOT NULL, {Col(BifrostTables.ExitCode)} {VarcharType(25)}, {Col(BifrostTables.ExitMessage)} {VarcharType(2500)}, {Col(BifrostTables.ReadSkipCount)} {BigIntType} NOT NULL, {Col(BifrostTables.WriteSkipCount)} {BigIntType} NOT NULL, {Col(BifrostTables.ProcessSkipCount)} {BigIntType} NOT NULL, {Col(BifrostTables.RollbackCount)} {BigIntType} NOT NULL, {Col(BifrostTables.LastUpdated)} {TimestampType}, PRIMARY KEY ({Col(BifrostTables.StepExecutionId)}), FOREIGN KEY ({Col(BifrostTables.JobExecutionId)}) REFERENCES {Qualify(BifrostTables.JobExecution)} ({Col(BifrostTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BifrostTables.StepExecutionContext),
            $"{Col(BifrostTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BifrostTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BifrostTables.StepExecutionId)}), FOREIGN KEY ({Col(BifrostTables.StepExecutionId)}) REFERENCES {Qualify(BifrostTables.StepExecution)} ({Col(BifrostTables.StepExecutionId)})"));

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

        statements.Add(DropTableSql(Qualify(BifrostTables.StepExecutionContext)));
        statements.Add(DropTableSql(Qualify(BifrostTables.StepExecution)));
        statements.Add(DropTableSql(Qualify(BifrostTables.JobExecutionContext)));
        statements.Add(DropTableSql(Qualify(BifrostTables.JobExecutionParams)));
        statements.Add(DropTableSql(Qualify(BifrostTables.JobExecution)));
        statements.Add(DropTableSql(Qualify(BifrostTables.JobInstance)));

        if (DropSchemaStatement is not null)
        {
            statements.Add(DropSchemaStatement);
        }

        return statements;
    }
}