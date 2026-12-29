namespace Bifrost.Extensions.DependencyInjection;

/// <summary>
/// Name-based job registry built from the registered <see cref="IJob"/> instances, ordinal keys.
/// Used by <see cref="Bifrost.Engine.DefaultJobOperator"/> so the operations API can start a job
/// by name for both the in-memory and relational paths.
/// </summary>
public sealed class BifrostJobRegistry : IJobRegistry
{
    private readonly Dictionary<string, IJob> _jobs;

    public BifrostJobRegistry(IEnumerable<IJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        _jobs = new Dictionary<string, IJob>(StringComparer.Ordinal);
        foreach (var job in jobs)
        {
            _jobs[job.Name] = job;
        }
    }

    /// <inheritdoc/>
    public IJob? Get(string name) => _jobs.TryGetValue(name, out IJob? job) ? job : null;

    /// <inheritdoc/>
    public IReadOnlyList<string> Names
    {
        get
        {
            var names = new List<string>(_jobs.Count);
            foreach (var name in _jobs.Keys)
            {
                names.Add(name);
            }

            return names;
        }
    }
}
