using System.Diagnostics;

namespace Bifrost.Testing;

/// <summary>
/// Detects a usable container engine (Podman or Docker) for Testcontainers fixtures.
/// Cached after the first probe; engines are checked once per test session.
/// </summary>
public static class ContainerEngine
{
    private static bool? _available;

    /// <summary>True when a container engine responds on this machine.</summary>
    public static bool IsAvailable
    {
        get
        {
            if (_available is null)
            {
                foreach (string candidate in Candidates())
                {
                    if (Probe(candidate))
                    {
                        _available = true;
                        return true;
                    }
                }

                _available = false;
            }

            return _available.Value;
        }
    }

    /// <summary>Skips the current test when no container engine is available.</summary>
    public static void SkipWhenUnavailable(string reason = "no container engine (podman/docker) on this machine")
        => TUnit.Core.Skip.When(!IsAvailable, reason);

    /// <summary>
    /// PATH names first, then the standard Windows install locations: Podman is installed per-user
    /// under AppData and often absent from a non-interactive PATH, Docker Desktop ships in Program Files.
    /// </summary>
    private static IEnumerable<string> Candidates()
    {
        yield return "podman";
        yield return "docker";

        if (OperatingSystem.IsWindows())
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            foreach (string path in new[]
            {
                Path.Combine(localAppData, "Programs", "Podman", "podman.exe"),
                Path.Combine(programFiles, "Podman", "podman.exe"),
                Path.Combine(programFiles, "Docker", "Docker", "resources", "bin", "docker.exe"),
            })
            {
                if (File.Exists(path))
                {
                    yield return path;
                }
            }
        }
    }

    private static bool Probe(string executable)
    {
        try
        {
            using Process process = new();
            process.StartInfo = new ProcessStartInfo
            {
                FileName = executable,
                ArgumentList = { "version" },
                // No output redirection: redirected stdio needs named pipes, which are blocked
                // under the Windows sandbox; inheriting stdio keeps the exit code readable.
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            if (!process.Start())
            {
                return false;
            }

            bool exited = process.WaitForExit(15_000);
            if (!exited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    return false;
                }

                return false;
            }

            return process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
