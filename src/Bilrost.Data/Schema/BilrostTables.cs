namespace Bilrost.Data;

/// <summary>
/// Canonical table, column, and sequence names of the bilrost schema.
/// Column names are identical across all dialects; only column types differ.
/// </summary>
public static class BilrostTables
{
    public const string JobInstance = "BATCH_JOB_INSTANCE";
    public const string JobExecution = "BATCH_JOB_EXECUTION";
    public const string JobExecutionParams = "BATCH_JOB_EXECUTION_PARAMS";
    public const string JobExecutionContext = "BATCH_JOB_EXECUTION_CONTEXT";
    public const string StepExecution = "BATCH_STEP_EXECUTION";
    public const string StepExecutionContext = "BATCH_STEP_EXECUTION_CONTEXT";

    /// <summary>Sequence/identity for job instances and job executions.</summary>
    public const string JobSequence = "BATCH_JOB_SEQ";

    /// <summary>Sequence/identity for step executions.</summary>
    public const string StepSequence = "BATCH_STEP_SEQ";

    // BATCH_JOB_INSTANCE
    public const string JobInstanceId = "JOB_INSTANCE_ID";
    public const string JobName = "JOB_NAME";
    public const string JobKey = "JOB_KEY";

    // BATCH_JOB_EXECUTION
    public const string JobExecutionId = "JOB_EXECUTION_ID";
    public const string Version = "VERSION";
    public const string CreateTime = "CREATE_TIME";
    public const string StartTime = "START_TIME";
    public const string EndTime = "END_TIME";
    public const string Status = "STATUS";
    public const string ExitCode = "EXIT_CODE";
    public const string ExitMessage = "EXIT_MESSAGE";
    public const string JobConfigurationLocation = "JOB_CONFIGURATION_LOCATION";

    // BATCH_JOB_EXECUTION_PARAMS
    public const string KeyName = "KEY_NAME";
    public const string TypeCode = "TYPE_CODE";
    public const string Value = "VALUE";
    public const string Identifying = "IDENTIFYING";

    // BATCH_JOB_EXECUTION_CONTEXT / BATCH_STEP_EXECUTION_CONTEXT
    public const string ShortContext = "SHORT_CONTEXT";

    // BATCH_STEP_EXECUTION
    public const string StepExecutionId = "STEP_EXECUTION_ID";
    public const string StepName = "STEP_NAME";
    public const string CommitCount = "COMMIT_COUNT";
    public const string ReadCount = "READ_COUNT";
    public const string FilterCount = "FILTER_COUNT";
    public const string WriteCount = "WRITE_COUNT";
    public const string ReadSkipCount = "READ_SKIP_COUNT";
    public const string WriteSkipCount = "WRITE_SKIP_COUNT";
    public const string ProcessSkipCount = "PROCESS_SKIP_COUNT";
    public const string RollbackCount = "ROLLBACK_COUNT";
    public const string LastUpdated = "LAST_UPDATED";

    /// <summary>Parameter type codes persisted in <c>TYPE_CODE</c> (6 chars max per contract).</summary>
    public const string TypeLong = "LONG";
    public const string TypeString = "STR";
    public const string TypeDouble = "DBL";
    public const string TypeDate = "DATE";

    /// <summary>Identifying flags persisted in <c>IDENTIFYING</c>.</summary>
    public const string IdentifyingYes = "Y";
    public const string IdentifyingNo = "N";
}