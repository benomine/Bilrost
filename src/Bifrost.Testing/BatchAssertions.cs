namespace Bifrost.Testing;

/// <summary>
/// Assertion helpers for batch runs, usable directly (they throw with explicit messages)
/// and composable with TUnit's <c>Assert</c>.
/// </summary>
public static class BatchAssertions
{
    /// <summary>Job finished with <see cref="JobStatus.Completed"/> and exit COMPLETED.</summary>
    public static void AssertCompleted(JobExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        if (execution.Status != JobStatus.Completed)
        {
            throw new InvalidOperationException(
                $"Job '{execution.JobInstance.JobName}' status is {execution.Status}, expected Completed. " +
                $"Failure exceptions: {string.Join("; ", execution.FailureExceptions)}");
        }

        // ExitStatus is a class with value equality: compare by code, not by reference,
        // so a rehydrated execution compares equal to the singleton.
        if (!execution.ExitStatus.IsCompleted)
        {
            throw new InvalidOperationException(
                $"Job '{execution.JobInstance.JobName}' exit status is {execution.ExitStatus}, expected COMPLETED.");
        }
    }

    /// <summary>Job failed with exit FAILED.</summary>
    public static void AssertFailed(JobExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        if (execution.Status != JobStatus.Failed)
        {
            throw new InvalidOperationException(
                $"Job '{execution.JobInstance.JobName}' status is {execution.Status}, expected Failed.");
        }
    }

    /// <summary>Step finished completed with the expected read / write counts.</summary>
    public static void AssertStepCounts(StepExecution step, int readCount, int writeCount)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Status != StepStatus.Completed)
        {
            throw new InvalidOperationException(
                $"Step '{step.StepName}' status is {step.Status}, expected Completed.");
        }

        if (step.ReadCount != readCount)
        {
            throw new InvalidOperationException(
                $"Step '{step.StepName}' read {step.ReadCount} items, expected {readCount}.");
        }

        if (step.WriteCount != writeCount)
        {
            throw new InvalidOperationException(
                $"Step '{step.StepName}' wrote {step.WriteCount} items, expected {writeCount}.");
        }
    }

    /// <summary>Step was skipped (already completed on the same job instance).</summary>
    public static void AssertStepSkipped(StepExecution step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (step.Status != StepStatus.Skipped)
        {
            throw new InvalidOperationException(
                $"Step '{step.StepName}' status is {step.Status}, expected Skipped.");
        }

        if (step.WriteCount != 0)
        {
            throw new InvalidOperationException(
                $"Skipped step '{step.StepName}' wrote {step.WriteCount} items, expected 0.");
        }
    }

    /// <summary>Finds a step execution by name on a job execution.</summary>
    public static StepExecution Step(JobExecution execution, string stepName)
    {
        ArgumentNullException.ThrowIfNull(execution);
        foreach (StepExecution step in execution.StepExecutions)
        {
            if (step.StepName == stepName)
            {
                return step;
            }
        }

        throw new InvalidOperationException(
            $"Job execution {execution.Id} has no step named '{stepName}' " +
            $"(steps: {string.Join(", ", execution.StepExecutions.Select(s => s.StepName))}).");
    }
}
