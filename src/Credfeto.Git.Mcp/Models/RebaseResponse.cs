using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Git.Mcp.Models;

// Where a rebase got to. Status is up_to_date, rebased, conflict or aborted. PushNeedsLease is set when rebased and says
// origin already has the branch, so only a push with force_with_lease can replace it. A conflict has the files left
// unmerged (none when a hook or an empty commit stopped it), the step of the total it stopped at, the original commit
// being replayed (REBASE_HEAD, when it stopped applying one), and git's exit code and output; the rebase is left in
// progress for rebase_continue or rebase_abort
[DebuggerDisplay("Status={Status}, Branch={Branch}, Head={Head}, Step={Step}, Total={Total}")]
public sealed record RebaseResponse(
    string Status,
    string? Branch,
    string Head,
    bool? PushNeedsLease,
    IReadOnlyList<string>? ConflictedFiles,
    bool? Truncated,
    string? FullListFile,
    int? Step,
    int? Total,
    string? Replaying,
    int? ExitCode,
    string? OutputFile
);
