using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Result is null when the patch was only checked
[DebuggerDisplay("CheckOnly={CheckOnly}, Applies={Applies}, Files={Files.Count}")]
public sealed record ApplyResponse(
    bool CheckOnly,
    bool Index,
    bool Applies,
    IReadOnlyList<string> Files,
    string? ErrorFile,
    StagingResponse? Result
);
