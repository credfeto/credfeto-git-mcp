using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Git.Mcp.Tools;

// Hand-built JSON schemas with additionalProperties false: no reflection, and nothing a tool does not declare
public static class ToolSchema
{
    public static JsonElement Create(IReadOnlyList<SchemaProperty> properties)
    {
        ArrayBufferWriter<byte> buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(propertyName: "type", value: "object");
            writer.WriteStartObject("properties");

            foreach (SchemaProperty property in properties)
            {
                WriteProperty(writer: writer, property: property);
            }

            writer.WriteEndObject();
            WriteRequired(writer: writer, properties: properties);
            writer.WriteBoolean(propertyName: "additionalProperties", value: false);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory);

        return document.RootElement.Clone();
    }

    private static void WriteRequired(Utf8JsonWriter writer, IReadOnlyList<SchemaProperty> properties)
    {
        string[] required =
        [
            .. properties.Where(static property => property.Required).Select(static property => property.Name),
        ];

        if (required.Length == 0)
        {
            return;
        }

        writer.WriteStartArray("required");

        foreach (string name in required)
        {
            writer.WriteStringValue(name);
        }

        writer.WriteEndArray();
    }

    private static void WriteProperty(Utf8JsonWriter writer, SchemaProperty property)
    {
        writer.WriteStartObject(property.Name);
        writer.WriteString(propertyName: "type", value: TypeName(property));
        writer.WriteString(propertyName: "description", value: property.Description);

        if (property.WholeNumber)
        {
            WriteWholeNumber(writer: writer, property: property);
        }
        else if (property.Boolean)
        {
            writer.WriteBoolean(propertyName: "default", value: property.DefaultBoolean);
        }
        else if (property.StringList)
        {
            WriteStringList(writer: writer, property: property);
        }
        else
        {
            WriteChoice(writer: writer, property: property);
        }

        writer.WriteEndObject();
    }

    private static string TypeName(SchemaProperty property)
    {
        if (property.WholeNumber)
        {
            return "integer";
        }

        if (property.StringList)
        {
            return "array";
        }

        return property.Boolean ? "boolean" : "string";
    }

    private static void WriteStringList(Utf8JsonWriter writer, SchemaProperty property)
    {
        writer.WriteStartObject("items");
        writer.WriteString(propertyName: "type", value: "string");
        writer.WriteEndObject();
        writer.WriteNumber(propertyName: "minItems", value: property.Minimum);
        writer.WriteNumber(propertyName: "maxItems", value: property.Maximum);
    }

    private static void WriteWholeNumber(Utf8JsonWriter writer, SchemaProperty property)
    {
        writer.WriteNumber(propertyName: "minimum", value: property.Minimum);
        writer.WriteNumber(propertyName: "maximum", value: property.Maximum);

        if (property.DefaultNumber is { } defaultNumber)
        {
            writer.WriteNumber(propertyName: "default", value: defaultNumber);
        }
    }

    private static void WriteChoice(Utf8JsonWriter writer, SchemaProperty property)
    {
        if (property.Values is not null)
        {
            writer.WriteStartArray("enum");

            foreach (string value in property.Values)
            {
                writer.WriteStringValue(value);
            }

            writer.WriteEndArray();
        }

        if (property.DefaultValue is not null)
        {
            writer.WriteString(propertyName: "default", value: property.DefaultValue);
        }
    }
}
