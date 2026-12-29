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
    string ISqlDialect.NextIdSql => NextIdSql(BatchTables.JobSequence);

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
        $"INSERT INTO {Qualify(BatchTables.JobInstance)} ({Col(BatchTables.JobInstanceId)}, {Col(BatchTables.Version)}, {Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)}) VALUES (@p0, 1, @p1, @p2)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobInstanceReturningSql => _insertJobInstanceReturningSql ??=
        $"INSERT INTO {Qualify(BatchTables.JobInstance)} ({Col(BatchTables.Version)}, {Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)}) VALUES (1, @p0, @p1)" + ReturningIdSql(BatchTables.JobInstanceId);

    /// <inheritdoc/>
    public string SelectJobInstanceSql => _selectJobInstanceSql ??=
        $"SELECT {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)} FROM {Qualify(BatchTables.JobInstance)} WHERE {Col(BatchTables.JobName)} = @p0 AND {Col(BatchTables.JobKey)} = @p1";

    /// <summary>Job instance lookup by primary key, used when loading an execution by id.</summary>
    public string SelectJobInstanceByIdSql => _selectJobInstanceByIdSql ??=
        $"SELECT {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)} FROM {Qualify(BatchTables.JobInstance)} WHERE {Col(BatchTables.JobInstanceId)} = @p0";

    /// <inheritdoc/>
    public string SelectJobExecutionSql => _selectJobExecutionSql ??= JobExecutionSelect + $" WHERE {Col(BatchTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobExecutionSql => _insertJobExecutionSql ??=
        $"INSERT INTO {Qualify(BatchTables.JobExecution)} ({Col(BatchTables.JobExecutionId)}, {Col(BatchTables.Version)}, {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.CreateTime)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.JobConfigurationLocation)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertJobExecutionReturningSql => _insertJobExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BatchTables.JobExecution)} ({Col(BatchTables.Version)}, {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.CreateTime)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.JobConfigurationLocation)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7)" + ReturningIdSql(BatchTables.JobExecutionId);

    /// <inheritdoc/>
    public string UpdateJobExecutionSql => _updateJobExecutionSql ??=
        $"UPDATE {Qualify(BatchTables.JobExecution)} SET {Col(BatchTables.Status)} = @p0, {Col(BatchTables.StartTime)} = @p1, {Col(BatchTables.EndTime)} = @p2, {Col(BatchTables.ExitCode)} = @p3, {Col(BatchTables.ExitMessage)} = @p4, {Col(BatchTables.JobConfigurationLocation)} = @p5, {Col(BatchTables.Version)} = {Col(BatchTables.Version)} + 1 WHERE {Col(BatchTables.JobExecutionId)} = @p6";

    /// <inheritdoc/>
    public string InsertJobExecutionParamsSql => _insertJobExecutionParamsSql ??=
        $"INSERT INTO {Qualify(BatchTables.JobExecutionParams)} ({Col(BatchTables.JobExecutionId)}, {Col(BatchTables.KeyName)}, {Col(BatchTables.TypeCode)}, {Col(BatchTables.Value)}, {Col(BatchTables.Identifying)}) VALUES (@p0, @p1, @p2, @p3, @p4)";

    /// <inheritdoc/>
    public string SelectJobExecutionParamsSql => _selectJobExecutionParamsSql ??=
        $"SELECT {Col(BatchTables.KeyName)}, {Col(BatchTables.TypeCode)}, {Col(BatchTables.Value)}, {Col(BatchTables.Identifying)} FROM {Qualify(BatchTables.JobExecutionParams)} WHERE {Col(BatchTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertJobContextSql => _insertJobContextSql ??=
        $"INSERT INTO {Qualify(BatchTables.JobExecutionContext)} ({Col(BatchTables.JobExecutionId)}, {Col(BatchTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateJobContextSql => _updateJobContextSql ??=
        $"UPDATE {Qualify(BatchTables.JobExecutionContext)} SET {Col(BatchTables.ShortContext)} = @p0 WHERE {Col(BatchTables.JobExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectJobContextSql => _selectJobContextSql ??=
        $"SELECT {Col(BatchTables.ShortContext)} FROM {Qualify(BatchTables.JobExecutionContext)} WHERE {Col(BatchTables.JobExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepExecutionSql => _insertStepExecutionSql ??=
        $"INSERT INTO {Qualify(BatchTables.StepExecution)} ({Col(BatchTables.StepExecutionId)}, {Col(BatchTables.Version)}, {Col(BatchTables.JobExecutionId)}, {Col(BatchTables.StepName)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.CommitCount)}, {Col(BatchTables.ReadCount)}, {Col(BatchTables.FilterCount)}, {Col(BatchTables.WriteCount)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.ReadSkipCount)}, {Col(BatchTables.WriteSkipCount)}, {Col(BatchTables.ProcessSkipCount)}, {Col(BatchTables.RollbackCount)}, {Col(BatchTables.LastUpdated)}) VALUES (@p0, 1, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15, @p16)";

    /// <summary>Insert without the id column, returning the generated id (autoincrement engines).</summary>
    public string InsertStepExecutionReturningSql => _insertStepExecutionReturningSql ??=
        $"INSERT INTO {Qualify(BatchTables.StepExecution)} ({Col(BatchTables.Version)}, {Col(BatchTables.JobExecutionId)}, {Col(BatchTables.StepName)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.CommitCount)}, {Col(BatchTables.ReadCount)}, {Col(BatchTables.FilterCount)}, {Col(BatchTables.WriteCount)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.ReadSkipCount)}, {Col(BatchTables.WriteSkipCount)}, {Col(BatchTables.ProcessSkipCount)}, {Col(BatchTables.RollbackCount)}, {Col(BatchTables.LastUpdated)}) VALUES (1, @p0, @p1, @p2, @p3, @p4, @p5, @p6, @p7, @p8, @p9, @p10, @p11, @p12, @p13, @p14, @p15)" + ReturningIdSql(BatchTables.StepExecutionId);

    /// <inheritdoc/>
    public string UpdateStepExecutionSql => _updateStepExecutionSql ??=
        $"UPDATE {Qualify(BatchTables.StepExecution)} SET {Col(BatchTables.Status)} = @p0, {Col(BatchTables.EndTime)} = @p1, {Col(BatchTables.CommitCount)} = @p2, {Col(BatchTables.ReadCount)} = @p3, {Col(BatchTables.FilterCount)} = @p4, {Col(BatchTables.WriteCount)} = @p5, {Col(BatchTables.ExitCode)} = @p6, {Col(BatchTables.ExitMessage)} = @p7, {Col(BatchTables.ReadSkipCount)} = @p8, {Col(BatchTables.WriteSkipCount)} = @p9, {Col(BatchTables.ProcessSkipCount)} = @p10, {Col(BatchTables.RollbackCount)} = @p11, {Col(BatchTables.LastUpdated)} = @p12, {Col(BatchTables.Version)} = {Col(BatchTables.Version)} + 1 WHERE {Col(BatchTables.StepExecutionId)} = @p13";

    /// <inheritdoc/>
    public string SelectStepExecutionsSql => _selectStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BatchTables.JobExecutionId)} = @p0 ORDER BY {Col(BatchTables.StepExecutionId)}";

    /// <summary>Single step execution by primary key.</summary>
    public string SelectStepExecutionByIdSql => _selectStepExecutionByIdSql ??=
        StepExecutionSelect + $" WHERE {Col(BatchTables.StepExecutionId)} = @p0";

    /// <inheritdoc/>
    public string InsertStepContextSql => _insertStepContextSql ??=
        $"INSERT INTO {Qualify(BatchTables.StepExecutionContext)} ({Col(BatchTables.StepExecutionId)}, {Col(BatchTables.ShortContext)}) VALUES (@p0, @p1)";

    /// <inheritdoc/>
    public string UpdateStepContextSql => _updateStepContextSql ??=
        $"UPDATE {Qualify(BatchTables.StepExecutionContext)} SET {Col(BatchTables.ShortContext)} = @p0 WHERE {Col(BatchTables.StepExecutionId)} = @p1";

    /// <inheritdoc/>
    public string SelectStepContextSql => _selectStepContextSql ??=
        $"SELECT {Col(BatchTables.ShortContext)} FROM {Qualify(BatchTables.StepExecutionContext)} WHERE {Col(BatchTables.StepExecutionId)} = @p0";

    /// <summary>Newest execution of an instance; drives restart and the job context lookup.</summary>
    public string SelectLatestJobExecutionForInstanceSql => _selectLatestJobExecutionForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BatchTables.JobInstanceId)} = @p0 ORDER BY {Col(BatchTables.JobExecutionId)} DESC" + LimitOneClause;

    /// <summary>Paginated job instance list for <c>IJobExplorer.GetJobInstances(jobName, offset, limit)</c>: @p0 name, @p1 limit, @p2 offset.</summary>
    public string SelectJobInstancesPageSql => _selectJobInstancesPageSql ??=
        $"SELECT {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)} FROM {Qualify(BatchTables.JobInstance)} WHERE {Col(BatchTables.JobName)} = @p0 ORDER BY {Col(BatchTables.JobInstanceId)}{PagingClause("@p1", "@p2")}";

    /// <summary>Number of instances of a job.</summary>
    public string SelectJobInstanceCountSql => _selectJobInstanceCountSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BatchTables.JobInstance)} WHERE {Col(BatchTables.JobName)} = @p0";

    /// <summary>All executions of an instance, newest first.</summary>
    public string SelectJobExecutionsForInstanceSql => _selectJobExecutionsForInstanceSql ??=
        JobExecutionSelect + $" WHERE {Col(BatchTables.JobInstanceId)} = @p0 ORDER BY {Col(BatchTables.JobExecutionId)} DESC";

    /// <summary>Last step execution of every job execution.</summary>
    public string SelectLastStepExecutionsSql => _selectLastStepExecutionsSql ??=
        StepExecutionSelect + $" WHERE {Col(BatchTables.StepExecutionId)} IN (SELECT MAX({Col(BatchTables.StepExecutionId)}) FROM {Qualify(BatchTables.StepExecution)} GROUP BY {Col(BatchTables.JobExecutionId)}) ORDER BY {Col(BatchTables.JobExecutionId)}";

    /// <summary>Prior execution of the same step on the same job instance: @p0 job instance,
    /// @p1 step name, @p2 id upper bound. A re-run with the same parameters creates a new job
    /// execution, so the lookup must cross executions, exactly like the in-memory repository.</summary>
    public string SelectLastStepExecutionBeforeSql => _selectLastStepExecutionBeforeSql ??=
        StepExecutionSelect + $" WHERE {Col(BatchTables.StepName)} = @p1 AND {Col(BatchTables.JobExecutionId)} IN (SELECT {Col(BatchTables.JobExecutionId)} FROM {Qualify(BatchTables.JobExecution)} WHERE {Col(BatchTables.JobInstanceId)} = @p0) AND {Col(BatchTables.StepExecutionId)} < @p2 ORDER BY {Col(BatchTables.StepExecutionId)} DESC" + LimitOneClause;

    /// <summary>True when the instance has an execution with the given status: @p0 instance, @p1 status.</summary>
    public string SelectJobCompleteSql => _selectJobCompleteSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BatchTables.JobExecution)} WHERE {Col(BatchTables.JobInstanceId)} = @p0 AND {Col(BatchTables.Status)} = @p1";

    /// <summary>True when the instance has a running execution: @p0 instance, @p1 status.</summary>
    public string SelectJobRunningSql => _selectJobRunningSql ??=
        $"SELECT COUNT(*) FROM {Qualify(BatchTables.JobExecution)} WHERE {Col(BatchTables.JobInstanceId)} = @p0 AND {Col(BatchTables.Status)} = @p1";

    /// <summary>Status of one step execution.</summary>
    public string SelectStepCompleteSql => _selectStepCompleteSql ??=
        $"SELECT {Col(BatchTables.Status)} FROM {Qualify(BatchTables.StepExecution)} WHERE {Col(BatchTables.StepExecutionId)} = @p0";

    /// <summary>Idempotent DDL: schema, then tables in dependency order, then sequences.</summary>
    public IReadOnlyList<string> CreateSchemaSql => _createSchemaSql ??= BuildCreateSchemaSql();

    /// <summary>Idempotent teardown: sequences, then tables in reverse dependency order, then schema.</summary>
    public IReadOnlyList<string> DropSchemaSql => _dropSchemaSql ??= BuildDropSchemaSql();

    private string Col(string name) => QuoteIdentifier(name);

    private string JobExecutionSelect =>
        $"SELECT {Col(BatchTables.JobExecutionId)}, {Col(BatchTables.Version)}, {Col(BatchTables.JobInstanceId)}, {Col(BatchTables.CreateTime)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.JobConfigurationLocation)} FROM {Qualify(BatchTables.JobExecution)}";

    private string StepExecutionSelect =>
        $"SELECT {Col(BatchTables.StepExecutionId)}, {Col(BatchTables.Version)}, {Col(BatchTables.JobExecutionId)}, {Col(BatchTables.StepName)}, {Col(BatchTables.StartTime)}, {Col(BatchTables.EndTime)}, {Col(BatchTables.Status)}, {Col(BatchTables.CommitCount)}, {Col(BatchTables.ReadCount)}, {Col(BatchTables.FilterCount)}, {Col(BatchTables.WriteCount)}, {Col(BatchTables.ExitCode)}, {Col(BatchTables.ExitMessage)}, {Col(BatchTables.ReadSkipCount)}, {Col(BatchTables.WriteSkipCount)}, {Col(BatchTables.ProcessSkipCount)}, {Col(BatchTables.RollbackCount)}, {Col(BatchTables.LastUpdated)} FROM {Qualify(BatchTables.StepExecution)}";

    private IReadOnlyList<string> BuildCreateSchemaSql()
    {
        var statements = new List<string>(12);
        if (CreateSchemaStatement is not null)
        {
            statements.Add(CreateSchemaStatement);
        }

        statements.Add(CreateTableSql(Qualify(BatchTables.JobInstance),
            $"{Col(BatchTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BatchTables.Version)} {BigIntType} NOT NULL, {Col(BatchTables.JobName)} {VarcharType(100)} NOT NULL, {Col(BatchTables.JobKey)} {VarcharType(256)} NOT NULL, PRIMARY KEY ({Col(BatchTables.JobInstanceId)}), UNIQUE ({Col(BatchTables.JobName)}, {Col(BatchTables.JobKey)})"));

        statements.Add(CreateTableSql(Qualify(BatchTables.JobExecution),
            $"{Col(BatchTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.Version)} {BigIntType} NOT NULL, {Col(BatchTables.JobInstanceId)} {BigIntType} NOT NULL, {Col(BatchTables.CreateTime)} {TimestampType} NOT NULL, {Col(BatchTables.StartTime)} {TimestampType}, {Col(BatchTables.EndTime)} {TimestampType}, {Col(BatchTables.Status)} {BigIntType} NOT NULL, {Col(BatchTables.ExitCode)} {VarcharType(25)}, {Col(BatchTables.ExitMessage)} {VarcharType(2500)}, {Col(BatchTables.JobConfigurationLocation)} {VarcharType(2500)}, PRIMARY KEY ({Col(BatchTables.JobExecutionId)}), FOREIGN KEY ({Col(BatchTables.JobInstanceId)}) REFERENCES {Qualify(BatchTables.JobInstance)} ({Col(BatchTables.JobInstanceId)})"));

        statements.Add(CreateTableSql(Qualify(BatchTables.JobExecutionParams),
            $"{Col(BatchTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.KeyName)} {VarcharType(100)} NOT NULL, {Col(BatchTables.TypeCode)} {VarcharType(6)} NOT NULL, {Col(BatchTables.Value)} {VarcharType(250)}, {Col(BatchTables.Identifying)} {CharType} NOT NULL, FOREIGN KEY ({Col(BatchTables.JobExecutionId)}) REFERENCES {Qualify(BatchTables.JobExecution)} ({Col(BatchTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BatchTables.JobExecutionContext),
            $"{Col(BatchTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BatchTables.JobExecutionId)}), FOREIGN KEY ({Col(BatchTables.JobExecutionId)}) REFERENCES {Qualify(BatchTables.JobExecution)} ({Col(BatchTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BatchTables.StepExecution),
            $"{Col(BatchTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.Version)} {BigIntType} NOT NULL, {Col(BatchTables.JobExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.StepName)} {VarcharType(100)} NOT NULL, {Col(BatchTables.StartTime)} {TimestampType}, {Col(BatchTables.EndTime)} {TimestampType}, {Col(BatchTables.Status)} {BigIntType} NOT NULL, {Col(BatchTables.CommitCount)} {BigIntType} NOT NULL, {Col(BatchTables.ReadCount)} {BigIntType} NOT NULL, {Col(BatchTables.FilterCount)} {BigIntType} NOT NULL, {Col(BatchTables.WriteCount)} {BigIntType} NOT NULL, {Col(BatchTables.ExitCode)} {VarcharType(25)}, {Col(BatchTables.ExitMessage)} {VarcharType(2500)}, {Col(BatchTables.ReadSkipCount)} {BigIntType} NOT NULL, {Col(BatchTables.WriteSkipCount)} {BigIntType} NOT NULL, {Col(BatchTables.ProcessSkipCount)} {BigIntType} NOT NULL, {Col(BatchTables.RollbackCount)} {BigIntType} NOT NULL, {Col(BatchTables.LastUpdated)} {TimestampType}, PRIMARY KEY ({Col(BatchTables.StepExecutionId)}), FOREIGN KEY ({Col(BatchTables.JobExecutionId)}) REFERENCES {Qualify(BatchTables.JobExecution)} ({Col(BatchTables.JobExecutionId)})"));

        statements.Add(CreateTableSql(Qualify(BatchTables.StepExecutionContext),
            $"{Col(BatchTables.StepExecutionId)} {BigIntType} NOT NULL, {Col(BatchTables.ShortContext)} {TextType}, PRIMARY KEY ({Col(BatchTables.StepExecutionId)}), FOREIGN KEY ({Col(BatchTables.StepExecutionId)}) REFERENCES {Qualify(BatchTables.StepExecution)} ({Col(BatchTables.StepExecutionId)})"));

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

        statements.Add(DropTableSql(Qualify(BatchTables.StepExecutionContext)));
        statements.Add(DropTableSql(Qualify(BatchTables.StepExecution)));
        statements.Add(DropTableSql(Qualify(BatchTables.JobExecutionContext)));
        statements.Add(DropTableSql(Qualify(BatchTables.JobExecutionParams)));
        statements.Add(DropTableSql(Qualify(BatchTables.JobExecution)));
        statements.Add(DropTableSql(Qualify(BatchTables.JobInstance)));

        if (DropSchemaStatement is not null)
        {
            statements.Add(DropSchemaStatement);
        }

        return statements;
    }
}