using System.Text.Json;

namespace Otag;

internal static class JsonReading
{
    public static string? Text(this JsonElement e, string name) => e.Get(name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>A part of an object, or null when it is not there or empty.</summary>
    public static JsonElement? Get(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var value) && value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? value : null;

    public static bool Is(this JsonElement e, string name) => e.Get(name) is { ValueKind: JsonValueKind.True };
    public static IEnumerable<JsonElement> All(this JsonElement e, string name) => e.Get(name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
    public static IEnumerable<JsonProperty> Fields(this JsonElement e, string name) => e.Get(name) is { ValueKind: JsonValueKind.Object } o ? o.EnumerateObject() : [];
}
