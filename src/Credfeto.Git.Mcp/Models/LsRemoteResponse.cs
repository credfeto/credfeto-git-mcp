using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("{Remote}: {BranchCount} branches")]
public sealed record LsRemoteResponse(
    string Remote,
    int BranchCount,
    IReadOnlyList<RemoteBranch> Branches,
    bool Truncated,
    string? FullListFile
);
