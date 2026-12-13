using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;

namespace RoboClerk.Redmine
{
    public partial class RedmineSLMSPlugin
    {
        public DataSourcePreviewItem PreviewItem(string itemId)
        {
            var preview = new DataSourcePreviewItem(itemId);
            if (!int.TryParse(itemId, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0)
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, "Redmine issue IDs must be positive integers."));
                return preview;
            }
            if (!connectionConfigured)
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, "Configure RedmineAPIEndpoint and RedmineAPIKey before previewing issues."));
                return preview;
            }

            var issue = GetPreviewIssue(id, preview);
            if (issue == null)
            {
                return preview;
            }

            preview.SourceType = issue.Tracker?.Name;
            preview.AvailableFields.AddRange(RedmineFieldMappings.AvailableFields(issue));
            if (preview.SourceType == null || !sectionsByTracker.TryGetValue(preview.SourceType, out string section))
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, $"No RoboClerk item type is configured for tracker \"{preview.SourceType}\". Check the tracker names in RedmineSLMSPlugin.toml."));
                return preview;
            }
            preview.ItemType = section;
            if (issue.Project?.Name != null && !projectNames.Contains(issue.Project.Name))
            {
                preview.Diagnostics.Add(new(PreviewStatus.Warning, $"Project \"{issue.Project.Name}\" is not listed directly in RedmineProjects. Check whether it is included as a subproject."));
            }
            if (ignoreList.Contains(issue.Status?.Name))
            {
                preview.Diagnostics.Add(new(PreviewStatus.Warning, $"The import ignores issues with status \"{issue.Status.Name}\"."));
            }

            CreateItem(section, issue, [], preview);
            return preview;
        }

        private RedmineIssue GetPreviewIssue(int id, DataSourcePreviewItem preview, bool linked = false)
        {
            try
            {
                var issue = GetIssue(id);
                if (issue == null)
                {
                    preview.Diagnostics.Add(new(linked ? PreviewStatus.Warning : PreviewStatus.Error,
                        $"Redmine issue {id} was not found or is not visible to this account."));
                }
                return issue;
            }
            catch (HttpRequestException ex)
            {
                // Request URLs may contain credentials. Only show the status in the report.
                string status = ex.StatusCode.HasValue ? $" (HTTP {(int)ex.StatusCode.Value})" : string.Empty;
                preview.Diagnostics.Add(new(PreviewStatus.Error, $"Request for Redmine issue {id} failed{status}. Check the connection and issue permissions."));
            }
            catch (InvalidOperationException ex) when (ex.InnerException is HttpRequestException or HttpIOException or TimeoutException)
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, ex.Message));
            }
            catch (OperationCanceledException)
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, $"Request for Redmine issue {id} timed out or was canceled."));
            }
            catch (JsonException)
            {
                preview.Diagnostics.Add(new(PreviewStatus.Error, $"Redmine returned an unreadable response for issue {id}. Check the configured endpoint."));
            }
            return null;
        }
    }
}
