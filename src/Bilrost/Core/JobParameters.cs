namespace Bilrost;

public enum JobParameterType
{
    /// <summary>Backed by <see cref="long"/>.</summary>
    Long = 0,
    /// <summary>Backed by <see cref="string"/>.</summary>
    String = 1,
    /// <summary>Backed by <see cref="double"/>.</summary>
    Double = 2,
    /// <summary>Backed by <see cref="DateTime"/> (UTC).</summary>
    Date = 3,
    /// <summary>Backed by an arbitrary typed value.</summary>
    Typed = 4,
}

/// <summary>A single job parameter. Only identifying parameters take part in the job key.</summary>
public sealed record JobParameter
{
    public JobParameter()
    {
    }

    public JobParameter(string name, object? value, JobParameterType type = JobParameterType.String, bool identifying = true)
    {
        Name = name;
        Value = value;
        Type = type;
        Identifying = identifying;
    }

    public string Name { get; init; } = string.Empty;
    public object? Value { get; init; }
    public JobParameterType Type { get; init; } = JobParameterType.String;
    public bool Identifying { get; init; } = true;
}

/// <summary>
/// Immutable, insertion-ordered set of job parameters. Equality is defined by the
/// identifying-parameter key string, which is what makes a <see cref="JobInstance"/> unique.
/// </summary>
public sealed class JobParameters : IEquatable<JobParameters>, IReadOnlyCollection<JobParameter>
{
    private readonly Dictionary<string, JobParameter> _parameters;
    private readonly List<JobParameter> _ordered;

    public JobParameters()
    {
        _parameters = new Dictionary<string, JobParameter>(StringComparer.OrdinalIgnoreCase);
        _ordered = new List<JobParameter>();
    }

    public JobParameters(IReadOnlyList<JobParameter> parameters)
    {
        _parameters = new Dictionary<string, JobParameter>(StringComparer.OrdinalIgnoreCase);
        _ordered = new List<JobParameter>(parameters.Count);
        foreach (var p in parameters)
        {
            if (_parameters.TryGetValue(p.Name, out var existing))
            {
                _ordered[_ordered.FindIndex(x => x.Name == p.Name)] = p;
                _parameters[p.Name] = p;
            }
            else
            {
                _parameters[p.Name] = p;
                _ordered.Add(p);
            }
        }
    }

    /// <summary>An empty parameter set, reused to avoid per-launch allocations.</summary>
    public static JobParameters Empty { get; } = new();

    public int Count => _ordered.Count;
    public bool IsEmpty => _ordered.Count == 0;

    public JobParameter this[string name] => _parameters[name];
    public bool Contains(string name) => _parameters.ContainsKey(name);
    public bool TryGet(string name, out JobParameter? parameter) => _parameters.TryGetValue(name, out parameter);

    public IEnumerator<JobParameter> GetEnumerator() => _ordered.GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _ordered.GetEnumerator();

    public IEnumerable<JobParameter> IdentifyingParameters
    {
        get
        {
            foreach (var p in _ordered)
            {
                if (p.Identifying)
                {
                    yield return p;
                }
            }
        }
    }

    public string GetAsString(string name) => ValueOf(name) is string s ? s : Convert.ToString(ValueOf(name)) ?? string.Empty;
    public long GetAsLong(string name) => ValueOf(name) is long l ? l : Convert.ToInt64(ValueOf(name));
    public double GetAsDouble(string name) => ValueOf(name) is double d ? d : Convert.ToDouble(ValueOf(name));
    public DateTime GetAsDateTime(string name) => ValueOf(name) is DateTime dt ? dt : Convert.ToDateTime(ValueOf(name));

    private object? ValueOf(string name) => _parameters.TryGetValue(name, out var p) ? p.Value : null;

    /// <summary>Spring-style key: <c>name=t:VALUE,name2=long:12</c>.</summary>
    public string ToKeyString()
    {
        if (_ordered.Count == 0)
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(_ordered.Count * 16);
        foreach (var p in IdentifyingParameters)
        {
            if (sb.Length > 0)
            {
                sb.Append(',');
            }

            sb.Append(p.Name).Append('=').Append(TypeCode(p.Type)).Append(':').Append(FormatValue(p));
        }

        return sb.ToString();
    }

    /// <summary>SHA-256 (hex) of <see cref="ToKeyString"/>, used as the persisted job key.</summary>
    public string Signature()
    {
        var key = ToKeyString();
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash);
    }

    private static string TypeCode(JobParameterType type) => type switch
    {
        JobParameterType.Long => "long",
        JobParameterType.Double => "double",
        JobParameterType.String => "string",
        JobParameterType.Date => "date",
        _ => "typed",
    };

    private static string FormatValue(JobParameter p) => p.Value switch
    {
        null => "null",
        DateTime dt => dt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff"),
        double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => Convert.ToString(p.Value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
    };

    public bool Equals(JobParameters? other) => other is not null && ToKeyString() == other.ToKeyString();
    public override bool Equals(object? obj) => obj is JobParameters p && Equals(p);
    public override int GetHashCode() => ToKeyString().GetHashCode(StringComparison.Ordinal);
}

/// <summary>Fluent builder for <see cref="JobParameters"/>.</summary>
public sealed class JobParametersBuilder
{
    private readonly List<JobParameter> _parameters = new();

    public JobParametersBuilder AddLong(string name, long value, bool identifying = true) => Add(new JobParameter(name, value, JobParameterType.Long, identifying));
    public JobParametersBuilder AddString(string name, string value, bool identifying = true) => Add(new JobParameter(name, value, JobParameterType.String, identifying));
    public JobParametersBuilder AddDouble(string name, double value, bool identifying = true) => Add(new JobParameter(name, value, JobParameterType.Double, identifying));
    public JobParametersBuilder AddDate(string name, DateTime value, bool identifying = true) => Add(new JobParameter(name, value, JobParameterType.Date, identifying));
    public JobParametersBuilder AddParameter(string name, object value, JobParameterType type, bool identifying = true) => Add(new JobParameter(name, value, type, identifying));

    public JobParametersBuilder Add(JobParameter parameter)
    {
        _parameters.Add(parameter);
        return this;
    }

    public JobParametersBuilder AddAll(JobParameters parameters)
    {
        foreach (var p in parameters)
        {
            _parameters.Add(p);
        }

        return this;
    }

    public JobParametersBuilder AddFrom(JobParameters source, string name, bool identifying = true)
    {
        if (source.TryGet(name, out var p) && p is not null)
        {
            _parameters.Add(new JobParameter(p.Name, p.Value, p.Type, identifying));
        }

        return this;
    }

    public JobParameters ToJobParameters() => new(_parameters);
}

/// <summary>Produces the next set of job parameters for a repeated run (Spring's <c>JobParametersIncrementer</c>).</summary>
public interface IJobParametersIncrementer
{
    JobParameters? Next(JobParameters? current);
}

/// <summary>Increments a <c>run.id</c> long parameter, the standard Spring "restart" incrementer.</summary>
public sealed class RunIdIncrementer : IJobParametersIncrementer
{
    public const string Key = "run.id";

    public JobParameters? Next(JobParameters? current)
    {
        var builder = new JobParametersBuilder();
        long next = 1;
        if (current is not null)
        {
            foreach (var p in current)
            {
                if (p.Name == Key && p.Value is long l)
                {
                    next = l + 1;
                }
                else
                {
                    builder.Add(p);
                }
            }
        }

        return builder.AddLong(Key, next).ToJobParameters();
    }
}