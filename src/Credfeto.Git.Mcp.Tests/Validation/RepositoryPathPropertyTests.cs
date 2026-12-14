using System;
using System.IO;
using System.Linq;
using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Validation;
using Credfeto.Git.Mcp.Validation.Exceptions;
using CsCheck;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Validation;

public sealed class RepositoryPathPropertyTests : TestBase
{
    private const string RESOLVE = nameof(RepositoryPath.Resolve);
    private const string RESOLVE_AT_REF = nameof(RepositoryPath.ResolveAtRef);
    private const string RESOLVE_PATTERN = nameof(RepositoryPath.ResolvePattern);
    private const string RESOLVE_PATTERN_AT_REF = nameof(RepositoryPath.ResolvePatternAtRef);

    private const string FIRST_NAME_CHARACTERS = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyzéü漢";
    private const string NAME_CHARACTERS = FIRST_NAME_CHARACTERS + " -.:";
    private const string GLOB_CHARACTERS = "*?[";
    private const string CONTROL_CHARACTERS_AND_BACKSLASH = "\0\u0001\t\n\r\u001b\u001f\u007f\\";
    private const string PATH_LIKE_CHARACTERS = "\0\t\n -./:?G[\\*aigt\u007fé";
    private const string WHITESPACE_CHARACTERS = " \t\n\r  ";
    private const string GIT_FOLDER = ".git";
    private const string PARENT = "..";

    // Sort order: ordinal
    private static readonly string[] UnusualNames = ["...", "..foo", ".gitignore", ".hidden", "a b", "a:b", "x-"];

    // Sort order: ordinal
    private static readonly string[] NormalisingPrefixes = ["", "./", "detour/../"];

    private static readonly Gen<string> Segment = Gen.Frequency(
        (
            4,
            Gen.Select(
                Gen.Char[FIRST_NAME_CHARACTERS],
                Gen.String[Gen.Char[NAME_CHARACTERS], 0, 12],
                static (first, rest) => first + rest
            )
        ),
        (1, OneOf(UnusualNames))
    );

    private static readonly Gen<string[]> Segments = Segment.Array[1, 5];

    private static readonly Gen<(string Expected, string Path)> DecoratedPath = Segments.SelectMany(static segments =>
        Gen.Select(Gen.Int[0, 3].Array[segments.Length], Gen.Bool, (decorations, trailingSlash) =>
            (Join(segments), Decorate(segments, decorations, trailingSlash))
        )
    );

