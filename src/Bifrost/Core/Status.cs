namespace Bifrost;

/// <summary>Life-cycle status of a job execution (mirrors Spring Batch <c>JobStatus</c>).</summary>
public enum JobStatus
{
    Unknown = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
}

/// <summary>Life-cycle status of a step execution (mirrors Spring Batch <c>StepStatus</c>).</summary>
public enum StepStatus
{
    Unknown = 0,
    Running = 1,
    Completed = 2,
    Failed = 3,
    Skipped = 4,
}

/// <summary>
/// Structured exit code carried by executions. Order of severity:
/// Completed(0) &lt; Unknown(1) &lt; Running(2) &lt; Stopped(3) &lt; Failed(4).
/// Deriving an exit status keeps the most severe one, like Spring's <c>ExitStatus.derive</c>.
/// </summary>
public sealed class ExitStatus : IEquatable<ExitStatus>, IComparable<ExitStatus>
{
    public const int CompletedOrder = 0;
    public const int UnknownOrder = 1;
    public const int RunningOrder = 2;
    public const int StoppedOrder = 3;
    public const int FailedOrder = 4;

    public ExitStatus(string code, string description = "")
    {
        ArgumentException.ThrowIfNullOrEmpty(code);
        Code = code;
        Description = description;
        Order = OrderOf(code);
    }

    private static int OrderOf(string code) => code switch
    {
        "COMPLETED" => CompletedOrder,
        "RUNNING" => RunningOrder,
        "STOPPED" => StoppedOrder,
        "FAILED" => FailedOrder,
        "REQUEUEING" => 3,
        _ => UnknownOrder,
    };

    public string Code { get; }
    public string Description { get; }
    public int Order { get; }

    public static ExitStatus Completed { get; } = new("COMPLETED");
    public static ExitStatus Failed { get; } = new("FAILED");
    public static ExitStatus Running { get; } = new("RUNNING");
    public static ExitStatus Stopped { get; } = new("STOPPED");
    public static ExitStatus Unknown { get; } = new("UNKNOWN");

    public bool IsCompleted => Code == "COMPLETED";
    public bool IsRunning => Code == "RUNNING";
    public bool IsFailed => Code == "FAILED";
    public bool IsStopped => Code == "STOPPED";
    public bool IsUnknown => Code == "UNKNOWN";

    /// <summary>Returns the more severe of the two, concatenating descriptions.</summary>
    public ExitStatus Derive(ExitStatus other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (Order >= other.Order)
        {
            return new ExitStatus(Code, string.IsNullOrEmpty(Description) ? other.Description : $"{Description}; {other.Description}");
        }

        return new ExitStatus(other.Code, string.IsNullOrEmpty(other.Description) ? Description : $"{other.Description}; {Description}");
    }

    public bool IsGreaterThan(ExitStatus other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Order > other.Order;
    }

    public ExitStatus WithDescription(string description) => new(Code, description);

    public bool Equals(ExitStatus? other) => other is not null && Code == other.Code && Description == other.Description;
    public override bool Equals(object? obj) => obj is ExitStatus e && Equals(e);
    public override int GetHashCode() => HashCode.Combine(Code, Description);
    public int CompareTo(ExitStatus? other) => other is null ? 1 : Order.CompareTo(other.Order);
    public override string ToString() => string.IsNullOrEmpty(Description) ? Code : $"{Code}: {Description}";
}