using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Committed is false when git or a hook refused the commit: Sha and the file list are then null, and ExitCode and
// OutputFile say why. When the hooks ran past the commit timeout, git was stopped: TimedOut is true, ElapsedSeconds
// says how long it ran, ExitCode is null and OutputFile holds what the hooks and git wrote until then. HookChangedFiles
// lists the tracked files that gained unstaged changes during the run either way
[DebuggerDisplay("Committed={Committed}, Sha={Sha}, ExitCode={ExitCode}, TimedOut={TimedOut}")]
public sealed record CommitResponse(
    bool Committed,
    string? Sha,
    int? FileCount,
    IReadOnlyList<string>? Files,
    bool? Truncated,
    string? FullListFile,
    int? ExitCode,
    string? OutputFile,
    bool? TimedOut,
    int? ElapsedSeconds,
    IReadOnlyList<string> HookChangedFiles
);
