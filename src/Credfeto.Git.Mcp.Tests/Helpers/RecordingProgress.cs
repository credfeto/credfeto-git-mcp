using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Git.Mcp.Tools;

namespace Credfeto.Git.Mcp.Tests.Helpers;

// Keeps every progress message a tool sends, and fails the call once it has seen as many as it was told to allow
internal sealed class RecordingProgress : IToolProgress
{
    private readonly int _allowed;
    private readonly ConcurrentQueue<string> _messages = new();

    public RecordingProgress(int allowed = int.MaxValue)
    {
        this._allowed = allowed;
    }

    public IReadOnlyList<string> Messages => [.. this._messages];

    public ValueTask ReportAsync(string message, CancellationToken cancellationToken)
    {
        if (this._messages.Count >= this._allowed)
        {
            throw new InvalidOperationException("The client has gone");
        }

        this._messages.Enqueue(message);

        return ValueTask.CompletedTask;
    }
}
