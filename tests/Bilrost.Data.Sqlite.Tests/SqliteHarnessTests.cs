using Bifrost.Testing;
using Bifrost.Tests.Shared;

namespace Bifrost.Data.Sqlite.Tests;

/// <summary>
/// Relational semantics over the SQLite file harness: schema creation, persistence,
/// the skip-by-job-instance rule, and schema reset between runs. Each test resets the
/// schema so the shared fixture never carries state from the previous test.
/// </summary>
[ClassDataSource<SqliteFileFixture>(Shared = SharedType.PerTestSession)]
[NotInParallel]
public class SqliteHarnessTests(SqliteFileFixture fixture)
{
    [Test]
    public async Task RelationalRun_Persists_The_Execution()
    {
        CountJob.Written.Clear();
        await fixture.Harness.ResetSchemaAsync();
        fixture.Harness.RegisterJob<CountJob>();
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 100).ToJobParameters();

        JobExecution execution = await fixture.Harness.RunAsync<CountJob>(parameters);

        BatchAssertions.AssertCompleted(execution);
        JobExecution? persisted = fixture.Harness.Explorer.GetJobExecution(execution.Id);
        await Assert.That(persisted).IsNotNull();
        await Assert.That(persisted!.Status).IsEqualTo(JobStatus.Completed);

        // Relational explorers load step executions separately.
        List<StepExecution> steps = [.. fixture.Harness.Explorer.GetStepExecutions(execution.Id)];
        await Assert.That(steps.Count).IsEqualTo(1);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(execution, "count"), 6, 5);
    }

    [Test]
    public async Task Relational_SameParameters_Skip_TheStep()
    {
        CountJob.Written.Clear();
        await fixture.Harness.ResetSchemaAsync();
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 101).ToJobParameters();
        fixture.Harness.RegisterJob<CountJob>();

        JobExecution first = await fixture.Harness.RunAsync<CountJob>(parameters);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(first, "count"), 6, 5);
        CountJob.Written.Clear();

        JobExecution second = await fixture.Harness.RunAsync<CountJob>(parameters);

        BatchAssertions.AssertCompleted(second);
        BatchAssertions.AssertStepSkipped(BatchAssertions.Step(second, "count"));
        await Assert.That(CountJob.Written.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ResetSchema_Clears_Executions()
    {
        CountJob.Written.Clear();
        await fixture.Harness.ResetSchemaAsync();
        JobParameters parameters = new JobParametersBuilder().AddLong("run.id", 102).ToJobParameters();
        fixture.Harness.RegisterJob<CountJob>();

        await fixture.Harness.RunAsync<CountJob>(parameters);
        await Assert.That(fixture.Harness.Explorer.GetJobInstanceCount("count-job")).IsEqualTo(1);

        await fixture.Harness.ResetSchemaAsync();

        await Assert.That(fixture.Harness.Explorer.GetJobInstanceCount("count-job")).IsEqualTo(0);
        JobExecution after = await fixture.Harness.RunAsync<CountJob>(parameters);
        BatchAssertions.AssertCompleted(after);
        BatchAssertions.AssertStepCounts(BatchAssertions.Step(after, "count"), 6, 5);
    }
}