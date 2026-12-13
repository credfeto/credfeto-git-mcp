using System.Diagnostics;

namespace Credfeto.Git.Mcp.Git;

[DebuggerDisplay("ExitCode={ExitCode}, TimedOut={TimedOut}")]
public readonly record struct GitResult(int ExitCode, string Output, string Error)
{
    // git was stopped at its time limit: ExitCode is not git's, and Output and Error hold what it wrote until then
    public bool TimedOut { get; init; }

    public bool Succeeded => this.ExitCode == 0 && !this.TimedOut;
}
