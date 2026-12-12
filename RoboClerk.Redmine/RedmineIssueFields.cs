using System;
using System.Collections.Generic;
using NLog;
using Tomlyn;
using Tomlyn.Model;
using static RoboClerk.Redmine.RedmineFieldMappings;

namespace RoboClerk.Redmine
{
    // Both paths resolve and convert fields here. Imports fail on a bad value.
    // Previews record the error and continue with the next mapping.
    internal sealed class RedmineIssueFields(string section, RedmineIssue issue,
        IReadOnlyDictionary<string, Mapping> mappings, DataSourcePreviewItem preview)
    {
        private static readonly Logger logger = LogManager.GetCurrentClassLogger();
        private readonly TomlTable suggestions = preview == null ? null : new();

        public string SuggestedConfiguration => suggestions?.Count > 0
            ? $"[{section}.fields]\n{TomlSerializer.Serialize(suggestions)}" : null;

        public string Text(string key, string missing = "", Lazy<RedmineIssue> control = null)
            => Read(key, field => field.ReadText(), missing, control);

        public int Score(string key) => Read<int?>(key, field => field.ReadRiskScore(), null) ?? int.MaxValue;

        public T Read<T>(string key, Func<RedmineFieldValue, T> convert, T missing, Lazy<RedmineIssue> control = null)
        {
            var (selected, value, warning, canSuggest) = Resolve(key, control);
            T result = missing;
            if (value != null)
            {
                var field = new RedmineFieldValue(value);
                try
                {
                    result = convert(field);
                }
                catch (FormatException ex)
                {
                    string message = $"{Context(key, selected.Label)} {ex.Message}";
                    if (preview == null)
                    {
                        logger.Error(message);
                        throw new FormatException(message, ex);
                    }
                    preview.Mappings.Add(new($"{section}.fields.{key}", selected.Source, selected.Value, null, PreviewStatus.Error, message));
                    return missing;
                }

                if (field.Warning != null)
                {
                    if (preview == null)
                    {
                        logger.Warn("{Field} {Message}", Context(key, selected.Label), field.Warning);
                    }
                    warning = $"The selected field {field.Warning}";
                }
            }

            if (preview != null)
            {
                var status = warning != null ? PreviewStatus.Warning
                    : value == null || result == null ? PreviewStatus.Unset : PreviewStatus.Valid;
                preview.Mappings.Add(new($"{section}.fields.{key}", selected.Source, selected.Value, result, status, warning));
                if (status == PreviewStatus.Valid && canSuggest)
                {
                    suggestions[key] = selected.Source;
                }
            }
            return result;
        }

        // Retain the selected source for the report even when the item uses a fallback.
        private (SourceValue Source, object Value, string Warning, bool CanSuggest) Resolve(string key, Lazy<RedmineIssue> control)
        {
            var mapping = mappings[key];
            var selected = mapping.Selected.Read(issue, control);
            object value = selected.Value;
            string warning = null;
            bool useDefault = mapping.Override == null;
            if (!useDefault && (value == null || (key == "last_updated" && string.IsNullOrWhiteSpace(value.ToString()))))
            {
                warning = "The selected field is missing or empty on this ticket.";
                if (mapping.Default.StandardName != null)
                {
                    var fallback = mapping.Default.Read(issue, control);
                    value = fallback.Value;
                    useDefault = true;
                    warning += value == null ? $" The fallback {fallback.Source} is also unset." : $" Using {fallback.Source}.";
                }
            }

            // Neither linked defaults nor the original local revision format are ordinary field overrides.
            bool localRevision = key == "revision" && useDefault;
            if (localRevision && value is DateTime date)
            {
                value = date.ToString();
            }
            return (selected, value, warning, !mapping.Selected.Linked && !localRevision);
        }

        private string Context(string key, string label)
            => $"Redmine issue {issue.Id} field \"{label}\" mapped to \"{section}.fields.{key}\"";
    }
}
