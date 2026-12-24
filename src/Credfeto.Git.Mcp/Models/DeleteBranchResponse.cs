using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The local branch that was deleted and the commit it was on, so it can be recreated from the sha. MergeCheck names the
// check that showed a branch with unpushed commits was already on origin/main under rewritten shas, and is null when
// every commit was on a remote
[DebuggerDisplay("Branch={Branch}, Sha={Sha}, MergeCheck={MergeCheck}")]
public sealed record DeleteBranchResponse(string Branch, string Sha, string? MergeCheck);
