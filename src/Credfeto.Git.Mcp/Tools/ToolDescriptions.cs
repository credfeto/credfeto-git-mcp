namespace Credfeto.Git.Mcp.Tools;

// Parameter descriptions several tools share, so each kind of value is described the same way everywhere
public static class ToolDescriptions
{
    public const string REF =
        "A ref: HEAD, HEAD~N (N from 1 to 100), a commit sha (7 to 40 hex characters), a branch, tag or remote-tracking ref name such as origin/main, or a pseudo-ref such as REBASE_HEAD, ORIG_HEAD, MERGE_HEAD or FETCH_HEAD";

    public const string PATH_AT_REF =
        "A path relative to the repository root, as it is at the ref (it need not exist in the work tree)";

    public const string FULL_LIST = "; when there are more, the full list is written to a file whose path is returned";
}
