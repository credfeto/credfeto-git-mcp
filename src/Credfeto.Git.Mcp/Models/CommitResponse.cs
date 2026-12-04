using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Committed is false when git or a hook refused the commit: Sha and the file list are then null, and ExitCode and
// OutputFile say why. HookChangedFiles lists the tracked files that gained unstaged changes during the run either way
[DebuggerDisplay("Committed={Committed}, Sha={Sha}, ExitCode={ExitCode}")]
public sealed record CommitResponse(
    bool Committed,
    string? Sha,
    int? FileCount,
    IReadOnlyList<string>? Files,
    bool? Truncated,
    string? FullListFile,
    int? ExitCode,
    string? OutputFile,
    IReadOnlyList<string> HookChangedFiles
);
