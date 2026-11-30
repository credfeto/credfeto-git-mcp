using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Host and Owner are null when origin is a local path. Owner holds every folder above the repository, so a nested
// group such as group/subgroup is kept whole
[DebuggerDisplay("{Host}/{Owner}/{Repository}")]
public sealed record OriginResponse(string? Host, string? Owner, string Repository);
