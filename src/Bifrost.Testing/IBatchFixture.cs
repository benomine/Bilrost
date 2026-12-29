namespace Bifrost.Testing;

/// <summary>
/// Contract every Bifrost test fixture exposes: a harness plus availability, so that
/// container-backed fixtures can report "no engine on this machine" and tests skip cleanly.
/// </summary>
public interface IBatchFixture
{
    /// <summary>False when the fixture cannot run (no container engine): tests must skip, not fail.</summary>
    bool Available { get; }

    /// <summary>The harness with its schema prepared.</summary>
    BatchHarness Harness { get; }
}
