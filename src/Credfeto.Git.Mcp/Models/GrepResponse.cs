using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Sha is the commit searched, or null when the tracked files in the work tree were searched. Mode is files (one entry
// per matching file) or lines (one entry per matching line)
[DebuggerDisplay("{Mode}: {MatchCount} matches")]
public sealed record GrepResponse(
    string? Sha,
    string Pattern,
    string Mode,
    int MatchCount,
    IReadOnlyList<GrepMatch> Matches,
    bool Truncated,
    string? FullListFile
);
