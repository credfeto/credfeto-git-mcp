using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("{Name} {Sha}")]
public sealed record RemoteBranch(string Name, string Sha);
