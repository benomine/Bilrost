namespace Bifrost;

public enum FilterOutcome
{
    /// <summary>Exception is accepted as "no match" — the classifier has no opinion.</summary>
    NoMatch = 0,
    /// <summary>Exception is accepted (retryable / skippable).</summary>
    Accept = 1,
    /// <summary>Exception is rejected (must abort).</summary>
    Reject = 2,
}

/// <summary>Decides whether an exception belongs to a policy's category.</summary>
public interface IExceptionFilter
{
    FilterOutcome Decide(Exception exception);
}

/// <summary>
/// Classifies an exception by walking its type hierarchy: exact match wins, then
/// the accept/reject filters. Mirrors Spring's ExceptionClassifier.
/// </summary>
public interface IExceptionClassifier
{
    FilterOutcome Classify(Exception exception);
}

/// <summary>State of a retry attempt series.</summary>
public sealed class RetryContext
{
    public RetryContext(ExecutionContext? parent = null)
    {
        Count = 0;
        Parent = parent;
        Exception = null;
    }

    public int Count { get; set; }
    public Exception? Exception { get; set; }
    public ExecutionContext? Parent { get; }
    public bool Dead { get; set; }
}

/// <summary>State of a skip decision series.</summary>
public sealed class SkipContext
{
    public SkipContext(ExecutionContext? parent = null)
    {
        Skips = 0;
        Executions = 0;
        Parent = parent;
        Exception = null;
        Skip = false;
    }

    public int Skips { get; set; }
    public int Executions { get; set; }
    public int Iterations { get; set; }
    public Exception? Exception { get; set; }
    public ExecutionContext? Parent { get; }
    public bool Skip { get; set; }
    public bool Fatal { get; set; }
}

/// <summary>Decides whether another retry attempt is allowed.</summary>
public interface IRetryPolicy
{
    void Open();
    bool CanRetry(RetryContext context);
    void Close(RetryContext context);
}

/// <summary>Decides whether the failing item/chunk may be skipped.</summary>
public interface ISkipPolicy
{
    bool Decide(SkipContext context);
}

/// <summary>Aborts the step when a non-skippable exception is met.</summary>
public sealed class NoRetryPolicy : IRetryPolicy
{
    public void Open()
    {
    }

    public bool CanRetry(RetryContext context) => false;
    public void Close(RetryContext context)
    {
    }
}

/// <summary>
/// Retry at most <see cref="MaxAttempts"/> times. When the optional <see cref="IExceptionFilter"/>
/// rejects the exception, retry stops immediately.
/// </summary>
public sealed class SimpleRetryPolicy : IRetryPolicy
{
    private readonly IExceptionFilter? _filter;

    public SimpleRetryPolicy(int maxAttempts, IExceptionFilter? exceptionFilter = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);
        MaxAttempts = maxAttempts;
        _filter = exceptionFilter;
    }

    public int MaxAttempts { get; }

    public void Open()
    {
    }

    public bool CanRetry(RetryContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_filter is not null && _filter.Decide(context.Exception!) == FilterOutcome.Reject)
        {
            return false;
        }

        return context.Count < MaxAttempts;
    }

    public void Close(RetryContext context)
    {
    }
}

/// <summary>Skips at most <see cref="SkipLimit"/> items, only for exceptions the filter accepts.</summary>
public sealed class CompositeSkipPolicy : ISkipPolicy
{
    private readonly IExceptionClassifier _classifier;

    public CompositeSkipPolicy(int skipLimit, IExceptionClassifier classifier)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skipLimit);
        SkipLimit = skipLimit;
        _classifier = classifier;
    }

    public int SkipLimit { get; }

    public bool Decide(SkipContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (_classifier.Classify(context.Exception!) == FilterOutcome.Reject)
        {
            return false;
        }

        return context.Skips < SkipLimit;
    }
}

/// <summary>
/// Exception type classifier: explicit accept/reject lists, walking up the
/// inheritance chain, default outcome configurable.
/// </summary>
public sealed class ExceptionClassifier : IExceptionClassifier
{
    private readonly Dictionary<Type, FilterOutcome> _exact = new();
    private FilterOutcome _default = FilterOutcome.NoMatch;

    public ExceptionClassifier Accept<T>(bool value = true) where T : Exception
        => Add(typeof(T), value ? FilterOutcome.Accept : FilterOutcome.Reject);

    public ExceptionClassifier Reject<T>() where T : Exception => Add(typeof(T), FilterOutcome.Reject);

    public ExceptionClassifier WithDefault(FilterOutcome outcome)
    {
        _default = outcome;
        return this;
    }

    private ExceptionClassifier Add(Type type, FilterOutcome outcome)
    {
        _exact[type] = outcome;
        return this;
    }

    public FilterOutcome Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var type = exception.GetType();
        while (type is not null && type != typeof(Exception))
        {
            if (_exact.TryGetValue(type, out var outcome))
            {
                return outcome;
            }

            type = type.BaseType;
        }

        return _default;
    }
}

/// <summary>Marker thrown when a policy refuses to retry, so the step aborts.</summary>
public sealed class NoRetryException : Exception
{
    public NoRetryException(string message) : base(message)
    {
    }

    public NoRetryException(string message, Exception inner) : base(message, inner)
    {
    }
}

/// <summary>Marker thrown when a policy refuses to skip, so the step aborts.</summary>
public sealed class NoSkipException : Exception
{
    public NoSkipException(string message) : base(message)
    {
    }

    public NoSkipException(string message, Exception inner) : base(message, inner)
    {
    }
}