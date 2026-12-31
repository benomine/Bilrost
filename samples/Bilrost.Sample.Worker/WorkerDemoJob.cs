using Bifrost.Engine;

namespace Bifrost.Samples.Worker;

public sealed class WorkerDemoJob : IJob
{
    private readonly JobRunner _runner;

    public WorkerDemoJob(IJobRepository repository)
    {
        var step = new ChunkStep<string, string>(
            "normalize-records",
            new MemoryItemReader<string>(new[] { " north ", "south", " east " }),
            new ItemProcessorDelegate<string, string>((item, _) =>
                new ValueTask<string?>(item.Trim().ToUpperInvariant())),
            new ItemWriterDelegate<string>((items, _) =>
            {
                foreach (string item in items.Span)
                {
                    Console.WriteLine($"Processed sample record: {item}");
                }

                return ValueTask.CompletedTask;
            }),
            repository,
            chunkSize: 2);

        _runner = new JobRunner(Name, [step], repository);
    }

    public string Name => "worker-demo";

    public string JobConfigurationName => _runner.JobConfigurationName;

    public IJobParametersIncrementer? RunIncrementer => _runner.RunIncrementer;

    public bool Restartable => _runner.Restartable;

    public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        => _runner.StartAsync(jobExecution, cancellationToken);
}