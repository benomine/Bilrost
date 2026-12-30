using System.Buffers;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace Bifrost.Data;

/// <summary>
/// Dialect-neutral relational job repository: the write side (<see cref="IJobRepository"/>) and the
/// read side (<see cref="IJobExplorer"/>) of the batch metadata, built only on
/// <see cref="System.Data.Common"/>. Every statement is cached once from the dialect; parameter slots
/// are reused across calls, so a chunk commit costs one prepared statement, not a SQL build.
/// </summary>
public sealed class RelationalJobRepository : IJobRepository, IJobExplorer
{
    private const string FailureKey = "batch.failure.exceptions";

    // Statement keys.
    private const string InsertInstance = nameof(InsertInstance);
    private const string InsertInstanceReturning = nameof(InsertInstanceReturning);
    private const string SelectInstance = nameof(SelectInstance);
    private const string SelectInstanceById = nameof(SelectInstanceById);
    private const string SelectJobExecution = nameof(SelectJobExecution);
    private const string InsertJobExecution = nameof(InsertJobExecution);
    private const string InsertJobExecutionReturning = nameof(InsertJobExecutionReturning);
    private const string UpdateJobExecution = nameof(UpdateJobExecution);
    private const string InsertJobParams = nameof(InsertJobParams);
    private const string SelectJobParams = nameof(SelectJobParams);
    private const string InsertJobContext = nameof(InsertJobContext);
    private const string UpdateJobContext = nameof(UpdateJobContext);
    private const string SelectJobContext = nameof(SelectJobContext);
    private const string InsertStepExecution = nameof(InsertStepExecution);
    private const string InsertStepExecutionReturning = nameof(InsertStepExecutionReturning);
    private const string UpdateStepExecution = nameof(UpdateStepExecution);
    private const string SelectStepExecutions = nameof(SelectStepExecutions);
    private const string SelectStepExecutionById = nameof(SelectStepExecutionById);
    private const string InsertStepContext = nameof(InsertStepContext);
    private const string UpdateStepContext = nameof(UpdateStepContext);
    private const string SelectStepContext = nameof(SelectStepContext);
    private const string SelectLatestJobExecution = nameof(SelectLatestJobExecution);
    private const string SelectJobInstancesPage = nameof(SelectJobInstancesPage);
    private const string SelectJobInstanceCount = nameof(SelectJobInstanceCount);
    private const string SelectJobExecutionsForInstance = nameof(SelectJobExecutionsForInstance);
    private const string SelectLastStepExecutions = nameof(SelectLastStepExecutions);
    private const string SelectLastStepExecutionBefore = nameof(SelectLastStepExecutionBefore);
    private const string SelectJobComplete = nameof(SelectJobComplete);
    private const string SelectJobRunning = nameof(SelectJobRunning);
    private const string SelectStepStatus = nameof(SelectStepStatus);

    private readonly IConnectionFactory _factory;
    private readonly RelationalSqlDialect _dialect;
    private readonly IExecutionContextSerializer _serializer;
    private readonly RelationalJobRepositoryOptions _options;
    private readonly Dictionary<string, string> _sql;
    private readonly Dictionary<string, Slot> _slots;
    private readonly Dictionary<string, (string Table, string Operation)> _statementInfo;
    private readonly string _jobSequenceSql;
    private readonly string _stepSequenceSql;
    private readonly bool _useSequences;
    private readonly PooledBufferWriter _writer = new();
    private readonly Dictionary<long, int> _lastContextBytes = new();
    private readonly int _maxContextBytes;

