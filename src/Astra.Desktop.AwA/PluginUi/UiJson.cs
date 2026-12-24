using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.Plugins.V2;

namespace Astra.Desktop.PluginUi;

/// <summary>Reads the JSON of a view tree. Everything in it is a plugin's: a value of the wrong type reads as missing.</summary>
internal static class UiJson
{
    /// <summary>A node's props.</summary>
    public static JsonObject Props(JsonObject node) => node["props"] as JsonObject ?? [];

    /// <summary>A node's child nodes.</summary>
    public static IEnumerable<JsonObject> Children(JsonObject node) => Objects(node["children"]);

    /// <summary>A string (or a number as text).</summary>
    public static string? S(this JsonObject p, string key) => p[key] is JsonValue v && v.GetValueKind() is JsonValueKind.String or JsonValueKind.Number ? v.ToString() : null;

    /// <summary>A number, NaN when it is not one.</summary>
    public static double N(this JsonObject p, string key) => Num(p[key]);

    /// <summary>A number or null.</summary>
    public static double? Maybe(this JsonObject p, string key) => Num(p[key]) is var n && double.IsNaN(n) ? null : n;

    /// <summary>Whether it is true.</summary>
    public static bool B(this JsonObject p, string key) => p[key] is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    /// <summary>Whether it is there and not false.</summary>
    public static bool NotFalse(this JsonObject p, string key) => p[key] is not JsonValue v || v.GetValueKind() != JsonValueKind.False;

    /// <summary>Whether the event prop is set (the host turns every action into an object).</summary>
    public static bool Has(this JsonObject p, string key) => p[key] is JsonObject;

    /// <summary>Any JSON as a number, NaN when it is not one.</summary>
    public static double Num(JsonNode? n) => PluginUiProtocol.ToDouble(n);

    /// <summary>The objects of a list.</summary>
    public static IEnumerable<JsonObject> Objects(JsonNode? list) => (list as JsonArray ?? []).OfType<JsonObject>();

    /// <summary>The items of a list as text.</summary>
    public static List<string> Strings(JsonNode? list) => [.. (list as JsonArray ?? []).Select(x => x?.ToString() ?? "")];

    /// <summary>Texts as a JSON list.</summary>
    public static JsonArray List(IEnumerable<string> items) => new([.. items.Select(x => (JsonNode?)JsonValue.Create(x))]);

    /// <summary>A height token or a number of pixels.</summary>
    public static double Size(JsonNode? v, double fallback)
    {
        if (v is JsonValue n && n.TryGetValue<double>(out var d) && double.IsFinite(d)) return Math.Clamp(d, 0, 4000);
        return (v as JsonValue)?.ToString() switch { "xs" => 120, "sm" => 160, "md" => 240, "lg" => 320, "xl" => 420, _ => fallback };
    }
}
