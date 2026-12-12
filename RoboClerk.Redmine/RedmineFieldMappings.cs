using System;
using System.Collections.Generic;
using System.Linq;
using NLog;
using RoboClerk.Core.Configuration;
using Tomlyn.Model;

namespace RoboClerk.Redmine
{
    internal sealed class RedmineFieldMappings
    {
        private const string StandardPrefix = "standard:";
        private const string CustomPrefix = "custom:";

        internal readonly record struct SourceValue(string Prefix, string Label, object Value)
        {
            public string Source => Prefix + Label;
        }

        // A bare name may match both fields. An exact custom label wins on that ticket.
        internal sealed record FieldSource(string CustomLabel, string StandardName = null, bool Linked = false)
        {
            public SourceValue Read(RedmineIssue issue, Lazy<RedmineIssue> control)
            {
                if (CustomLabel != null)
                {
                    var field = issue.CustomFields?.FindLast(f => f.Name == CustomLabel);
                    if (field != null || StandardName == null)
                    {
                        return new(CustomPrefix, CustomLabel, field?.Value);
                    }
                }

                var ticket = Linked ? control?.Value : issue;
                string prefix = Linked ? (ticket == null ? "linked:" : $"linked #{ticket.Id}:") : StandardPrefix;
                return new(prefix, StandardName, ticket == null ? null : StandardFields[StandardName](ticket));
            }
        }

        internal sealed record Mapping(FieldSource Default, FieldSource Override)
        {
            public FieldSource Selected => Override ?? Default;
        }

        private static FieldSource Standard(string name, bool linked = false) => new(null, name, linked);

        private static readonly Dictionary<string, Func<RedmineIssue, object>> StandardFields = new(StringComparer.Ordinal)
        {
            ["subject"] = issue => issue.Subject,
            ["description"] = issue => issue.Description,
            ["project"] = issue => issue.Project?.Name,
            ["tracker"] = issue => issue.Tracker?.Name,
            ["status"] = issue => issue.Status?.Name,
            ["priority"] = issue => issue.Priority?.Name,
            ["author"] = issue => issue.Author?.Name,
            ["assigned_to"] = issue => issue.AssignedTo?.Name,
            ["fixed_version"] = issue => issue.FixedVersion?.Name,
            ["category"] = issue => issue.Category?.Name,
            ["start_date"] = issue => issue.StartDate,
            ["due_date"] = issue => issue.DueDate,
            ["done_ratio"] = issue => issue.DoneRatio,
            ["is_private"] = issue => issue.IsPrivate,
            ["estimated_hours"] = issue => issue.EstimatedHours,
            ["created_on"] = issue => issue.CreatedOn,
            ["updated_on"] = issue => issue.UpdatedOn,
            ["closed_on"] = issue => issue.ClosedOn
        };

        private static readonly Dictionary<string, FieldSource> CommonLabels = new()
        {
            ["project"] = Standard("project"),
            ["status"] = Standard("status"),
            ["target_version"] = Standard("fixed_version"),
            ["revision"] = Standard("updated_on"),
            ["last_updated"] = Standard("updated_on")
        };

        private static readonly Dictionary<string, FieldSource> RequirementLabels = new(StringComparer.Ordinal)
        {
            ["title"] = Standard("subject"),
            ["description"] = Standard("description"),
            ["assignee"] = Standard("assigned_to"),
            ["category"] = new("Functional Area")
        };

        private static readonly Dictionary<string, Dictionary<string, FieldSource>> DefaultLabels = new(StringComparer.Ordinal)
        {
            [nameof(RequirementType.SystemRequirement)] = RequirementLabels,
            [nameof(RequirementType.SoftwareRequirement)] = RequirementLabels,
            [nameof(RequirementType.DocumentationRequirement)] = RequirementLabels,
            ["DocContent"] = new()
            {
                ["content"] = Standard("description"),
                ["category"] = new("Functional Area")
            },
            ["SoftwareSystemTest"] = new()
            {
                ["title"] = Standard("subject"),
                ["test_steps"] = Standard("description"),
                ["test_method"] = new("Test Method"),
                ["identifier"] = new("Identifier")
            },
            ["Risk"] = new()
            {
                ["failure_mode"] = Standard("subject"),
                ["cause_of_failure"] = Standard("description"),
                ["control_measure"] = Standard("subject", linked: true),
                ["control_implementation"] = Standard("description", linked: true),
                ["category"] = new("Risk Type"),
                ["primary_hazard"] = new("Risk"),
                ["severity"] = new("Hazard Severity"),
                ["probability"] = new("Hazard Probability"),
                ["detectability"] = new("Hazard Detectability"),
                ["residual_probability"] = new("Residual Probability"),
                ["residual_detectability"] = new("Residual Detectability"),
                ["control_category"] = new("Risk Control Category"),
                ["detection_method"] = new("Detection Method")
            },
            ["Anomaly"] = new()
            {
                ["title"] = Standard("subject"),
                ["description"] = Standard("description"),
                ["assignee"] = Standard("assigned_to"),
                ["justification"] = new("Justification"),
                ["severity"] = new("Severity")
            },
            ["SOUP"] = new()
            {
                ["name"] = Standard("subject"),
                ["version"] = new("Version"),
                ["linked_library"] = new("Linked Library"),
                ["detailed_description"] = new("SOUP Detailed Description"),
                ["performance_critical"] = new("Performance Critical?"),
                ["cybersecurity_critical"] = new("CyberSecurity Critical?"),
                ["anomaly_list_examination"] = new("Anomaly List Examination"),
                ["installed_by_end_user"] = new("Installed by end user?"),
                ["end_user_training"] = new("End user training"),
                ["license"] = new("SOUP License"),
                ["manufacturer"] = new("Manufacturer")
            }
        };