    /// <summary>Creates a repository over a connection factory and a dialect.
    /// The dialect must be a <see cref="RelationalSqlDialect"/>, which supplies every statement.</summary>
    public RelationalJobRepository(
        IConnectionFactory factory,
        ISqlDialect dialect,
        IExecutionContextSerializer serializer,
        RelationalJobRepositoryOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(serializer);
        if (dialect is not RelationalSqlDialect relational)
        {
            throw new ArgumentException("The job repository requires a RelationalSqlDialect (shared SQL source).", nameof(dialect));
        }

        _factory = factory;
        _dialect = relational;
        _serializer = serializer;
        _options = options ?? new RelationalJobRepositoryOptions();
        _maxContextBytes = Math.Min(_options.MaxContextBytes, _dialect.MaxContextBytes);
        _useSequences = _dialect.IdentityStrategy == IdentityStrategy.Sequence;
        _jobSequenceSql = relational.NextIdSql(BifrostTables.JobSequence);
        _stepSequenceSql = relational.NextIdSql(BifrostTables.StepSequence);

        _sql = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [InsertInstance] = relational.InsertJobInstanceSql,
            [InsertInstanceReturning] = relational.InsertJobInstanceReturningSql,
            [SelectInstance] = relational.SelectJobInstanceSql,
            [SelectInstanceById] = relational.SelectJobInstanceByIdSql,
            [SelectJobExecution] = relational.SelectJobExecutionSql,
            [InsertJobExecution] = relational.InsertJobExecutionSql,
            [InsertJobExecutionReturning] = relational.InsertJobExecutionReturningSql,
            [UpdateJobExecution] = relational.UpdateJobExecutionSql,
            [InsertJobParams] = relational.InsertJobExecutionParamsSql,
            [SelectJobParams] = relational.SelectJobExecutionParamsSql,
            [InsertJobContext] = relational.InsertJobContextSql,
            [UpdateJobContext] = relational.UpdateJobContextSql,
            [SelectJobContext] = relational.SelectJobContextSql,
            [InsertStepExecution] = relational.InsertStepExecutionSql,
            [InsertStepExecutionReturning] = relational.InsertStepExecutionReturningSql,
            [UpdateStepExecution] = relational.UpdateStepExecutionSql,
            [SelectStepExecutions] = relational.SelectStepExecutionsSql,
            [SelectStepExecutionById] = relational.SelectStepExecutionByIdSql,
            [InsertStepContext] = relational.InsertStepContextSql,
            [UpdateStepContext] = relational.UpdateStepContextSql,
            [SelectStepContext] = relational.SelectStepContextSql,
            [SelectLatestJobExecution] = relational.SelectLatestJobExecutionForInstanceSql,
            [SelectJobInstancesPage] = relational.SelectJobInstancesPageSql,
            [SelectJobInstanceCount] = relational.SelectJobInstanceCountSql,
            [SelectJobExecutionsForInstance] = relational.SelectJobExecutionsForInstanceSql,
            [SelectLastStepExecutions] = relational.SelectLastStepExecutionsSql,
            [SelectLastStepExecutionBefore] = relational.SelectLastStepExecutionBeforeSql,
            [SelectJobComplete] = relational.SelectJobCompleteSql,
            [SelectJobRunning] = relational.SelectJobRunningSql,
            [SelectStepStatus] = relational.SelectStepCompleteSql,
        };

        _slots = new Dictionary<string, Slot>(StringComparer.Ordinal);

