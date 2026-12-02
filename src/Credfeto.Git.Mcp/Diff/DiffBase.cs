namespace Credfeto.Git.Mcp.Diff;

public static class DiffBase
{
    public const string MAIN = "main";
    public const string STAGED = "staged";
    public const string UNSTAGED = "unstaged";
    public const string HEAD = "head";
    public const string REF = "ref";

    public static readonly string[] All = [MAIN, STAGED, UNSTAGED, HEAD, REF];
}
