using System.Security.Claims;

using Bilrost.Dashboard;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Bilrost.Dashboard.Tests;

public sealed class DashboardTests
{
    [Test]
    public async Task Dashboard_Renders_Recent_Persisted_Job_Executions()
    {
        string markup = await RenderDashboardAsync(JobStatus.Completed);

        await Assert.That(markup.Contains("daily-import", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Completed", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("status-badge completed", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Filter jobs", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("data-theme=\"light\"", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Switch to dark theme", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("fluent-donut-chart", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("fluent-line-chart", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Auto-refresh", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("1 of 1 jobs", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Instance ID", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Execution ID", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Steps", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task Dashboard_Renders_Failed_Execution_With_Failed_Status_Class()
    {
        string markup = await RenderDashboardAsync(JobStatus.Failed);

        await Assert.That(markup.Contains("status-badge failed", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task Dashboard_Paginates_Execution_Rows_With_FluentDataGrid()
    {
        string markup = await RenderDashboardAsync(JobStatus.Completed, instanceCount: 15);

        await Assert.That(markup.Split("status-badge completed").Length - 1).IsEqualTo(10);
        await Assert.That(markup.Contains("fluent-paginator", StringComparison.Ordinal)).IsTrue();
    }

    [Test]
    public async Task Dashboard_Keeps_Instances_Without_Executions_In_The_Paged_Grid()
    {
        string markup = await RenderDashboardAsync(JobStatus.Completed, instanceCount: 1, executionCount: 0);

        await Assert.That(markup.Contains("No execution", StringComparison.Ordinal)).IsTrue();
        await Assert.That(markup.Contains("Not available", StringComparison.Ordinal)).IsTrue();
    }

    private static async Task<string> RenderDashboardAsync(
        JobStatus status,
        int instanceCount = 1,
        int? executionCount = null)
    {
        int instancesWithExecutions = Math.Clamp(executionCount ?? instanceCount, 0, instanceCount);
        var instances = new List<JobInstance>(instanceCount);
        var executionsByInstance = new Dictionary<long, JobExecution>();
        var stepsByExecution = new Dictionary<long, StepExecution>();
        for (int index = 0; index < instanceCount; index++)
        {
            long instanceId = index + 3;
            long executionId = index + 7;
            var instance = new JobInstance(instanceId, "daily-import", $"key-{instanceId}")
            {
                JobParameters = JobParameters.Empty,
            };
            instances.Add(instance);
            if (index >= instancesWithExecutions)
            {
                continue;
            }

            var execution = new JobExecution(executionId, instance)
            {
                Status = status,
                ExitStatus = status switch
                {
                    JobStatus.Completed => ExitStatus.Completed,
                    JobStatus.Failed => ExitStatus.Failed,
                    JobStatus.Running => ExitStatus.Running,
                    _ => ExitStatus.Unknown,
                },
                StartTime = new DateTimeOffset(2025, 1, 2, 3, 4, 0, TimeSpan.Zero),
            };
            StepExecution step = execution.CreateStepExecution(
                new StepConfiguration("read-records", instance.JobName, JobParameters.Empty, (int)execution.Id));
            step.Status = StepStatus.Completed;
            step.ExitStatus = ExitStatus.Completed;
            executionsByInstance.Add(instanceId, execution);
            stepsByExecution.Add(executionId, step);
        }

        var explorer = new TestJobExplorer(instances, executionsByInstance, stepsByExecution);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddBilrostDashboard();
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        services.AddSingleton<IJSRuntime, TestJsRuntime>();
        services.AddSingleton<IJobExplorer>(explorer);
        services.AddSingleton<IJobRegistry>(new TestJobRegistry("daily-import"));
        await using ServiceProvider provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var rendered = await renderer.Dispatcher.InvokeAsync(
            () => renderer.RenderComponentAsync<BilrostDashboard>());

        return await renderer.Dispatcher.InvokeAsync(rendered.ToHtmlString);
    }

    [Test]
    public async Task Dashboard_Route_Requires_Host_Authorization()
    {
        object[] attributes = typeof(BilrostDashboard).GetCustomAttributes(typeof(AuthorizeAttribute), inherit: false);

        await Assert.That(attributes.Length).IsEqualTo(1);
    }

    sealed class TestJobExplorer(
        IReadOnlyList<JobInstance> instances,
        IReadOnlyDictionary<long, JobExecution> executionsByInstance,
        IReadOnlyDictionary<long, StepExecution> stepsByExecution) : IJobExplorer
    {
        public JobExecution? GetJobExecution(long id)
            => executionsByInstance.Values.FirstOrDefault(execution => execution.Id == id);

        public JobInstance? GetJobInstance(string jobName, JobParameters jobParameters)
            => instances.FirstOrDefault(instance => instance.JobName == jobName);

        public IReadOnlyList<JobInstance> GetJobInstances(string jobName, int offset, int limit)
            => instances
                .Where(instance => instance.JobName == jobName)
                .OrderByDescending(instance => instance.Id)
                .Skip(offset)
                .Take(limit)
                .ToArray();

        public IReadOnlyList<JobExecution> GetJobExecutionsForJob(JobInstance jobInstance)
            => executionsByInstance.TryGetValue(jobInstance.Id, out JobExecution? execution)
                ? [execution]
                : [];

        public IReadOnlyList<StepExecution> GetStepExecutions(long jobExecutionId)
            => stepsByExecution.TryGetValue(jobExecutionId, out StepExecution? step)
                ? [step]
                : [];

        public int GetJobInstanceCount(string jobName)
            => instances.Count(instance => instance.JobName == jobName);

        public IReadOnlyList<StepExecution> GetLastStepExecutions() => [.. stepsByExecution.Values];
    }

    sealed class TestJobRegistry(string jobName) : IJobRegistry
    {
        public IJob? Get(string name) => null;

        public IReadOnlyList<string> Names => [jobName];
    }

    sealed class TestAuthenticationStateProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
            => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity())));
    }

    sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager()
            => Initialize("http://localhost/", "http://localhost/");

        protected override void NavigateToCore(string uri, bool forceLoad)
        {
        }
    }

    sealed class TestJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            => ValueTask.FromResult(default(TValue)!);

        public ValueTask<TValue> InvokeAsync<TValue>(
            string identifier,
            CancellationToken cancellationToken,
            object?[]? args)
            => ValueTask.FromResult(default(TValue)!);
    }
}