    private static readonly Gen<string> GlobbedPath = Segments.SelectMany(static segments =>
        Gen.Select(
            Gen.Int[0, segments.Length - 1],
            Gen.Int[0, 100],
            Gen.Char[GLOB_CHARACTERS],
            (index, position, glob) => InsertIntoSegment(segments, index, position, glob)
        )
    );

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AValidPathResolvesToItsSegments(string method)
    {
        using TemporaryDirectory root = new();

        DecoratedPath.Sample(path =>
            Assert.Equal(expected: path.Expected, actual: Resolve(method: method, root: root.Path, path: path.Path))
        );
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AnAbsolutePathInsideTheRootResolvesToItsSegments(string method)
    {
        using TemporaryDirectory root = new();

        Segments.Sample(segments =>
            Assert.Equal(
                expected: Join(segments),
                actual: Resolve(method: method, root: root.Path, path: root.Path + "/" + Join(segments))
            )
        );
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AnyTextIsRefusedOrResolvesToASafePath(string method)
    {
        using TemporaryDirectory root = new();
        bool allowsGlobs = IsPattern(method);

        Gen.OneOf(Gen.String, Gen.String[Gen.Char[PATH_LIKE_CHARACTERS], 0, 16])
            .Sample(text =>
            {
                string? resolved = null;
                Exception? exception = Record.Exception(() =>
                    resolved = Resolve(method: method, root: root.Path, path: text)
                );

                if (exception is not null)
                {
                    Assert.IsType<InvalidRepositoryPathException>(exception);

                    return;
                }

                Assert.True(
                    resolved is not null && IsSafe(resolved: resolved, allowsGlobs: allowsGlobs),
                    userMessage: $"Resolved to an unsafe path: {resolved}"
                );
            });
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AnOptionOrPathspecMagicIsRefusedEvenAfterNormalising(string method)
    {
        using TemporaryDirectory root = new();

        Gen.Select(OneOf(NormalisingPrefixes), Gen.Char["-:"], Segments, static (prefix, lead, segments) =>
                prefix + lead + Join(segments)
            )
            .Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AControlCharacterOrBackslashAnywhereIsRefused(string method)
    {
        using TemporaryDirectory root = new();

        Segments
            .Select(Join)
            .SelectMany(static path =>
                Gen.Select(Gen.Int[0, path.Length], Gen.Char[CONTROL_CHARACTERS_AND_BACKSLASH], (position, character) =>
                    path.Insert(startIndex: position, value: character.ToString())
                )
            )
            .Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    public static void AGlobCharacterIsRefusedOutsideAPattern(string method)
    {
        using TemporaryDirectory root = new();

        GlobbedPath.Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AGlobCharacterIsKeptInAPattern(string method)
    {
        using TemporaryDirectory root = new();

        GlobbedPath.Sample(path =>
            Assert.Equal(expected: path, actual: Resolve(method: method, root: root.Path, path: path))
        );
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AParentThatEscapesTheRootIsRefused(string method)
    {
        using TemporaryDirectory root = new();

        Gen.Select(Segments, Gen.Int[1, 3], Segment.Array[0, 3], static (head, extra, tail) =>
                string.Join(
                    separator: '/',
                    values: [.. head, .. Enumerable.Repeat(element: PARENT, count: head.Length + extra), .. tail]
                )
            )
            .Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AGitFolderInAnyCaseIsRefused(string method)
    {
        using TemporaryDirectory root = new();

        Gen.Select(
                Segment.Array[0, 3],
                Gen.Bool.Array[GIT_FOLDER.Length],
                Segment.Array[0, 3],
                static (head, upper, tail) => string.Join(separator: '/', values: [.. head, MixCase(upper), .. tail])
            )
            .Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AWhitespaceOnlyPathIsRefused(string method)
    {
        using TemporaryDirectory root = new();

        Gen.String[Gen.Char[WHITESPACE_CHARACTERS], 0, 8]
            .Sample(path => AssertRefused(method: method, root: root.Path, path: path));
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void NoPathIsRefused(string method)
    {
        using TemporaryDirectory root = new();

        AssertRefused(method: method, root: root.Path, path: null);
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_PATTERN)]
    public static void APathUnderASymlinkedFolderIsRefusedInTheWorkTree(string method)
    {
        using TemporaryDirectory directory = new();
        string root = CreateRootWithSymlinkedFolder(directory);

        Segments.Sample(segments => AssertRefused(method: method, root: root, path: "link/" + Join(segments)));
    }

    [Theory]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void APathUnderASymlinkedFolderIsAcceptedAtARef(string method)
    {
        using TemporaryDirectory directory = new();
        string root = CreateRootWithSymlinkedFolder(directory);

        Segments.Sample(segments =>
            Assert.Equal(
                expected: "link/" + Join(segments),
                actual: Resolve(method: method, root: root, path: "link/" + Join(segments))
            )
        );
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void APathUnderARealFolderResolvesToItsSegments(string method)
    {
        using TemporaryDirectory root = new();
        _ = Directory.CreateDirectory(root.Combine("real/inner"));

        Segments.Sample(segments =>
            Assert.Equal(
                expected: "real/inner/" + Join(segments),
                actual: Resolve(method: method, root: root.Path, path: "real/inner/" + Join(segments))
            )
        );
    }

    [Theory]
    [InlineData(RESOLVE)]
    [InlineData(RESOLVE_AT_REF)]
    [InlineData(RESOLVE_PATTERN)]
    [InlineData(RESOLVE_PATTERN_AT_REF)]
    public static void AFolderNameLongerThanTheFileSystemAllowsResolvesToItsSegments(string method)
    {
        using TemporaryDirectory root = new();

        Gen.Select(Gen.String[Gen.Char[FIRST_NAME_CHARACTERS], 256, 400], Segment, static (folder, name) =>
                folder + "/" + name
            )
            .Sample(path => Assert.Equal(expected: path, actual: Resolve(method: method, root: root.Path, path: path)));
    }

    private static string Resolve(string method, string root, string? path)
    {
        return method switch
        {
            RESOLVE => RepositoryPath.Resolve(repositoryRoot: root, path: path),
            RESOLVE_AT_REF => RepositoryPath.ResolveAtRef(repositoryRoot: root, path: path),
            RESOLVE_PATTERN => RepositoryPath.ResolvePattern(repositoryRoot: root, path: path),
            RESOLVE_PATTERN_AT_REF => RepositoryPath.ResolvePatternAtRef(repositoryRoot: root, path: path),
            _ => throw new ArgumentOutOfRangeException(
                paramName: nameof(method),
                actualValue: method,
                message: "Unknown method"
            ),
        };
    }

    private static void AssertRefused(string method, string root, string? path)
    {
        _ = Assert.Throws<InvalidRepositoryPathException>(() => Resolve(method: method, root: root, path: path));
    }

    private static bool IsPattern(string method)
    {
        return StringComparer.Ordinal.Equals(x: method, y: RESOLVE_PATTERN)
            || StringComparer.Ordinal.Equals(x: method, y: RESOLVE_PATTERN_AT_REF);
    }

    private static bool IsSafe(string resolved, bool allowsGlobs)
    {
        return StringComparer.Ordinal.Equals(x: resolved, y: RepositoryPath.ROOT)
            || resolved is not ['/' or '-' or ':', ..]
                && !resolved.Any(character => IsUnsafeCharacter(character: character, allowsGlobs: allowsGlobs))
                && resolved.Split('/').All(IsSafeComponent);
    }

    private static bool IsUnsafeCharacter(char character, bool allowsGlobs)
    {
        return character < ' '
            || character == '\u007f'
            || character == '\\'
            || !allowsGlobs && GLOB_CHARACTERS.Contains(character, StringComparison.Ordinal);
    }

    private static bool IsSafeComponent(string component)
    {
        return component.Length != 0
            && !StringComparer.Ordinal.Equals(x: component, y: ".")
            && !StringComparer.Ordinal.Equals(x: component, y: PARENT)
            && !StringComparer.OrdinalIgnoreCase.Equals(x: component, y: GIT_FOLDER);
    }

    private static Gen<string> OneOf(string[] values)
    {
        return Gen.Int[0, values.Length - 1].Select(index => values[index]);
    }

    private static string Join(string[] segments)
    {
        return string.Join(separator: '/', value: segments);
    }

    // 1 and 2 add a step that path normalisation removes again; 3 doubles the separator, which only makes sense
    // after the first segment, as a leading '/' would make the path absolute
    private static string Decorate(string[] segments, int[] decorations, bool trailingSlash)
    {
        string path = string.Join(
            separator: '/',
            values: segments.Select(
                (segment, index) =>
                    decorations[index] switch
                    {
                        1 => "./",
                        2 => "detour/../",
                        3 when index > 0 => "/",
                        _ => string.Empty,
                    } + segment
            )
        );

        return trailingSlash ? path + "/" : path;
    }

    private static string InsertIntoSegment(string[] segments, int index, int position, char glob)
    {
        string[] globbed = [.. segments];
        globbed[index] = globbed[index]
            .Insert(startIndex: position % (globbed[index].Length + 1), value: glob.ToString());

        return Join(globbed);
    }

    private static string MixCase(bool[] upper)
    {
        return string.Concat(
            GIT_FOLDER.Select((character, index) => upper[index] ? char.ToUpperInvariant(character) : character)
        );
    }

    private static string CreateRootWithSymlinkedFolder(TemporaryDirectory directory)
    {
        string root = directory.Combine("repo");
        string outside = directory.Combine("outside");
        _ = Directory.CreateDirectory(root);
        _ = Directory.CreateDirectory(outside);
        _ = Directory.CreateSymbolicLink(path: Path.Combine(path1: root, path2: "link"), pathToTarget: outside);

        return root;
    }
}
