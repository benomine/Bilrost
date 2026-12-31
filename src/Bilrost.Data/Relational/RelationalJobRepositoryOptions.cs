namespace Bilrost.Data;

/// <summary>Tuning knobs of <see cref="RelationalJobRepository"/>.</summary>
public sealed class RelationalJobRepositoryOptions
{
    /// <summary>Upper bound for a persisted <c>SHORT_CONTEXT</c>; entries that do not fit are dropped.</summary>
    public int MaxContextBytes { get; init; } = 64_000;

    /// <summary>
    /// When true (default), a step update always writes the context row. When false, the context row
    /// is skipped if nothing changed since the previous write, saving one statement per chunk commit.
    /// </summary>
    public bool AutoFlushOnStepUpdate { get; init; } = true;
}

/// <summary>Options shared by the schema initializer, the job repository, and the builders.</summary>
public sealed class BatchOptions
{
    /// <summary>Schema owning the batch tables.</summary>
    public string SchemaName { get; set; } = "bilrost";

    /// <summary>Items committed per transaction when a step does not specify its own chunk size.</summary>
    public int DefaultChunkSize { get; set; } = 100;

    /// <summary>Upper bound for a persisted <c>SHORT_CONTEXT</c> in bytes.</summary>
    public int MaxContextBytes { get; set; } = 64_000;
}