using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Json;
using Credfeto.Git.Mcp.Models;
using Credfeto.Git.Mcp.Tools.Exceptions;
using Credfeto.Git.Mcp.Validation;
using Credfeto.Git.Mcp.Validation.Exceptions;

namespace Credfeto.Git.Mcp.Tools;

public sealed class ShowFileTool : GitTool
{
    public const int MAXIMUM_INLINE_BYTES = 64 * 1024;
    public const string CONTENT_FILE = "show_file.txt";

    // How far git itself looks for a NUL byte when it decides whether a file is binary
    private const int BINARY_CHECK_BYTES = 8000;

    private static readonly SchemaProperty Ref = new(Name: "ref", Description: ToolDescriptions.REF, Required: true);

    private static readonly SchemaProperty FilePath = new(
        Name: "path",
        Description: ToolDescriptions.PATH_AT_REF,
        Required: true
    );

    private readonly ToolContext _context;

    public ShowFileTool(ToolContext context)
        : base(
            name: ToolNames.SHOW_FILE,
            title: "Git show file",
            description: "The content of a file as it is at a ref, such as COVERAGE.md at origin/main. Text up to 64 KiB is returned inline; larger text is written to a file whose path is returned. A binary file is reported with its size and its content is not returned. No textconv or other filters are applied",
            schema: [Ref, FilePath],
            hints: ToolHints.LocalReadOnly
        )
    {
        this._context = context;
    }

    protected override async ValueTask<string> ExecuteAsync(
        ToolArguments arguments,
        CancellationToken cancellationToken
    )
    {
        string path = RepositoryPath.ResolveAtRef(
            repositoryRoot: this._context.RepositoryRoot,
            path: arguments.GetText(FilePath)
        );

        if (StringComparer.Ordinal.Equals(x: path, y: RepositoryPath.ROOT))
        {
            throw new InvalidRepositoryPathException();
        }

        string commit = await Revisions.ResolveCommitAsync(
            context: this._context,
            revision: arguments.GetText(Ref),
            cancellationToken: cancellationToken
        );
        await this.RequireFileAsync(commit: commit, path: path, cancellationToken: cancellationToken);

        // cat-file blob writes the stored bytes: no textconv, smudge or end-of-line filters
        string file = await this._context.RunToFileCheckedAsync(
            operation: ToolNames.SHOW_FILE,
            arguments: ["cat-file", "blob", Revisions.ObjectName(commit: commit, path: path)],
            fileName: CONTENT_FILE,
            cancellationToken: cancellationToken
        );

        ShowFileResponse response = await ReadAsync(path: path, file: file, cancellationToken: cancellationToken);

        return JsonSerializer.Serialize(value: response, jsonTypeInfo: GitMcpJsonContext.Default.ShowFileResponse);
    }

    private async ValueTask RequireFileAsync(string commit, string path, CancellationToken cancellationToken)
    {
        string type = await Revisions.ObjectTypeAsync(
            context: this._context,
            commit: commit,
            path: path,
            cancellationToken: cancellationToken
        ) ?? throw new ToolFailedException(Revisions.PATH_MISSING);

        if (!StringComparer.Ordinal.Equals(x: type, y: "blob"))
        {
            throw new ToolFailedException("The path is not a file at the ref");
        }
    }

    private static async ValueTask<ShowFileResponse> ReadAsync(
        string path,
        string file,
        CancellationToken cancellationToken
    )
    {
        long size = new FileInfo(file).Length;
        bool inline = size <= MAXIMUM_INLINE_BYTES;
        byte[] start = await ReadStartAsync(
            file: file,
            count: inline ? (int)size : BINARY_CHECK_BYTES,
            cancellationToken: cancellationToken
        );
        bool binary = start
            .AsSpan(start: 0, length: Math.Min(val1: start.Length, val2: BINARY_CHECK_BYTES))
            .Contains((byte)0);

        if (binary || inline)
        {
            // Nothing to point the caller at: the content is either returned here or not returned at all
            File.Delete(file);

            return new(
                Path: path,
                Size: size,
                Binary: binary,
                Content: binary ? null : Encoding.UTF8.GetString(start),
                File: null
            );
        }

        return new(Path: path, Size: size, Binary: false, Content: null, File: file);
    }

    private static async ValueTask<byte[]> ReadStartAsync(string file, int count, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        await using FileStream stream = new(
            path: file,
            mode: FileMode.Open,
            access: FileAccess.Read,
            share: FileShare.Read
        );
        int read = await stream.ReadAtLeastAsync(
            buffer: buffer,
            minimumBytes: count,
            throwOnEndOfStream: false,
            cancellationToken: cancellationToken
        );

        return read == count ? buffer : buffer[..read];
    }
}
