using Bilrost.Engine;

namespace Bilrost.Sample.AspNetCore;

public sealed class DashboardFailingJob : IJob
{
    private readonly JobRunner _runner;

    public DashboardFailingJob(IJobRepository repository)
    {
        var step = new ChunkStep<string, string>(
            "simulate-failure",
            new MemoryItemReader<string>(new string[] { "ready", "fail" }),
            new ItemProcessorDelegate<string, string>((item, _) =>
            {
                if (item == "fail")
                {
                    throw new InvalidOperationException("Intentional dashboard sample failure.");
                }

                return new ValueTask<string?>(item);
            }),
            new ItemWriterDelegate<string>((_, _) => ValueTask.CompletedTask),
            repository,
            chunkSize: 2);

        _runner = new JobRunner(Name, [step], repository);
    }

    public string Name => "dashboard-failed-demo";

    public string JobConfigurationName => _runner.JobConfigurationName;

    public IJobParametersIncrementer? RunIncrementer => _runner.RunIncrementer;

    public bool Restartable => _runner.Restartable;

    public ValueTask<JobExecution> StartAsync(JobExecution jobExecution, CancellationToken cancellationToken)
        => _runner.StartAsync(jobExecution, cancellationToken);
}