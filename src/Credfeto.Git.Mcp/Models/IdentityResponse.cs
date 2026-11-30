using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// The effective values git would use; null where the key is not set. The signing key itself is never returned
[DebuggerDisplay("{Name} <{Email}>")]
public sealed record IdentityResponse(
    string? Name,
    string? Email,
    bool SigningKeySet,
    bool? GpgSign,
    string? HooksPath
);
