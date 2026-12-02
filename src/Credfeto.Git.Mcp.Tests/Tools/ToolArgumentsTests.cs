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

    private static readonly SchemaProperty Names = new(Name: "names", Description: "Some names", Required: false)
    {
        StringList = true,
        Minimum = 1,
        Maximum = 2,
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

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"names":null}""")]
    public static void AnAbsentListIsNull(string json)
    {
        ToolArguments arguments = new(arguments: Arguments.Parse(json), schema: [Names]);

        Assert.Null(arguments.GetTextList(Names));
    }

    [Fact]
    public static void AListOfStringsIsRead()
    {
        ToolArguments arguments = new(arguments: Arguments.Parse("""{"names":["a","b"]}"""), schema: [Names]);

        Assert.Equal(expected: ["a", "b"], actual: arguments.GetTextList(Names));
    }

    [Theory]
    [InlineData("""{"names":[]}""")]
    [InlineData("""{"names":["a","b","c"]}""")]
    [InlineData("""{"names":"a"}""")]
    [InlineData("""{"names":[1]}""")]
    [InlineData("""{"names":["a",null]}""")]
    [InlineData("""{"names":["a",["b"]]}""")]
    public static void AListOfTheWrongShapeIsRefused(string json)
    {
        ToolArguments arguments = new(arguments: Arguments.Parse(json), schema: [Names]);

        ToolArgumentException exception = Assert.Throws<ToolArgumentException>(() => arguments.GetTextList(Names));

        Assert.Equal(expected: "Invalid value for names; expected a list of 1 to 2 strings", actual: exception.Message);
    }
}