        // Statement key -> (table, operation) for the bifrost.db.execute activity and metrics.
        _statementInfo = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            [InsertInstance] = (BifrostTables.JobInstance, "insert"),
            [InsertInstanceReturning] = (BifrostTables.JobInstance, "insert"),
            [SelectInstance] = (BifrostTables.JobInstance, "read"),
            [SelectInstanceById] = (BifrostTables.JobInstance, "read"),
            [SelectJobInstancesPage] = (BifrostTables.JobInstance, "read"),
            [SelectJobInstanceCount] = (BifrostTables.JobInstance, "read"),
            [SelectJobExecution] = (BifrostTables.JobExecution, "read"),
            [InsertJobExecution] = (BifrostTables.JobExecution, "insert"),
            [InsertJobExecutionReturning] = (BifrostTables.JobExecution, "insert"),
            [UpdateJobExecution] = (BifrostTables.JobExecution, "update"),
            [SelectLatestJobExecution] = (BifrostTables.JobExecution, "read"),
            [SelectJobExecutionsForInstance] = (BifrostTables.JobExecution, "read"),
            [SelectLastStepExecutionBefore] = (BifrostTables.StepExecution, "read"),
            [SelectJobComplete] = (BifrostTables.JobExecution, "read"),
            [SelectJobRunning] = (BifrostTables.JobExecution, "read"),
            [InsertJobParams] = (BifrostTables.JobExecutionParams, "insert"),
            [SelectJobParams] = (BifrostTables.JobExecutionParams, "read"),
            [InsertJobContext] = (BifrostTables.JobExecutionContext, "insert"),
            [UpdateJobContext] = (BifrostTables.JobExecutionContext, "update"),
            [SelectJobContext] = (BifrostTables.JobExecutionContext, "read"),
            [InsertStepExecution] = (BifrostTables.StepExecution, "insert"),
            [InsertStepExecutionReturning] = (BifrostTables.StepExecution, "insert"),
            [UpdateStepExecution] = (BifrostTables.StepExecution, "update"),
            [SelectStepExecutions] = (BifrostTables.StepExecution, "read"),
            [SelectStepExecutionById] = (BifrostTables.StepExecution, "read"),
            [SelectLastStepExecutions] = (BifrostTables.StepExecution, "read"),
            [SelectStepStatus] = (BifrostTables.StepExecution, "read"),
            [InsertStepContext] = (BifrostTables.StepExecutionContext, "insert"),
            [UpdateStepContext] = (BifrostTables.StepExecutionContext, "update"),
            [SelectStepContext] = (BifrostTables.StepExecutionContext, "read"),
        };
    }

    /// <inheritdoc/>
    public JobExecution CreateJobExecution(string jobName, JobParameters jobParameters, bool isRestart)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);

        var connection = OpenConnection();
        try
        {
            var key = jobParameters.Signature();
            var instance = FindInstance(connection, jobName, key);
            if (instance is null)
            {
                var instanceId = _useSequences
                    ? Scalar(connection, _jobSequenceSql, BifrostTables.JobSequence, "next")
                    : InsertReturningId(connection, InsertInstanceReturning, (slot, state) =>
                    {
                        SetString(slot.Parameters[0], state.jobName);
                        SetString(slot.Parameters[1], state.key);
                    }, (jobName, key));
                instance = new JobInstance(instanceId, jobName, key) { JobParameters = jobParameters };
                if (_useSequences)
                {
                    var slot = GetSlot(InsertInstance, connection);
                    SetLong(slot.Parameters[0], instanceId);
                    SetString(slot.Parameters[1], jobName);
                    SetString(slot.Parameters[2], key);
                    Execute(slot, InsertInstance);
                }
            }
            else
            {
                instance = instance with { JobParameters = jobParameters };
            }

            var executionId = _useSequences
                ? Scalar(connection, _jobSequenceSql, BifrostTables.JobSequence, "next")
                : InsertReturningId(connection, InsertJobExecutionReturning, (slot, state) =>
                {
                    SetLong(slot.Parameters[0], state.instanceId);
                    SetOffset(slot.Parameters[1], state.created);
                    SetOffset(slot.Parameters[2], null);
                    SetOffset(slot.Parameters[3], null);
                    SetLong(slot.Parameters[4], (long)JobStatus.Running);
                    SetString(slot.Parameters[5], ExitStatus.Running.Code);
                    SetString(slot.Parameters[6], string.Empty);
                    SetString(slot.Parameters[7], null);
                }, (instanceId: instance.Id, created: DateTimeOffset.UtcNow));

            if (_useSequences)
            {
                var slot = GetSlot(InsertJobExecution, connection);
                SetLong(slot.Parameters[0], executionId);
                SetLong(slot.Parameters[1], instance.Id);
                SetOffset(slot.Parameters[2], DateTimeOffset.UtcNow);
                SetOffset(slot.Parameters[3], null);
                SetOffset(slot.Parameters[4], null);
                SetLong(slot.Parameters[5], (long)JobStatus.Running);
                SetString(slot.Parameters[6], ExitStatus.Running.Code);
                SetString(slot.Parameters[7], string.Empty);
                SetString(slot.Parameters[8], null);
                Execute(slot, InsertJobExecution);
            }

            var execution = new JobExecution(executionId, instance);
            execution.CreateTime = DateTimeOffset.UtcNow;

            InsertJobParameters(connection, executionId, jobParameters);

            var contextSlot = GetSlot(InsertJobContext, connection);
            SetLong(contextSlot.Parameters[0], executionId);
            SetContext(contextSlot.Parameters[1], execution.ExecutionContext);
            Execute(contextSlot, InsertJobContext);
            execution.ExecutionContext.Id = executionId;

            return execution;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public StepExecution CreateStepExecution(JobExecution jobExecution, StepConfiguration configuration, bool isRestart)
    {
        ArgumentNullException.ThrowIfNull(jobExecution);
        ArgumentNullException.ThrowIfNull(configuration);

        var connection = OpenConnection();
        try
        {
            var step = jobExecution.CreateStepExecution(configuration);
            var started = DateTimeOffset.UtcNow;
            var id = _useSequences
                ? Scalar(connection, _stepSequenceSql, BifrostTables.StepSequence, "next")
                : InsertReturningId(connection, InsertStepExecutionReturning, (slot, state) =>
                {
                    SetLong(slot.Parameters[0], state.jobExecutionId);
                    SetString(slot.Parameters[1], state.stepName);
                    SetOffset(slot.Parameters[2], state.started);
                    SetOffset(slot.Parameters[3], null);
                    SetLong(slot.Parameters[4], (long)StepStatus.Running);
                    SetInt(slot.Parameters[5], 0);
                    SetInt(slot.Parameters[6], 0);
                    SetInt(slot.Parameters[7], 0);
                    SetInt(slot.Parameters[8], 0);
                    SetString(slot.Parameters[9], ExitStatus.Running.Code);
                    SetString(slot.Parameters[10], string.Empty);
                    SetInt(slot.Parameters[11], 0);
                    SetInt(slot.Parameters[12], 0);
                    SetInt(slot.Parameters[13], 0);
                    SetInt(slot.Parameters[14], 0);
                    SetOffset(slot.Parameters[15], state.started);
                }, (jobExecutionId: jobExecution.Id, stepName: configuration.StepName, started: started));

            if (_useSequences)
            {
                var slot = GetSlot(InsertStepExecution, connection);
                SetLong(slot.Parameters[0], id);
                SetLong(slot.Parameters[1], jobExecution.Id);
                SetString(slot.Parameters[2], configuration.StepName);
                SetOffset(slot.Parameters[3], started);
                SetOffset(slot.Parameters[4], null);
                SetLong(slot.Parameters[5], (long)StepStatus.Running);
                SetInt(slot.Parameters[6], 0);
                SetInt(slot.Parameters[7], 0);
                SetInt(slot.Parameters[8], 0);
                SetInt(slot.Parameters[9], 0);
                SetString(slot.Parameters[10], ExitStatus.Running.Code);
                SetString(slot.Parameters[11], string.Empty);
                SetInt(slot.Parameters[12], 0);
                SetInt(slot.Parameters[13], 0);
                SetInt(slot.Parameters[14], 0);
                SetInt(slot.Parameters[15], 0);
                SetOffset(slot.Parameters[16], started);
                Execute(slot, InsertStepExecution);
            }

            step.Id = id;
            step.StartTime = started;
            step.LastUpdated = started;

            var contextSlot = GetSlot(InsertStepContext, connection);
            SetLong(contextSlot.Parameters[0], id);
            SetContext(contextSlot.Parameters[1], step.ExecutionContext);
            Execute(contextSlot, InsertStepContext);
            step.ExecutionContext.Id = id;
            _lastContextBytes[id] = PayloadBytes(step.ExecutionContext);

            return step;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Update(JobExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(UpdateJobExecution, connection);
            SetLong(slot.Parameters[0], (long)execution.Status);
            SetOffset(slot.Parameters[1], execution.StartTime);
            SetOffset(slot.Parameters[2], execution.EndTime);
            SetString(slot.Parameters[3], execution.ExitStatus.Code);
            SetString(slot.Parameters[4], execution.ExitStatus.Description);
            SetString(slot.Parameters[5], execution.JobConfigurationLocation);
            SetLong(slot.Parameters[6], execution.Id);
            Execute(slot, UpdateJobExecution);

            FlushJobContext(connection, execution);
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public void Update(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(UpdateStepExecution, connection);
            SetLong(slot.Parameters[0], (long)execution.Status);
            SetOffset(slot.Parameters[1], execution.EndTime);
            SetInt(slot.Parameters[2], execution.CommitCount);
            SetInt(slot.Parameters[3], execution.ReadCount);
            SetInt(slot.Parameters[4], execution.FilterCount);
            SetInt(slot.Parameters[5], execution.WriteCount);
            SetString(slot.Parameters[6], execution.ExitStatus.Code);
            SetString(slot.Parameters[7], execution.ExitStatus.Description);
            SetInt(slot.Parameters[8], execution.ReadSkipCount);
            SetInt(slot.Parameters[9], execution.WriteSkipCount);
            SetInt(slot.Parameters[10], execution.ProcessSkipCount);
            SetInt(slot.Parameters[11], execution.RollbackCount);
            SetOffset(slot.Parameters[12], execution.LastUpdated ?? DateTimeOffset.UtcNow);
            SetLong(slot.Parameters[13], execution.Id);
            Execute(slot, UpdateStepExecution);

            var bytes = PayloadBytes(execution.ExecutionContext);
            if (_options.AutoFlushOnStepUpdate || !_lastContextBytes.TryGetValue(execution.Id, out var last) || last != bytes)
            {
                var contextSlot = GetSlot(UpdateStepContext, connection);
                SetContext(contextSlot.Parameters[0], execution.ExecutionContext);
                SetLong(contextSlot.Parameters[1], execution.Id);
                if (Execute(contextSlot, UpdateStepContext) == 0)
                {
                    var insertSlot = GetSlot(InsertStepContext, connection);
                    SetLong(insertSlot.Parameters[0], execution.Id);
                    SetContext(insertSlot.Parameters[1], execution.ExecutionContext);
                    Execute(insertSlot, InsertStepContext);
                }

                _lastContextBytes[execution.Id] = bytes;
            }
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public ExecutionContext GetJobExecutionContext(string jobName, JobParameters jobParameters)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);

        var connection = OpenConnection();
        try
        {
            var instance = FindInstance(connection, jobName, jobParameters.Signature());
            if (instance is null)
            {
                return new ExecutionContext();
            }

            var slot = GetSlot(SelectLatestJobExecution, connection);
            SetLong(slot.Parameters[0], instance.Id);
            using (var reader = slot.Command.ExecuteReader())
            {
                if (!reader.Read())
                {
                    return new ExecutionContext();
                }

                var executionId = reader.GetInt64(0);
                return ReadJobContext(executionId);
            }
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public ExecutionContext GetStepExecutionContext(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        var connection = OpenConnection();
        try
        {
            return ReadStepContext(execution.Id);
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public bool IsJobComplete(JobInstance instance, JobParameters jobParameters)
        => StatusCount(SelectJobComplete, instance, (long)JobStatus.Completed);

    /// <inheritdoc/>
    public bool IsJobRunning(JobInstance instance, JobParameters jobParameters)
        => StatusCount(SelectJobRunning, instance, (long)JobStatus.Running);

    /// <inheritdoc/>
    public bool IsStepComplete(StepExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectStepStatus, connection);
            SetLong(slot.Parameters[0], execution.Id);
            var status = (StepStatus)ScalarSlot(slot, SelectStepStatus);
            return status is StepStatus.Completed or StepStatus.Skipped;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public JobInstance? GetJobInstance(string jobName, JobParameters jobParameters)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        ArgumentNullException.ThrowIfNull(jobParameters);
        var connection = OpenConnection();
        try
        {
            return FindInstance(connection, jobName, jobParameters.Signature());
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public StepExecution? GetLastStepExecution(StepExecution current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var connection = OpenConnection();
        try
        {
            var scope = Start(SelectLastStepExecutionBefore);
            var slot = GetSlot(SelectLastStepExecutionBefore, connection);
            SetLong(slot.Parameters[0], current.JobExecution.JobInstance.Id);
            SetString(slot.Parameters[1], current.StepName);
            SetLong(slot.Parameters[2], current.Id);
            using var reader = slot.Command.ExecuteReader();
            if (!reader.Read())
            {
                scope.Complete(0);
                return null;
            }

            var step = ReadStepExecution(reader, current.JobExecution);
            scope.Complete(1);
            return step;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public JobExecution? GetJobExecution(long id)
    {
        var connection = OpenConnection();
        try
        {
            var scope = Start(SelectJobExecution);
            var slot = GetSlot(SelectJobExecution, connection);
            SetLong(slot.Parameters[0], id);
            using var reader = slot.Command.ExecuteReader();
            if (!reader.Read())
            {
                scope.Complete(0);
                return null;
            }

            var execution = ReadJobExecution(reader);
            scope.Complete(1);
            return execution;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<JobInstance> GetJobInstances(string jobName, int offset, int limit)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        var connection = OpenConnection();
        try
        {
            var scope = Start(SelectJobInstancesPage);
            var slot = GetSlot(SelectJobInstancesPage, connection);
            SetString(slot.Parameters[0], jobName);
            SetInt(slot.Parameters[1], limit);
            SetInt(slot.Parameters[2], offset);
            var instances = new List<JobInstance>();
            using var reader = slot.Command.ExecuteReader();
            while (reader.Read())
            {
                instances.Add(new JobInstance(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            }

            scope.Complete(instances.Count);
            return instances;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<JobExecution> GetJobExecutionsForJob(JobInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var connection = OpenConnection();
        try
        {
            var scope = Start(SelectJobExecutionsForInstance);
            var slot = GetSlot(SelectJobExecutionsForInstance, connection);
            SetLong(slot.Parameters[0], instance.Id);
            var executions = new List<JobExecution>();
            using var reader = slot.Command.ExecuteReader();
            while (reader.Read())
            {
                var executionId = reader.GetInt64(0);
                var parameters = ReadJobParameters(executionId);
                var execution = new JobExecution(executionId, instance with { JobParameters = parameters })
                {
                    CreateTime = GetTimestamp(reader, 3),
                    StartTime = GetTimestamp(reader, 4),
                    EndTime = GetTimestamp(reader, 5),
                    Status = (JobStatus)GetInt(reader, 6),
                    ExitStatus = new ExitStatus(NonEmpty(GetString(reader, 7)), GetString(reader, 8)),
                    JobConfigurationLocation = GetNullableString(reader, 9)
                };
                LoadInto(execution.ExecutionContext, ReadJobContext(executionId));
                MoveFailures(execution.ExecutionContext, execution);
                executions.Add(execution);
            }

            scope.Complete(executions.Count);
            return executions;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<StepExecution> GetStepExecutions(long jobExecutionId)
    {
        var connection = OpenConnection();
        try
        {
            var owner = GetJobExecutionShell(jobExecutionId);
            if (owner is null)
            {
                return [];
            }

            var scope = Start(SelectStepExecutions);
            var slot = GetSlot(SelectStepExecutions, connection);
            SetLong(slot.Parameters[0], jobExecutionId);
            var steps = new List<StepExecution>();
            using var reader = slot.Command.ExecuteReader();
            while (reader.Read())
            {
                steps.Add(ReadStepExecution(reader, owner));
            }

            scope.Complete(steps.Count);
            return steps;
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public int GetJobInstanceCount(string jobName)
    {
        ArgumentNullException.ThrowIfNull(jobName);
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectJobInstanceCount, connection);
            SetString(slot.Parameters[0], jobName);
            return ScalarIntSlot(slot, SelectJobInstanceCount);
        }
        finally
        {
            connection.Dispose();
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<StepExecution> GetLastStepExecutions()
    {
        var connection = OpenConnection();
        try
        {
            var scope = Start(SelectLastStepExecutions);
            var slot = GetSlot(SelectLastStepExecutions, connection);
            var steps = new List<StepExecution>();
            var owners = new Dictionary<long, JobExecution>();
            using var reader = slot.Command.ExecuteReader();
            while (reader.Read())
            {
                var jobExecutionId = reader.GetInt64(2);
                if (!owners.TryGetValue(jobExecutionId, out var owner))
                {
                    owner = GetJobExecutionShell(jobExecutionId);
                    if (owner is null)
                    {
                        continue;
                    }

                    owners[jobExecutionId] = owner;
                }

                steps.Add(ReadStepExecution(reader, owner));
            }

            scope.Complete(steps.Count);
            return steps;
        }
        finally
        {
            connection.Dispose();
        }
    }

    private DbConnection OpenConnection()
    {
        var connection = _factory.GetConnection();
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        return connection;
    }

    private Slot GetSlot(string key, DbConnection connection)
    {
        if (!_slots.TryGetValue(key, out var slot))
        {
            var sql = _sql[key];
            var command = connection.CreateCommand();
            command.CommandText = sql;
            var count = CountParams(sql);
            var parameters = new DbParameter[count];
            for (var i = 0; i < count; i++)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = "p" + i.ToString(CultureInfo.InvariantCulture);
                parameters[i] = parameter;
                command.Parameters.Add(parameter);
            }

            slot = new Slot(command, parameters, connection);
            _slots[key] = slot;
        }
        else if (!ReferenceEquals(slot.Connection, connection))
        {
            slot.Command.Connection = connection;
            slot.Connection = connection;
        }

        return slot;
    }

    private static int CountParams(string sql)
    {
        var max = -1;
        for (var i = 0; i + 2 < sql.Length; i++)
        {
            if (sql[i] == '@' && sql[i + 1] == 'p' && sql[i + 2] is >= '0' and <= '9')
            {
                var value = sql[i + 2] - '0';
                if (i + 3 < sql.Length && sql[i + 3] is >= '0' and <= '9')
                {
                    value = (value * 10) + (sql[i + 3] - '0');
                }

                if (value > max)
                {
                    max = value;
                }
            }
        }

        return max + 1;
    }

    private long Scalar(DbConnection connection, string sql, string sequence, string operation)
    {
        var scope = BifrostDataTelemetry.Start(_dialect.SchemaName, sequence, operation);
        var command = connection.CreateCommand();
        try
        {
            command.CommandText = sql;
            var value = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            scope.Complete(1);
            return value;
        }
        finally
        {
            command.Dispose();
        }
    }

    private long InsertReturningId<TState>(DbConnection connection, string key, Action<Slot, TState> bind, TState state)
    {
        var scope = Start(key);
        var slot = GetSlot(key, connection);
        bind(slot, state);
        using var reader = slot.Command.ExecuteReader();
        var hasRow = reader.Read();
        while (!hasRow && reader.NextResult())
        {
            hasRow = reader.Read();
        }

        if (!hasRow)
        {
            throw new InvalidOperationException($"Insert for '{key}' returned no generated id.");
        }

        scope.Complete(1);
        return reader.GetInt64(0);
    }

    private BifrostDataTelemetry.DbScope Start(string key)
    {
        var info = _statementInfo[key];
        return BifrostDataTelemetry.Start(_dialect.SchemaName, info.Table, info.Operation);
    }

    private int Execute(Slot slot, string key)
    {
        var scope = Start(key);
        var affected = slot.Command.ExecuteNonQuery();
        scope.Complete(affected);
        return affected;
    }

    private long ScalarSlot(Slot slot, string key)
    {
        var scope = Start(key);
        var value = Convert.ToInt64(slot.Command.ExecuteScalar(), CultureInfo.InvariantCulture);
        scope.Complete(1);
        return value;
    }

    private int ScalarIntSlot(Slot slot, string key)
    {
        var scope = Start(key);
        var value = Convert.ToInt32(slot.Command.ExecuteScalar(), CultureInfo.InvariantCulture);
        scope.Complete(1);
        return value;
    }

    private object? ScalarRawSlot(Slot slot, string key)
    {
        var scope = Start(key);
        var value = slot.Command.ExecuteScalar();
        scope.Complete(value is null or DBNull ? 0 : 1);
        return value;
    }

    private static void SetLong(DbParameter parameter, long value)
    {
        parameter.DbType = DbType.Int64;
        parameter.Value = value;
    }

    private static void SetInt(DbParameter parameter, int value)
    {
        parameter.DbType = DbType.Int32;
        parameter.Value = value;
    }

    private static void SetString(DbParameter parameter, string? value)
    {
        parameter.DbType = DbType.String;
        if (value is null)
        {
            parameter.Value = DBNull.Value;
            return;
        }

        parameter.Value = value;
    }

    private static void SetOffset(DbParameter parameter, DateTimeOffset? value)
    {
        parameter.DbType = DbType.DateTimeOffset;
        if (value is null)
        {
            parameter.Value = DBNull.Value;
            return;
        }

        parameter.Value = value;
    }

    private void SetContext(DbParameter parameter, ExecutionContext context)
    {
        var bytes = PayloadBytes(context);
        _writer.Reset();
        int written;
        if (_serializer is JsonExecutionContextSerializer json)
        {
            written = json.SerializeBounded(context, _writer, _maxContextBytes);
        }
        else
        {
            written = _serializer.Serialize(context, _writer);
        }

        parameter.DbType = DbType.String;
        parameter.Value = Encoding.UTF8.GetString(_writer.WrittenSpan);
        _writer.Reset();
        _ = written;
    }

    private int PayloadBytes(ExecutionContext context)
        => Math.Min(_serializer.GetByteCount(context), _maxContextBytes);

    private void FlushJobContext(DbConnection connection, JobExecution execution)
    {
        if (execution.FailureExceptions.Count > 0 && !execution.ExecutionContext.IsReadOnly)
        {
            execution.ExecutionContext.Put(FailureKey, string.Join(" | ", execution.FailureExceptions));
        }

        var slot = GetSlot(UpdateJobContext, connection);
        SetContext(slot.Parameters[0], execution.ExecutionContext);
        SetLong(slot.Parameters[1], execution.Id);
        if (Execute(slot, UpdateJobContext) == 0)
        {
            var insert = GetSlot(InsertJobContext, connection);
            SetLong(insert.Parameters[0], execution.Id);
            SetContext(insert.Parameters[1], execution.ExecutionContext);
            Execute(insert, InsertJobContext);
        }
    }

    private JobInstance? FindInstance(DbConnection connection, string jobName, string key)
    {
        var slot = GetSlot(SelectInstance, connection);
        SetString(slot.Parameters[0], jobName);
        SetString(slot.Parameters[1], key);
        using var reader = slot.Command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new JobInstance(reader.GetInt64(0), reader.GetString(1), reader.GetString(2));
    }

    private void InsertJobParameters(DbConnection connection, long executionId, JobParameters parameters)
    {
        var slot = GetSlot(InsertJobParams, connection);
        foreach (var parameter in parameters)
        {
            SetLong(slot.Parameters[0], executionId);
            SetString(slot.Parameters[1], parameter.Name);
            SetString(slot.Parameters[2], TypeCode(parameter.Type));
            SetString(slot.Parameters[3], FormatValue(parameter));
            SetString(slot.Parameters[4], parameter.Identifying ? BifrostTables.IdentifyingYes : BifrostTables.IdentifyingNo);
            Execute(slot, InsertJobParams);
        }
    }

    private static string TypeCode(JobParameterType type) => type switch
    {
        JobParameterType.Long => BifrostTables.TypeLong,
        JobParameterType.Double => BifrostTables.TypeDouble,
        JobParameterType.Date => BifrostTables.TypeDate,
        _ => BifrostTables.TypeString,
    };

    private static string? FormatValue(JobParameter parameter) => parameter.Value switch
    {
        null => null,
        long l => l.ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(parameter.Value, CultureInfo.InvariantCulture),
    };

    private JobParameters ReadJobParameters(long executionId)
    {
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectJobParams, connection);
            SetLong(slot.Parameters[0], executionId);
            var list = new List<JobParameter>();
            using var reader = slot.Command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(0);
                var type = reader.GetString(1);
                var raw = reader.IsDBNull(2) ? null : reader.GetString(2);
                var identifying = reader.GetString(3) == BifrostTables.IdentifyingYes;
                list.Add(DecodeParameter(name, type, raw, identifying));
            }

            return new JobParameters(list);
        }
        finally
        {
            connection.Dispose();
        }
    }

    private static JobParameter DecodeParameter(string name, string type, string? raw, bool identifying)
    {
        return type switch
        {
            BifrostTables.TypeLong => new JobParameter(name, raw is null ? 0L : long.Parse(raw, CultureInfo.InvariantCulture), JobParameterType.Long, identifying),
            BifrostTables.TypeDouble => new JobParameter(name, raw is null ? 0d : double.Parse(raw, CultureInfo.InvariantCulture), JobParameterType.Double, identifying),
            BifrostTables.TypeDate => new JobParameter(name, raw is null ? default : DateTime.Parse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind), JobParameterType.Date, identifying),
            _ => new JobParameter(name, raw ?? string.Empty, JobParameterType.String, identifying),
        };
    }

    private ExecutionContext ReadJobContext(long executionId)
    {
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectJobContext, connection);
            SetLong(slot.Parameters[0], executionId);
            var value = ScalarRawSlot(slot, SelectJobContext);
            var context = value is string json ? _serializer.Deserialize(json) : null;
            context ??= new ExecutionContext();
            context.Id = executionId;
            return context;
        }
        finally
        {
            connection.Dispose();
        }
    }

    private ExecutionContext ReadStepContext(long stepExecutionId)
    {
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectStepContext, connection);
            SetLong(slot.Parameters[0], stepExecutionId);
            var value = ScalarRawSlot(slot, SelectStepContext);
            var context = value is string json ? _serializer.Deserialize(json) : null;
            context ??= new ExecutionContext();
            context.Id = stepExecutionId;
            return context;
        }
        finally
        {
            connection.Dispose();
        }
    }


    private JobExecution ReadJobExecution(DbDataReader reader)
    {
        var executionId = reader.GetInt64(0);
        var instanceId = reader.GetInt64(2);
        var instanceShell = ReadInstanceById(instanceId);
        var parameters = ReadJobParameters(executionId);
        var instance = instanceShell with { JobParameters = parameters };
        var execution = new JobExecution(executionId, instance)
        {
            CreateTime = GetTimestamp(reader, 3),
            StartTime = GetTimestamp(reader, 4),
            EndTime = GetTimestamp(reader, 5),
            Status = (JobStatus)GetInt(reader, 6),
            ExitStatus = new ExitStatus(NonEmpty(GetString(reader, 7)), GetString(reader, 8)),
            JobConfigurationLocation = GetNullableString(reader, 9)
        };
        LoadInto(execution.ExecutionContext, ReadJobContext(executionId));
        MoveFailures(execution.ExecutionContext, execution);
        return execution;
    }

    private JobExecution? GetJobExecutionShell(long executionId)
    {
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectJobExecution, connection);
            SetLong(slot.Parameters[0], executionId);
            using var reader = slot.Command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            var instanceId = reader.GetInt64(2);
            var instanceShell = ReadInstanceById(instanceId);
            var parameters = ReadJobParameters(executionId);
            var instance = instanceShell with { JobParameters = parameters };
            var execution = new JobExecution(executionId, instance);
            execution.Status = (JobStatus)GetInt(reader, 6);
            execution.ExitStatus = new ExitStatus(NonEmpty(GetString(reader, 7)), GetString(reader, 8));
            return execution;
        }
        finally
        {
            connection.Dispose();
        }
    }

    private JobInstance ReadInstanceById(long instanceId)
    {
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(SelectInstanceById, connection);
            SetLong(slot.Parameters[0], instanceId);
            using var reader = slot.Command.ExecuteReader();
            if (!reader.Read())
            {
                throw new InvalidOperationException($"Job instance {instanceId} not found.");
            }

            return new JobInstance(reader.GetInt64(0), reader.GetString(1), reader.GetString(2));
        }
        finally
        {
            connection.Dispose();
        }
    }

    private StepExecution ReadStepExecution(DbDataReader reader, JobExecution owner)
    {
        var id = reader.GetInt64(0);
        var configuration = new StepConfiguration(
            reader.GetString(3),
            owner.JobInstance.JobName,
            owner.JobParameters,
            (int)owner.JobInstance.Id);
        var step = new StepExecution(new StepExecutionId(id), owner, configuration)
        {
            Id = id,
            StartTime = GetTimestamp(reader, 4),
            EndTime = GetTimestamp(reader, 5),
            Status = (StepStatus)GetInt(reader, 6),
            CommitCount = GetInt(reader, 7),
            ReadCount = GetInt(reader, 8),
            FilterCount = GetInt(reader, 9),
            WriteCount = GetInt(reader, 10),
            ExitStatus = new ExitStatus(NonEmpty(GetString(reader, 11)), GetString(reader, 12)),
            ReadSkipCount = GetInt(reader, 13),
            WriteSkipCount = GetInt(reader, 14),
            ProcessSkipCount = GetInt(reader, 15),
            RollbackCount = GetInt(reader, 16),
            LastUpdated = GetTimestamp(reader, 17)
        };
        LoadInto(step.ExecutionContext, ReadStepContext(id));
        return step;
    }




    private static void LoadInto(ExecutionContext target, ExecutionContext source)
    {
        target.Id = source.Id;
        target.PutAll(source);
    }

    private static void MoveFailures(ExecutionContext context, JobExecution execution)
    {
        if (context.Contains(FailureKey))
        {
            var joined = context.Get(FailureKey) as string;
            if (!string.IsNullOrEmpty(joined))
            {
                foreach (var part in joined.Split(" | ", StringSplitOptions.RemoveEmptyEntries))
                {
                    execution.AddFailureException(part);
                }
            }

            context.Remove(FailureKey);
        }
    }

    private bool StatusCount(string key, JobInstance instance, long status)
    {
        ArgumentNullException.ThrowIfNull(instance);
        var connection = OpenConnection();
        try
        {
            var slot = GetSlot(key, connection);
            SetLong(slot.Parameters[0], instance.Id);
            SetLong(slot.Parameters[1], status);
            return ScalarSlot(slot, key) > 0;
        }
        finally
        {
            connection.Dispose();
        }
    }

    private static int GetInt(DbDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? 0 : Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);

    private static string GetString(DbDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);

    private static string? GetNullableString(DbDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static string NonEmpty(string value) => string.IsNullOrEmpty(value) ? ExitStatus.Unknown.Code : value;

    private static DateTimeOffset? GetTimestamp(DbDataReader reader, int ordinal)
    {
        if (reader.IsDBNull(ordinal))
        {
            return null;
        }

        return reader.GetValue(ordinal) switch
        {
            DateTimeOffset offset => (DateTimeOffset?)offset,
            DateTime date => (DateTimeOffset?)new DateTimeOffset(date.Ticks, date.Kind == DateTimeKind.Utc ? TimeSpan.Zero : TimeSpan.Zero),
            string text => (DateTimeOffset?)DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
            _ => null,
        };
    }

    /// <summary>Reused command + parameter slots for one cached statement.</summary>
    private sealed class Slot
    {
        public Slot(DbCommand command, DbParameter[] parameters, DbConnection connection)
        {
            Command = command;
            Parameters = parameters;
            Connection = connection;
        }

        public DbCommand Command { get; }
        public DbParameter[] Parameters { get; }
        public DbConnection Connection { get; set; }
    }

    /// <summary>Growable pooled buffer used to serialize a context without intermediate strings.</summary>
    private sealed class PooledBufferWriter : IBufferWriter<byte>
    {
        private byte[] _array = [];
        private int _index;

        public ReadOnlySpan<byte> WrittenSpan => _array.AsSpan(0, _index);

        public void Reset() => _index = 0;

        public void Advance(int count) => _index += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _array.AsMemory(_index, _array.Length - _index);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            Ensure(sizeHint);
            return _array.AsSpan(_index);
        }

        /// <summary>Grows the pooled array so at least the requested number of bytes are free.</summary>
        private void Ensure(int sizeHint)
        {
            var required = Math.Max(sizeHint, 256);
            if (_array.Length == 0)
            {
                _array = ArrayPool<byte>.Shared.Rent(required);
            }
            else if (_index + required > _array.Length)
            {
                var bigger = ArrayPool<byte>.Shared.Rent(_array.Length + required);
                _array.AsSpan(0, _index).CopyTo(bigger);
                ArrayPool<byte>.Shared.Return(_array);
                _array = bigger;
            }
        }
    }
}