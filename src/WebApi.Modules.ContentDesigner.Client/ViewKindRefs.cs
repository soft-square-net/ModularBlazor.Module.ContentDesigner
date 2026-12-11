using System.Text.Json;
using System.Text.Json.Serialization;

namespace soft.square.net.WebApi.Modules.ContentDesigner.Client;

// NSwag turns a nullable enum reference (OpenAPI 3.1 "oneOf: [null, ViewKind]") into an empty class: ViewDesign.inheritsFrom
// becomes InheritsFrom, ViewDesign.base Base, ViewDesign.mode Mode, ForkRequest.from From and DesignProblem.view View, and
// their JSON value, a string such as "Mobile", would not deserialize. These partials give the classes the value they name
// and read and write it as that string.

/// <summary>The view a view inherits from (<see cref="ViewDesign.InheritsFrom"/>).</summary>
[JsonConverter(typeof(ViewKindRefConverter<InheritsFrom>))]
public partial class InheritsFrom : IViewKindRef
{
    public ViewKind Value { get; set; }

    public static InheritsFrom Of(ViewKind view) => new() { Value = view };
}

/// <summary>The view a problem is about (<see cref="DesignProblem.View"/>); null on the problem for the whole design.</summary>
[JsonConverter(typeof(ViewKindRefConverter<View>))]
public partial class View : IViewKindRef
{
    public ViewKind Value { get; set; }
}

/// <summary>The view a view is Linked to or was copied from (<see cref="ViewDesign.Base"/>, views schema 2).</summary>
[JsonConverter(typeof(ViewKindRefConverter<Base>))]
public partial class Base : IViewKindRef
{
    public ViewKind Value { get; set; }

    public static Base Of(ViewKind view) => new() { Value = view };
}

/// <summary>The view to copy (<see cref="ForkRequest.From"/>); null: the view it is Linked to.</summary>
[JsonConverter(typeof(ViewKindRefConverter<From>))]
public partial class From : IViewKindRef
{
    public ViewKind Value { get; set; }

    public static From Of(ViewKind view) => new() { Value = view };
}

/// <summary>Whether a view is Linked or has its Own copy (<see cref="ViewDesign.Mode"/>, views schema 2).</summary>
[JsonConverter(typeof(ViewModeRefConverter))]
public partial class Mode
{
    public ViewMode Value { get; set; }

    public static Mode Of(ViewMode mode) => new() { Value = mode };
}

/// <summary>Reads and writes a view mode as its name ("Linked", "Own").</summary>
public sealed class ViewModeRefConverter : JsonConverter<Mode>
{
    public override Mode? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String && Enum.TryParse<ViewMode>(reader.GetString(), ignoreCase: true, out var mode) && Enum.IsDefined(mode))
            return new Mode { Value = mode };
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number) && Enum.IsDefined((ViewMode)number))
            return new Mode { Value = (ViewMode)number };
        throw new JsonException($"'{(reader.TokenType == JsonTokenType.String ? reader.GetString() : reader.TokenType.ToString())}' is not a view mode.");
    }

    public override void Write(Utf8JsonWriter writer, Mode value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value.ToString());
}

public interface IViewKindRef
{
    ViewKind Value { get; set; }
}

/// <summary>Reads and writes a view reference as its name ("Mobile").</summary>
public sealed class ViewKindRefConverter<T> : JsonConverter<T> where T : class, IViewKindRef, new()
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String && Enum.TryParse<ViewKind>(reader.GetString(), ignoreCase: true, out var view))
            return new T { Value = view };
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var number) && Enum.IsDefined((ViewKind)number))
            return new T { Value = (ViewKind)number };
        throw new JsonException($"'{(reader.TokenType == JsonTokenType.String ? reader.GetString() : reader.TokenType.ToString())}' is not a view.");
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.Value.ToString());
}

public partial class ContentDesignerClient
{
    /// <summary>Enums travel by name, as the API writes them (ViewKind lists in ApplyRequest, CheckRequest, ...).</summary>
    static partial void UpdateJsonSerializerSettings(JsonSerializerOptions settings) =>
        settings.Converters.Add(new JsonStringEnumConverter());
}
