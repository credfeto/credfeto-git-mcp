using Credfeto.Git.Mcp.Models;

namespace Credfeto.Git.Mcp.History;

// Reads git show -s with FORMAT: fields are split by the unit separator and the body, which can hold anything, is last
public static class CommitHeaderParser
{
    public const string FORMAT = "--format=%H%x1f%an%x1f%aI%x1f%G?%x1f%s%x1f%b";

    private const int FIELDS = 6;

    private static readonly char[] UnitSeparator = ['\u001f'];

    public static CommitHeader? Parse(string output)
    {
        string[] fields = output.Split(separator: UnitSeparator, count: FIELDS);

        if (fields.Length != FIELDS)
        {
            return null;
        }

        string body = fields[5].Trim('\n');

        return new(
            Sha: fields[0],
            Author: fields[1],
            Date: fields[2],
            Signature: fields[3],
            Subject: fields[4],
            Body: body.Length == 0 ? null : body
        );
    }
}
