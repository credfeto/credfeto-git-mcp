using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Ahead and Behind count the commits on head and not on base, and on base and not on head. MergeBase is null when the
// two have no common history
[DebuggerDisplay("{Base}...{Head}: ahead {Ahead}, behind {Behind}")]
public sealed record CompareResponse(
    string Base,
    string Head,
    string BaseSha,
    string HeadSha,
    int Ahead,
    int Behind,
    string? MergeBase,
    bool Merged
);
