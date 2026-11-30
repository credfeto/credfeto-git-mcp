using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Content is set for a text file up to the inline cap; above it File names where the content was written. Neither is
// set for a binary file
[DebuggerDisplay("{Path}: {Size} bytes, Binary={Binary}")]
public sealed record ShowFileResponse(string Path, long Size, bool Binary, string? Content, string? File);
