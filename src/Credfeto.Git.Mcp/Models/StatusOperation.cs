using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// A rebase or merge that has stopped part way. Step and Total count the rebase's commits, Onto is the commit being
// rebased onto, Branch is the branch being rebased (null when it was a detached HEAD) and MergeHead is the commit being
// merged. A value git left in a shape that could not be trusted is left out
[DebuggerDisplay("{Kind} {Step}/{Total}")]
public sealed record StatusOperation(
    string Kind,
    int? Step,
    int? Total,
    string? Onto,
    string? Branch,
    string? MergeHead
);
