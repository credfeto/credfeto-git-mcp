using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Ahead and Behind are null when there is no upstream or the upstream is gone
[DebuggerDisplay("{Name} at {Sha}")]
public sealed record BranchInfo(
    string Name,
    string Sha,
    string? Upstream,
    int? Ahead,
    int? Behind,
    bool UpstreamGone,
    bool Current
);
