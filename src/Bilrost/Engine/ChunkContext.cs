namespace Bifrost.Engine;

/// <summary>
/// Reusable chunk context handed to chunk listeners. One instance per step, never
/// reallocated per chunk, so chunk callbacks allocate nothing.
/// </summary>
internal sealed class ChunkContext : IChunkContext
{
    public ChunkContext(StepExecution execution)
    {
        StepExecution = execution;
        ExecutionContext = execution.ExecutionContext;
    }

    public StepExecution StepExecution { get; }

    public ExecutionContext ExecutionContext { get; }
}