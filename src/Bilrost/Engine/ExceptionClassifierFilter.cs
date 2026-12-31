namespace Bilrost.Engine;

/// <summary>
/// Adapts an <see cref="IExceptionClassifier"/> to <see cref="IExceptionFilter"/> so a
/// classifier can drive <see cref="SimpleRetryPolicy"/> exception acceptance.
/// </summary>
public sealed class ExceptionClassifierFilter : IExceptionFilter
{
    private readonly IExceptionClassifier _classifier;

    /// <summary>Wraps a classifier as a filter.</summary>
    public ExceptionClassifierFilter(IExceptionClassifier classifier)
    {
        ArgumentNullException.ThrowIfNull(classifier);
        _classifier = classifier;
    }

    /// <summary>Delegates the decision to the wrapped classifier.</summary>
    public FilterOutcome Decide(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return _classifier.Classify(exception);
    }
}