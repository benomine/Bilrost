using System.Collections.Concurrent;

using Bifrost;
using Bifrost.Engine;

namespace Bifrost.Core.Tests;

/// <summary>
/// Reference job for the harness: reads six integers, filters the last one, writes five.
/// The sink is a concurrent queue because TUnit runs tests in parallel and the static
/// sink is shared across them.
/// </summary>
public sealed class CountJob : IJob
{
    /// <summary>Items written by the last launch (cleared by tests between runs).</summary>
    public static readonly ConcurrentQueue<int?> Written = [];

    private readonly IJobRepository _repository;

    public CountJob(IJobRepository repository) => _repository = repository;

    public string Name => "count-job";
    public string JobConfigurationName => "count-job";
    public IJobParametersIncrementer? RunIncrementer => null;
    public bool Restartable => true;

    public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
    {
        // Fresh reader per launch: a re-run with the same parameters must be skipped,
        // not starved by an exhausted reader.
        var step = new ChunkStep<int, int?>(
            "count",
            new MemoryItemReader<int>(new[] { 1, 2, 3, 4, 5, 6 }),
            new Filter(),
            new Sink(),
            _repository,
            chunkSize: 3);
        return new JobRunner(Name, [step], _repository).StartAsync(jobExecution, cancellationToken);
    }

    sealed class Filter : IItemProcessor<int, int?>
    {
        public ValueTask<int?> ProcessAsync(int item, CancellationToken cancellationToken)
            => ValueTask.FromResult(item < 6 ? (int?)item : null);
    }

    sealed class Sink : IItemWriter<int?>
    {
        public ValueTask WriteAsync(ReadOnlyMemory<int?> items, CancellationToken cancellationToken)
        {
            foreach (int? item in items.Span)
            {
                if (item is not null)
                {
                    Written.Enqueue(item);
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}