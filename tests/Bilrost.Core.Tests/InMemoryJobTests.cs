using Bilrost.Testing;
using Bilrost.Tests.Shared;

namespace Bilrost.Core.Tests;

/// <summary>
/// Engine semantics against the in-memory harness: completion, counters, the
/// skip-by-job-instance rule, and job instance keying by identifying parameters.
/// The reference job writes to a shared sink, so the tests are serialized.
/// </summary>
[NotInParallel]
public class InMemoryJobTests
{
    [Test]
    public async Task Run_Completes_With_ExpectedCounts()
    {
        CountJob.Written.Clear();
        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();

        JobExecution execution = await harness.RunAsync<CountJob>();

        BatchAssertions.AssertCompleted(execution);
        StepExecution step = BatchAssertions.Step(execution, "count");
        BatchAssertions.AssertStepCounts(step, 6, 5);
        await Assert.That(step.FilterCount).IsEqualTo(1);
        await Assert.That(CountJob.Written.Count).IsEqualTo(5);
    }

    [Test]
    public async Task SameParameters_Skips_TheCompletedStep()
    {
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 7).ToJobParameters();
        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();

        await harness.RunAsync<CountJob>(parameters);
        CountJob.Written.Clear();

        JobExecution second = await harness.RunAsync<CountJob>(parameters);

        BatchAssertions.AssertCompleted(second);
        BatchAssertions.AssertStepSkipped(BatchAssertions.Step(second, "count"));
        await Assert.That(CountJob.Written.Count).IsEqualTo(0);
    }

    [Test]
    public async Task NewParameters_Create_A_NewJobInstance()
    {
        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();

        await harness.RunAsync<CountJob>(new JobParametersBuilder().AddLong("run.id", 10).ToJobParameters());
        await harness.RunAsync<CountJob>(new JobParametersBuilder().AddLong("run.id", 11).ToJobParameters());

        await Assert.That(harness.Explorer.GetJobInstanceCount("count-job")).IsEqualTo(2);
    }

    [Test]
    public async Task IdenticalParameters_Reuse_TheSameJobInstance()
    {
        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();

        JobParameters first = new JobParametersBuilder().AddLong("run.id", 20).ToJobParameters();
        JobParameters second = new JobParametersBuilder().AddLong("run.id", 20).ToJobParameters();

        await harness.RunAsync<CountJob>(first);
        await harness.RunAsync<CountJob>(second);

        await Assert.That(harness.Explorer.GetJobInstanceCount("count-job")).IsEqualTo(1);
    }

    [Test]
    public async Task Explorer_Returns_PersistedExecutions()
    {
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 30).ToJobParameters();
        await using var harness = BatchHarness.InMemory().RegisterJob<CountJob>();

        JobExecution execution = await harness.RunAsync<CountJob>(parameters);
        JobExecution? persisted = harness.Explorer.GetJobExecution(execution.Id);

        await Assert.That(persisted).IsNotNull();
        await Assert.That(persisted!.Id).IsEqualTo(execution.Id);
        await Assert.That(persisted.Status).IsEqualTo(JobStatus.Completed);
        await Assert.That(harness.Explorer.GetStepExecutions(execution.Id).Count).IsEqualTo(1);
    }
}