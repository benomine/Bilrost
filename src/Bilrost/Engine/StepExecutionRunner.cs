namespace Bilrost.Engine;

/// <summary>
/// Shared step launch helper used by <see cref="JobRunner"/> and flows: creates the
/// <see cref="StepExecution"/> through the repository, applies the restart rule (a step
/// whose last execution on the same job instance is Completed is skipped, recorded as
/// <see cref="StepStatus.Skipped"/> with a Completed exit), then runs the step.
/// Step creation is serialized on the <see cref="JobExecution"/> so parallel split
/// branches cannot race on the execution's step list.
/// </summary>
internal static class StepExecutionRunner
{
    internal static async ValueTask<StepExecution> RunAsync(
        IStep step, JobExecution jobExecution, IJobRepository repository, CancellationToken cancellationToken)
    {
        var configuration = new StepConfiguration(
            step.Name,
            jobExecution.JobInstance.JobName,
            jobExecution.JobParameters,
            (int)jobExecution.Id,
            jobExecution.JobConfigurationName);

        StepExecution stepExecution;
        lock (jobExecution)
        {
            stepExecution = repository.CreateStepExecution(jobExecution, configuration, isRestart: false);
        }

        var activity = BilrostInstruments.StartStep(stepExecution);
        var last = repository.GetLastStepExecution(stepExecution);
        if (last is not null && last.Status == StepStatus.Completed)
        {
            stepExecution.Status = StepStatus.Skipped;
            stepExecution.ExitStatus = ExitStatus.Completed;
            stepExecution.EndTime = DateTimeOffset.UtcNow;
            stepExecution.LastUpdated = stepExecution.EndTime;
            repository.Update(stepExecution);
            BilrostInstruments.RecordStep(stepExecution);
            BilrostInstruments.Stop(activity);
            return stepExecution;
        }

        var result = await step.StartAsync(stepExecution, cancellationToken).ConfigureAwait(false);
        BilrostInstruments.RecordStep(result);
        BilrostInstruments.Stop(activity);
        return result;
    }
}