        private readonly Dictionary<string, Dictionary<string, Mapping>> mappings = new();

        public RedmineFieldMappings(TomlTable config, IConfiguration configuration)
        {
            foreach (var (section, labels) in DefaultLabels)
            {
                var settings = (TomlTable)config[section];
                var fields = new TomlTable();
                if (settings.TryGetValue("fields", out var setting))
                {
                    fields = setting as TomlTable ?? throw new FormatException($"[{section}.fields] must be a TOML table.");
                }
                foreach (string key in fields.Keys)
                {
                    if (!labels.ContainsKey(key) && !CommonLabels.ContainsKey(key))
                    {
                        var supported = CommonLabels.Keys.Concat(labels.Keys).Order(StringComparer.Ordinal);
                        throw new FormatException($"Unknown Redmine field mapping \"{section}.fields.{key}\". Supported keys are {string.Join(", ", supported)}.");
                    }
                }

                var tracker = new Dictionary<string, Mapping>();
                foreach (var (key, source) in CommonLabels.Concat(labels))
                {
                    string path = $"{section}.fields.{key}";
                    string option = $"Redmine.{path}";
                    string label = configuration.ConfigOverrideOrDefault(option, null);
                    FieldSource selected = label != null ? ParseSource(label, option)
                        : fields.TryGetValue(key, out var value) ? ParseSource(value as string, path) : null;
                    tracker.Add(key, new Mapping(source, selected));
                }
                mappings.Add(section, tracker);
            }
        }

        private static FieldSource ParseSource(string label, string path)
        {
            if (string.IsNullOrWhiteSpace(label))
            {
                throw new FormatException($"Redmine field mapping \"{path}\" must be a non-empty string.");
            }
            if (label.StartsWith(StandardPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string name = label[StandardPrefix.Length..];
                string standard = FindStandardField(name);
                if (standard == null)
                {
                    throw new FormatException($"Redmine field mapping \"{path}\" selects unknown standard field \"{name}\". Supported standard fields are {string.Join(", ", StandardFields.Keys.Order(StringComparer.Ordinal))}.");
                }
                return Standard(standard);
            }
            if (label.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string name = label[CustomPrefix.Length..];
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new FormatException($"Redmine field mapping \"{path}\" requires a custom field label after \"{CustomPrefix}\".");
                }
                return new FieldSource(name);
            }
            return new FieldSource(label, FindStandardField(label));
        }

        private static string FindStandardField(string label)
        {
            string name = label.Trim().Replace(' ', '_').ToLowerInvariant();
            name = name switch
            {
                "target_version" => "fixed_version",
                "%_done" => "done_ratio",
                "estimated_time" => "estimated_hours",
                "private" => "is_private",
                _ => name
            };
            return StandardFields.ContainsKey(name) ? name : null;
        }

        public RedmineIssueFields ForIssue(string section, RedmineIssue issue, DataSourcePreviewItem preview)
            => new(section, issue, mappings[section], preview);

        public static IEnumerable<PreviewField> AvailableFields(RedmineIssue issue)
        {
            foreach (var (name, read) in StandardFields)
            {
                if (read(issue) is { } value)
                {
                    yield return new PreviewField(StandardPrefix + name, value);
                }
            }
            foreach (var field in issue.CustomFields ?? [])
            {
                yield return new PreviewField(CustomPrefix + field.Name, field.Value);
            }
        }

        public void WarnAboutMissingFields(string section, string tracker, IEnumerable<RedmineIssue> issues, Logger logger)
        {
            var custom = mappings[section].Where(pair => pair.Value.Override is { StandardName: null }).ToList();
            if (custom.Count == 0)
            {
                return;
            }

            var found = issues.SelectMany(issue => issue.CustomFields ?? []).Select(field => field.Name).ToHashSet();
            foreach (var (key, mapping) in custom)
            {
                string label = mapping.Override.CustomLabel;
                if (found.Contains(label))
                {
                    continue;
                }
                string available = found.Count == 0
                    ? "Redmine returned no custom fields for these issues."
                    : $"Available labels are {string.Join(", ", found.Order(StringComparer.Ordinal).Select(name => $"\"{name}\""))}.";
                logger.Warn("Redmine field mapping {Mapping} uses \"{Label}\", which was not found on any fetched issue for tracker \"{Tracker}\". {Available}",
                    $"{section}.fields.{key}", label, tracker, available);
            }
        }
    }
}
