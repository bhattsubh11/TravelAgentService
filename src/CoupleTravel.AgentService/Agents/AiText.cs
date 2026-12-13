using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CoupleTravel.AgentService.Agents;

internal static class AiText
{
    // Keeps non-English letters short. The result is a chat message, never HTML.
    private static readonly JsonSerializerOptions Prompt = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, Prompt);
    public static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web) ?? throw new JsonException("Empty answer.");

    // A form for comparison: lower case, no Latin accents, and one space between words.
    public static string Key(string text)
    {
        var key = new StringBuilder(text.Length);
        var latin = false;
        foreach (var c in text.Normalize(NormalizationForm.FormKD))
        {
            var mark = CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
            if (mark && latin) continue;
            // Marks of other scripts are part of the word. Latin letters end before U+0250.
            if (char.IsLetterOrDigit(c) || mark) { key.Append(char.ToLowerInvariant(c)); latin = c < 'ɐ'; }
            else if (key.Length > 0 && key[^1] != ' ') key.Append(' ');
        }
        return key.ToString().TrimEnd().Normalize(NormalizationForm.FormC);
    }

    // True when the words of the second key stand together in the first key.
    public static bool HasWords(string key, string words) =>
        words.Length > 0 && $" {key} ".Contains($" {words} ", StringComparison.Ordinal);
}
