using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// What a pop did. Status is popped, when the entry was applied and removed, or conflict, when it was applied with
// conflicts: the entry is then kept in the stash, and the response has the files left unmerged, git's exit code and
// the path of a file holding git's output
[DebuggerDisplay("Status={Status}, Entry={Entry}")]
public sealed record StashPopResponse(
    string Status,
    StashEntry Entry,
    IReadOnlyList<string>? ConflictedFiles,
    bool? Truncated,
    string? FullListFile,
    int? ExitCode,
    string? OutputFile
);
