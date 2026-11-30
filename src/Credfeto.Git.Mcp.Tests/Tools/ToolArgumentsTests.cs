using Credfeto.Git.Mcp.Tests.Helpers;
using Credfeto.Git.Mcp.Tools;
using Credfeto.Git.Mcp.Tools.Exceptions;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Git.Mcp.Tests.Tools;

public sealed class ToolArgumentsTests : TestBase
{
    private static readonly SchemaProperty Flag = new(Name: "flag", Description: "A flag", Required: false)
    {
        Boolean = true,
        DefaultBoolean = true,
    };

    [Theory]
    [InlineData("{}", true)]
    [InlineData("""{"flag":null}""", true)]
    [InlineData("""{"flag":true}""", true)]
    [InlineData("""{"flag":false}""", false)]
    public static void BooleansAreReadOrDefaulted(string json, bool expected)
    {
        ToolArguments arguments = new(arguments: Arguments.Parse(json), schema: [Flag]);

        Assert.Equal(expected: expected, actual: arguments.GetBoolean(Flag));
    }

    [Theory]
    [InlineData("""{"flag":"true"}""")]
    [InlineData("""{"flag":1}""")]
    public static void ABooleanOfTheWrongKindIsRefused(string json)
    {
        ToolArguments arguments = new(arguments: Arguments.Parse(json), schema: [Flag]);

        ToolArgumentException exception = Assert.Throws<ToolArgumentException>(() => arguments.GetBoolean(Flag));

        Assert.Equal(expected: "Invalid value for flag; expected true or false", actual: exception.Message);
    }
}
