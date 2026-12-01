using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("Remote={Remote}, Branches={BranchCount}")]
public sealed record BranchesResponse(
    bool Remote,
    int? Issue,
    int BranchCount,
    IReadOnlyList<BranchInfo> Branches,
    bool Truncated,
    string? FullListFile
);
