using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace RoboClerk.Redmine
{
    internal sealed record RedmineExplanation(string Text, bool Applies);

    internal sealed class RedmineFieldValue(object value)
    {
        public string Warning { get; private set; }

        public string ReadText()
        {
            if (value is not JsonElement { ValueKind: JsonValueKind.Array } array)
            {
                return ReadSingleValue("a single text value");
            }

            var selections = array.EnumerateArray().Where(item => item.ValueKind != JsonValueKind.Null).ToArray();
            if (selections.Any(item => !IsScalar(item.ValueKind)))
            {
                throw InvalidValue("a list of text selections", "a list with a non-scalar element");
            }

            Warning = "returned a multi-select list. Using comma-separated text.";
            return string.Join(", ", selections.Select(item => item.ToString()));
        }

        public string ReadSingleValue(string expected)
        {
            return value switch
            {
                JsonElement element when IsScalar(element.ValueKind) => element.ToString(),
                DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                string or int or bool => value.ToString(),
                _ => throw InvalidValue(expected)
            };
        }

        public string ReadSingleText(string expected) => value switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => throw InvalidValue(expected)
        };

        public int? ReadRiskScore()
        {
            const string expected = "a single risk score, such as \"3\" or \"3-High\"";
            string text = ReadSingleValue(expected);
            if (text.Length == 0)
            {
                return null;
            }

            // ISO dates also start with a number and a dash. The year is not a score.
            if (value is DateTime || (text.Length >= 10 && DateOnly.TryParseExact(
                text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            {
                throw InvalidValue(expected, "a date or timestamp");
            }

            int separator = text.IndexOf('-');
            if (int.TryParse(separator < 0 ? text.AsSpan() : text.AsSpan(0, separator), out int score))
            {
                return score;
            }

            throw InvalidValue(expected);
        }

        public string ReadTestMethod()
        {
            string method = ReadSingleValue("a single test method of \"Manual\", \"Automated\", or \"Unit Tested\"");
            if (method is "Automated" or "Unit Tested" or "Manual")
            {
                return method;
            }
            if (!string.IsNullOrWhiteSpace(method))
            {
                Warning = "returned an unrecognized test method. Using Manual. Use \"Automated\" or \"Unit Tested\" for automated tests.";
            }
            return "Manual";
        }

        public DateTime? ReadDate()
        {
            if (value is DateTime date)
            {
                return date;
            }
            // Parse text from standard fields with the same ISO rules as custom JSON fields.
            var element = value is JsonElement json ? json : JsonSerializer.SerializeToElement(value);
            if (element.ValueKind == JsonValueKind.String && element.TryGetDateTime(out date))
            {
                return date;
            }
            throw InvalidValue("an ISO 8601 date or timestamp");
        }

        public bool ReadBoolean()
        {
            const string expected = "a single Boolean value of 1, 0, true, or false";
            string text = ReadSingleValue(expected).Trim();
            if (text is "0" or "")
            {
                return false;
            }
            if (text == "1")
            {
                return true;
            }
            if (bool.TryParse(text, out bool result))
            {
                return result;
            }

            throw InvalidValue(expected);
        }

        public RedmineExplanation ReadExplanation(string negativePhrase)
        {
            string expected = $"one text explanation using \"{negativePhrase}\" for a negative result";
            string text = ReadSingleText(expected);
            string choice = text.Trim();
            bool unrecognizedNegative = choice.Equals("No", StringComparison.OrdinalIgnoreCase) && !text.Contains(negativePhrase);
            if (choice is "0" or "1" || bool.TryParse(choice, out _) || unrecognizedNegative)
            {
                throw InvalidValue(expected, "a Boolean-style value");
            }

            return new RedmineExplanation(text, !text.Contains(negativePhrase));
        }

        private FormatException InvalidValue(string expected, string actual = null)
        {
            actual ??= value switch
            {
                JsonElement { ValueKind: JsonValueKind.Array } => "a multi-select list",
                JsonElement { ValueKind: JsonValueKind.Object } => "a JSON object",
                JsonElement { ValueKind: JsonValueKind.Number } or int => "a number",
                JsonElement { ValueKind: JsonValueKind.True or JsonValueKind.False } or bool => "a Boolean",
                _ => "text that does not match the expected format"
            };
            return new FormatException($"requires {expected}. Redmine returned {actual}.");
        }

        private static bool IsScalar(JsonValueKind kind)
        {
            return kind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False;
        }
    }
}
