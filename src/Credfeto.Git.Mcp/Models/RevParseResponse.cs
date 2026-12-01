using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("{Sha}")]
public sealed record RevParseResponse(string Sha, string ShortSha);
