using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Hestia.Mcp;

/// <summary>
/// Makes the answer of Hestia small enough for the context of a local model: without empty values and fields that only
/// the screens use, with long texts cut, and with a limit for the whole result.
/// </summary>
public static class ToolResult
{
    public const int MaxCharacters = 24_000;
    public const int MaxText = 1_500;

    /// <summary>The text limit when the tool reads one thing, for example one document with its OCR text.</summary>
    public const int MaxTextOfOne = 16_000;

    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly HashSet<string> ScreenFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "color", "link", "sortOrder", "createdAt", "updatedAt", "generatedAt", "checkedAt", "raisedAt", "alertId", "categoryLocked",
        "flowLocked", "transferChecked", "builtInReason", "isFallback", "ruleCount", "sha256", "accountId", "hidden", "hasPreviousPage"
    };

    public static string Of(DateOnly today, JsonNode? result, int maxText = MaxText)
    {
        var text = new JsonObject
        {
            ["today"] = today.ToString("yyyy-MM-dd dddd", CultureInfo.InvariantCulture),
            ["result"] = Trim(result, maxText, top: true)
        }.ToJsonString(Json);
        return text.Length <= MaxCharacters
            ? text
            : $"{Cut(text, MaxCharacters)}\n[This result is cut: it was too long. Ask for a shorter period, a filter, or a smaller page.]";
    }

    private static JsonNode? Trim(JsonNode? node, int maxText, bool top = false)
    {
        switch (node)
        {
            case JsonObject source:
                var kept = new JsonObject();
                foreach (var (name, value) in source)
                {
                    // An empty list at the top is an answer ("no tasks"); deeper down it is only noise.
                    if (value is null || ScreenFields.Contains(name) || (!top && value is JsonArray { Count: 0 } or JsonObject { Count: 0 }))
                    {
                        continue;
                    }
                    kept[name] = Trim(value, maxText);
                }
                return kept;
            case JsonArray source:
                return new JsonArray([.. source.Select(item => Trim(item, maxText))]);
            case JsonValue value when value.TryGetValue<string>(out var text) && text.Length > maxText:
                return $"{Cut(text, maxText)} [cut: {text.Length - maxText} more characters]";
            default:
                return node?.DeepClone();
        }
    }

    /// <summary>The start of a text, never half of a surrogate pair.</summary>
    private static string Cut(string text, int length) => text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
}
