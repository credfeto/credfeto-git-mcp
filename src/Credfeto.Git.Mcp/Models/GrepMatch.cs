using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Line and Text are null when only the matching files were asked for
[DebuggerDisplay("{Path}:{Line}")]
public sealed record GrepMatch(string Path, int? Line, string? Text);
