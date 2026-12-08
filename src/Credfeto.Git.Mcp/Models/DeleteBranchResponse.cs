using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The local branch that was deleted and the commit it was on, so it can be recreated from the sha
[DebuggerDisplay("Branch={Branch}, Sha={Sha}")]
public sealed record DeleteBranchResponse(string Branch, string Sha);
