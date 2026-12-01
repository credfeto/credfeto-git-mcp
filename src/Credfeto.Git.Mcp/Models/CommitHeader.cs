using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

[DebuggerDisplay("{Sha}: {Subject}")]
public sealed record CommitHeader(
    string Sha,
    string Author,
    string Date,
    string Signature,
    string Subject,
    string? Body
);
