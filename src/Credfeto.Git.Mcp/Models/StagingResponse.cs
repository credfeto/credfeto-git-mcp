using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("Changes={ChangeCount}")]
public sealed record StagingResponse(
    int ChangeCount,
    IReadOnlyList<PathChange> Changes,
    bool Truncated,
    string? FullListFile
);
