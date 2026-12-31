using Bifrost.Testing;
using Bifrost.Tests.Shared;

using Microsoft.Extensions.DependencyInjection;

namespace Bifrost.Testing.Tests;

/// <summary>
/// Assertion helpers from the test library: accepting a completed execution, checking
/// counters, a skipped step on replay, rejecting incorrect statuses and counters,
/// unknown steps, and null arguments.
/// </summary>
[NotInParallel]
public class TestingAssertionsTests
{
    /// <summary>Guard helper: this suite does not use TUnit's Throws API.</summary>
    static void ExpectThrow<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        Assert.Fail($"Attendu {typeof(TException).Name}, aucune exception levée.");
    }

    [Test]
    public async Task Assertions_Accept_The_Completed_Run()
    {
        CountJob.Written.Clear();
        await using BatchHarness harness = BatchHarness.InMemory(x => x.AddJob<CountJob>());

        JobExecution execution = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);
        BatchAssertions.AssertCompleted(execution);

        StepExecution step = BatchAssertions.Step(execution, "count");
        BatchAssertions.AssertStepCounts(step, 6, 5);
        await Assert.That(step.StepName).IsEqualTo("count");
    }

    [Test]
    public async Task Assertions_Verify_The_Skipped_Step_On_A_Replay()
    {
        CountJob.Written.Clear();
        await using BatchHarness harness = BatchHarness.InMemory(x => x.AddJob<CountJob>());

        JobExecution first = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);
        JobExecution replay = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);

        StepExecution skipped = BatchAssertions.Step(replay, "count");
        BatchAssertions.AssertStepSkipped(skipped);
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepCounts(skipped, 6, 5));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepSkipped(BatchAssertions.Step(first, "count")));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertFailed(replay));
    }

    [Test]
    public async Task Assertions_Reject_The_Wrong_Statuses_And_Arguments()
    {
        await using BatchHarness harness = BatchHarness.InMemory(x => x.AddJob<CountJob>());
        IJobRepository repository = harness.GetProvider().GetRequiredService<IJobRepository>();

        // A fresh execution is Running: it is neither completed nor failed.
        JobExecution running = repository.CreateJobExecution("assert-job", JobParameters.Empty, isRestart: false);
        StepExecution step = running.CreateStepExecution(new StepConfiguration("assert-step", "assert-job", JobParameters.Empty, 0));

        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertCompleted(running));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertFailed(running));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepCounts(step, 0, 0));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.AssertStepSkipped(step));
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.Step(running, "missing"));

        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertCompleted(null!));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertFailed(null!));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertStepCounts(null!, 1, 1));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.AssertStepSkipped(null!));
        ExpectThrow<ArgumentNullException>(() => BatchAssertions.Step(null!, "any"));

        // An unknown step name lists the available steps in the message.
        JobExecution completed = await harness.RunAsync("count-job", JobParameters.Empty, CancellationToken.None);
        ExpectThrow<InvalidOperationException>(() => BatchAssertions.Step(completed, "unknown-step"));
    }
}