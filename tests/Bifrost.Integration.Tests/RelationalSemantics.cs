using Bifrost;
using Bifrost.Testing;

using TUnit.Core;

namespace Bifrost.Integration.Tests;

/// <summary>
/// The relational contract every provider must satisfy, written once and run against
/// PostgreSQL, MSSQL, MySQL, and MariaDB harnesses. The schema is reset first so a shared
/// fixture never carries state from a previous provider run.
/// </summary>
internal static class RelationalSemantics
{
    public static async Task RunAndReplayAsync(BatchHarness harness, int runId)
    {
        CountJob.Written.Clear();
        await harness.ResetSchemaAsync();
        harness.RegisterJob<CountJob>();

        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", runId).ToJobParameters();

        // First run: completed, six reads, five writes, one filtered item persisted.
        JobExecution first = await harness.RunAsync<CountJob>(parameters);
        BatchAssertions.AssertCompleted(first);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(first, "count"), 6, 5);

        List<StepExecution> persistedSteps = [.. harness.Explorer.GetStepExecutions(first.Id)];
        await Assert.That(persistedSteps.Count).IsEqualTo(1);
        await Assert.That(persistedSteps[0].ReadCount).IsEqualTo(6);
        await Assert.That(persistedSteps[0].WriteCount).IsEqualTo(5);

        // Replay on the same job instance: the completed step is skipped.
        CountJob.Written.Clear();
        JobExecution second = await harness.RunAsync<CountJob>(parameters);
        BatchAssertions.AssertCompleted(second);
        BatchAssertions.AssertStepSkipped(BatchAssertions.Step(second, "count"));
        await Assert.That(CountJob.Written.Count).IsEqualTo(0);
    }
}