using Microsoft.Extensions.DependencyInjection;
using RestSharp;
using RoboClerk.Core.Configuration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using Tomlyn.Model;

namespace RoboClerk.Redmine
{
    public interface IRedmineClient
    {
        void Configure(string endpoint, string apiKey);
        T Get<T>(RestRequest request) where T : new();
    }

    public sealed class RestSharpRedmineClient : IRedmineClient, IDisposable
    {
        private RestClient client;

        public void Configure(string endpoint, string apiKey)
        {
            client?.Dispose();
            client = new RestClient(endpoint);
            client.AddDefaultHeader("X-Redmine-API-Key", apiKey);
        }

        public T Get<T>(RestRequest request) where T : new() => client.Get<T>(request);

        public void Dispose() => client?.Dispose();
    }

    public partial class RedmineSLMSPlugin : SLMSPluginBase, IDataSourcePreview
    {
        private readonly IRedmineClient client;
        private readonly Dictionary<string, string> sectionsByTracker = new();
        private readonly HashSet<string> redmineVersionFields = new();
        private readonly Dictionary<string, string> versions = new();
        private string baseURL;
        private string apiEndpoint;
        private bool connectionConfigured;
        private string[] projectNames;
        private ITextileConverter textileConverter;
        private RedmineFieldMappings fieldMappings;

        public RedmineSLMSPlugin(IFileProviderPlugin fileSystem, IRedmineClient client) : base(fileSystem)
        {
            name = nameof(RedmineSLMSPlugin);
            description = "A plugin that can interrogate Redmine via its REST API to retrieve information needed by RoboClerk to create documentation.";
            this.client = client;
        }

        // Used by the plugin loader to register services before resolving the plugin.
        public RedmineSLMSPlugin(IFileProviderPlugin fileSystem) : this(fileSystem, new RestSharpRedmineClient()) { }

        public override void ConfigureServices(IServiceCollection services)
        {
            services.AddTransient<IRedmineClient, RestSharpRedmineClient>();
            base.ConfigureServices(services);
        }

        protected override void ConfigureSource(IConfiguration configuration, TomlTable config)
        {
            logger.Info("Initializing the Redmine SLMS plugin");
            fieldMappings = new RedmineFieldMappings(config, configuration);
            sectionsByTracker.Clear();
            foreach (var (section, tracker) in Trackers)
            {
                if (!string.IsNullOrEmpty(tracker.Name))
                {
                    sectionsByTracker.TryAdd(tracker.Name, section);
                }
            }

            projectNames = GetObjectForKey<TomlArray>(config, "RedmineProjects", true).Cast<string>().ToArray();
            baseURL = configuration.ConfigOverrideOrDefault("RedmineBaseURL", GetObjectForKey<string>(config, "RedmineBaseURL", false));
            string convert = configuration.ConfigOverrideOrDefault("ConvertTextile", GetObjectForKey<bool>(config, "ConvertTextile", false).ToString());
            textileConverter = !string.Equals(convert, "true", StringComparison.OrdinalIgnoreCase) ? null : configuration.OutputFormat.ToUpperInvariant() switch
            {
                "HTML" or "DOCX" => new TextileToHTMLConverter(),
                "ASCIIDOC" => new TextileToAsciiDocConverter(),
                _ => throw new FormatException($"Unknown output format specified in configuration file: {configuration.OutputFormat}")
            };

            // Redmine doesn't expose the type of custom version fields to non-admin users.
            redmineVersionFields.Clear();
            if (config.TryGetValue("VersionCustomFields", out var versionFields))
            {
                foreach (var labels in ((TomlTable)versionFields).Values)
                {
                    redmineVersionFields.UnionWith(((TomlArray)labels).Cast<string>());
                }
            }

            apiEndpoint = configuration.ConfigOverrideOrDefault("RedmineAPIEndpoint", GetObjectForKey<string>(config, "RedmineAPIEndpoint", true));
            string apiKey = configuration.ConfigOverrideOrDefault("RedmineAPIKey", GetObjectForKey<string>(config, "RedmineAPIKey", true));
            connectionConfigured = !string.IsNullOrWhiteSpace(apiEndpoint) && !string.IsNullOrWhiteSpace(apiKey);
            if (connectionConfigured)
            {
                client.Configure(apiEndpoint, apiKey);
            }
        }

        public override void RefreshItems()
        {
            if (!connectionConfigured)
            {
                throw new Exception("No API endpoint or API key provided in configuration file.");
            }
            ClearAllItems();
            try
            {
                ReadItemsFromRedmine();
            }
            catch
            {
                ClearAllItems();
                throw;
            }
        }

        private void ReadItemsFromRedmine()
        {
            var issues = PullAllIssuesFromServer();
            foreach (var group in issues.GroupBy(issue => issue.Tracker.Name))
            {
                if (sectionsByTracker.TryGetValue(group.Key, out var section))
                {
                    fieldMappings.WarnAboutMissingFields(section, group.Key, group, logger);
                }
            }

            var retrievedIDs = new List<string>();
            foreach (var issue in issues)
            {
                if (ignoreList.Contains(issue.Status?.Name) || !sectionsByTracker.TryGetValue(issue.Tracker.Name, out var section))
                {
                    continue;
                }

                bool filtered = ShouldIgnoreIssue(issue, Trackers[section], out string reason);
                // Only requirements, tests and risks are retained for the elimination report.
                if (filtered && section is "Anomaly" or "SOUP" or "DocContent")
                {
                    continue;
                }

                var item = CreateItem(section, issue, issues);
                if (!filtered)
                {
                    retrievedIDs.Add(item.ItemID);
                }
                switch (item)
                {
                    case RequirementItem requirement:
                        var (included, excluded) = requirement.TypeOfRequirement switch
                        {
                            RequirementType.SystemRequirement => (systemRequirements, eliminatedSystemRequirements),
                            RequirementType.SoftwareRequirement => (softwareRequirements, eliminatedSoftwareRequirements),
                            RequirementType.DocumentationRequirement => (documentationRequirements, eliminatedDocumentationRequirements),
                            _ => throw new InvalidOperationException($"Unknown requirement type {section}.")
                        };
                        if (filtered)
                            excluded.Add(new EliminatedRequirementItem(requirement, reason, EliminationReason.FilteredOut));
                        else
                            included.Add(requirement);
                        break;
                    case SoftwareSystemTestItem test when filtered:
                        eliminatedSoftwareSystemTests.Add(new EliminatedSoftwareSystemTestItem(test, reason, EliminationReason.FilteredOut));
                        break;
                    case RiskItem risk when filtered:
                        eliminatedRisks.Add(new EliminatedRiskItem(risk, reason, EliminationReason.FilteredOut));
                        break;
                    case SoftwareSystemTestItem test: testCases.Add(test); break;
                    case RiskItem risk: risks.Add(risk); break;
                    case AnomalyItem anomaly: anomalies.Add(anomaly); break;
                    case SOUPItem component: soup.Add(component); break;
                    case DocContentItem content: docContents.Add(content); break;
                }
            }

            RemoveAllItemsNotLinked(retrievedIDs);
            RemoveIgnoredLinks(retrievedIDs); //go over all items and remove any links to ignored items
            if (textileConverter is TextileToAsciiDocConverter)
            {
                ScrubItemContents(); //go over all relevant items and escape any | characters as that messes with the asciidoc output
            }
        }

        private (List<T>, List<T>) CheckForLinkedItem<T>(List<string> retrievedIDs, List<T> inputItems, List<ItemLinkType> lt) where T : LinkedItem
        {
            List<T> items = new List<T>();
            List<T> removedItems = new List<T>();
            string removeItem = string.Empty;
            foreach (var item in inputItems)
            {
                if(item.LinkedItems.Count() > 0) //orphan items without links are always included so they don't get lost or ingnored.
                    removeItem = item.ItemID;
                foreach (var link in item.LinkedItems)
                {
                    if (link != null && lt.Contains(link.LinkType) &&
                        retrievedIDs.Contains(link.TargetID) && 
                        (systemRequirements.Any(obj => obj.ItemID == link.TargetID) ||
                         softwareRequirements.Any(obj => obj.ItemID == link.TargetID) ||
                         documentationRequirements.Any(obj => obj.ItemID == link.TargetID)) )
                    {
                        removeItem = string.Empty;
                        break;
                    }
                }
                if (removeItem == string.Empty)
                {
                    items.Add(item);
                }
                else
                {
                    logger.Warn($"Removing {item.ItemType} {item.ItemID} because item(s) {string.Join(',',item.LinkedItems.Select(item => item.TargetID))} it was originally linked to is(are) not valid.");
                    removedItems.Add(item);
                    retrievedIDs.Remove(removeItem);
                    removeItem = string.Empty;
                }
            }
            return (items, removedItems);
        }

        private void RemoveAllItemsNotLinked(List<string> retrievedIDs)
        { 
            var(keptSoftwareReqs, eliminatedSoftwareReqs)  = CheckForLinkedItem(retrievedIDs, softwareRequirements, new List<ItemLinkType> { ItemLinkType.Parent });
            softwareRequirements = keptSoftwareReqs;
            foreach(var item  in eliminatedSoftwareReqs)
            {
                eliminatedSoftwareRequirements.Add(new EliminatedRequirementItem(item, 
                    $"Removing {item.ItemType} {item.ItemID} because item(s) {string.Join(',', item.LinkedItems.Select(item => item.TargetID))} it was originally linked to is(are) not valid.",
                    EliminationReason.IgnoredLinkTarget));
            }

            var(keptTCs, eliminatedTCs) = CheckForLinkedItem(retrievedIDs, testCases, new List<ItemLinkType> { ItemLinkType.Tests });
            testCases = keptTCs;
            foreach (var item in eliminatedTCs)
            {
                eliminatedSoftwareSystemTests.Add(new EliminatedSoftwareSystemTestItem(item,
                    $"Removing {item.ItemType} {item.ItemID} because item(s) {string.Join(',', item.LinkedItems.Select(item => item.TargetID))} it was originally linked to is(are) not valid.",
                    EliminationReason.IgnoredLinkTarget));
            }

            var (keptDCs, eliminatedDCs) = CheckForLinkedItem(retrievedIDs, docContents, new List<ItemLinkType> { ItemLinkType.Parent });
            docContents = keptDCs;

            var(keptRSKs, eliminatedRSKs) = CheckForLinkedItem(retrievedIDs, risks, new List<ItemLinkType> { ItemLinkType.RiskControl });
            risks = keptRSKs;
            foreach (var item in eliminatedRSKs)
            {
                eliminatedRisks.Add(new EliminatedRiskItem(item,
                    $"Removing {item.ItemType} {item.ItemID} because item(s) {string.Join(',', item.LinkedItems.Select(item => item.TargetID))} it was originally linked to is(are) not valid.",
                    EliminationReason.IgnoredLinkTarget));
            }

            //need to remove any bugs connected to items that were removed.
            var (keptBGs, eliminatedBGs) = CheckForLinkedItem(retrievedIDs, anomalies, new List<ItemLinkType> { ItemLinkType.Related });
            anomalies = keptBGs;
        }

        private void RemoveIgnoredLinks(List<string> retrievedIDs)
        {
            TrimLinkedItems(systemRequirements, retrievedIDs);
            TrimLinkedItems(softwareRequirements, retrievedIDs);
            TrimLinkedItems(documentationRequirements, retrievedIDs);
            TrimLinkedItems(testCases, retrievedIDs);
            TrimLinkedItems(anomalies, retrievedIDs);
            TrimLinkedItems(risks, retrievedIDs);
            TrimLinkedItems(soup, retrievedIDs);
            TrimLinkedItems(docContents, retrievedIDs);
        }

        private LinkedItem CreateItem(string section, RedmineIssue issue, IReadOnlyList<RedmineIssue> issues, DataSourcePreviewItem preview = null)
        {
            var fields = fieldMappings.ForIssue(section, issue, preview);
            LinkedItem item = section switch
            {
                "SoftwareSystemTest" => CreateTestCase(issues, issue, fields),
                "Anomaly" => CreateBug(issue, fields),
                "Risk" => CreateRisk(issue, fields, preview),
                "SOUP" => CreateSOUP(issue, fields),
                "DocContent" => CreateDocContent(issue, fields),
                _ => CreateRequirement(issues, issue, Enum.Parse<RequirementType>(section), fields)
            };
            if (preview != null)
            {
                preview.SuggestedConfiguration = fields.SuggestedConfiguration;
            }
            return item;
        }

        private void SetCommonIssueFields(Item item, RedmineIssue issue, RedmineIssueFields fields)
        {
            item.ItemID = issue.Id.ToString();
            if (!string.IsNullOrEmpty(baseURL))
            {
                item.Link = new Uri($"{baseURL}{item.ItemID}");
            }

            item.ItemProject = fields.Text("project");
            item.ItemStatus = fields.Text("status");
            item.ItemTargetVersion = fields.Text("target_version");
            item.ItemRevision = fields.Text("revision");
            item.ItemLastUpdated = fields.Read<DateTime?>("last_updated", field => field.ReadDate(), null) ?? DateTime.MinValue;
        }

        private string ConvertText(string text) => textileConverter?.Convert(text) ?? text;

        private SoftwareSystemTestItem CreateTestCase(IReadOnlyList<RedmineIssue> issues, RedmineIssue redmineItem, RedmineIssueFields fields)
        {
            logger.Debug($"Creating test case item: {redmineItem.Id}");
            var resultItem = new SoftwareSystemTestItem();
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.TestCaseState = resultItem.ItemStatus;
            resultItem.ItemTitle = fields.Text("title");
            var steps = fields.Read("test_steps", field => SoftwareSystemTestItem.GetTestSteps(
                ConvertText(field.ReadSingleText("a single block of test step text"))), new List<TestStep>());
            foreach (var step in steps)
            {
                resultItem.AddTestCaseStep(step);
            }
            string method = fields.Read("test_method", field => field.ReadTestMethod(), "Manual");
            resultItem.TestCaseAutomated = method is "Automated" or "Unit Tested";
            resultItem.TestCaseToUnitTest = method == "Unit Tested";
            var identifiers = fields.Read("identifier", field =>
                field.ReadSingleText("a comma-separated string of unit test identifiers")
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries), Array.Empty<string>());
            foreach (var id in identifiers)
            {
                resultItem.KickToUnitTest(id);
            }

            AddLinksToItem(redmineItem, resultItem);
            //ensure that the relationships to requirements are of type "Tests"
            foreach (var link in resultItem.LinkedItems)
            {
                foreach (var issue in issues)
                {
                    if (issue.Id.ToString() == link.TargetID && issue.Tracker.Name == SrsConfig.Name)
                    {
                        link.LinkType = ItemLinkType.Tests;
                        break;
                    }
                }
            }

            return resultItem;
        }

        private DocContentItem CreateDocContent(RedmineIssue redmineItem, RedmineIssueFields fields)
        {
            logger.Debug($"Creating DocContent item: {redmineItem.Id}");
            var resultItem = new DocContentItem();
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.DocContent = fields.Read("content", field => ConvertText(field.ReadText()), string.Empty);
            resultItem.ItemCategory = fields.Text("category");
            AddLinksToItem(redmineItem, resultItem);
            return resultItem;
        }

        private SOUPItem CreateSOUP(RedmineIssue redmineItem, RedmineIssueFields fields)
        {
            logger.Debug($"Creating SOUP item: {redmineItem.Id}");
            var resultItem = new SOUPItem();
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.SOUPName = fields.Text("name");
            resultItem.SOUPVersion = fields.Text("version");
            resultItem.SOUPLinkedLib = fields.Read("linked_library", field => field.ReadBoolean(), false);
            resultItem.SOUPDetailedDescription = fields.Read("detailed_description", field => ConvertText(field.ReadText()), string.Empty);
            var performance = fields.Read("performance_critical", field => field.ReadExplanation("is not"), new RedmineExplanation("", true));
            resultItem.SOUPPerformanceCriticalText = performance.Text;
            resultItem.SOUPPerformanceCritical = performance.Applies;
            var cybersecurity = fields.Read("cybersecurity_critical", field => field.ReadExplanation("is not"), new RedmineExplanation("", true));
            resultItem.SOUPCybersecurityCriticalText = cybersecurity.Text;
            resultItem.SOUPCybersecurityCritical = cybersecurity.Applies;
            resultItem.SOUPAnomalyListDescription = fields.Text("anomaly_list_examination");
            var installed = fields.Read("installed_by_end_user", field => field.ReadExplanation("No"), new RedmineExplanation("", false));
            resultItem.SOUPInstalledByUserText = installed.Text;
            resultItem.SOUPInstalledByUser = installed.Applies;
            resultItem.SOUPEnduserTraining = fields.Text("end_user_training");
            resultItem.SOUPLicense = fields.Text("license");
            resultItem.SOUPManufacturer = fields.Text("manufacturer");
            AddLinksToItem(redmineItem, resultItem);
            return resultItem;
        }

        private AnomalyItem CreateBug(RedmineIssue redmineItem, RedmineIssueFields fields)
        {
            logger.Debug($"Creating bug item: {redmineItem.Id}");
            var resultItem = new AnomalyItem();
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.AnomalyAssignee = fields.Text("assignee");
            resultItem.AnomalyState = resultItem.ItemStatus;
            resultItem.ItemTitle = fields.Text("title");
            resultItem.AnomalyDetailedDescription = fields.Text("description");
            resultItem.AnomalyJustification = fields.Text("justification");
            resultItem.AnomalySeverity = fields.Text("severity");
            AddLinksToItem(redmineItem, resultItem);
            return resultItem;
        }

        private RiskItem CreateRisk(RedmineIssue redmineItem, RedmineIssueFields fields, DataSourcePreviewItem preview)
        {
            logger.Debug($"Creating risk item: {redmineItem.Id}");
            var resultItem = new RiskItem();
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.RiskFailureMode = fields.Text("failure_mode");
            resultItem.RiskCauseOfFailure = fields.Text("cause_of_failure");
            resultItem.ItemCategory = fields.Text("category", "Unknown");
            resultItem.RiskPrimaryHazard = fields.Text("primary_hazard");
            resultItem.RiskSeverityScore = fields.Score("severity");
            resultItem.RiskOccurenceScore = fields.Score("probability");
            resultItem.RiskDetectabilityScore = fields.Score("detectability");
            resultItem.RiskModifiedOccScore = fields.Score("residual_probability");
            resultItem.RiskModifiedDetScore = fields.Score("residual_detectability");
            resultItem.RiskControlMeasureType = fields.Read("control_category",
                field => field.ReadSingleValue("a single risk control category").Split('\t')[0], string.Empty);
            resultItem.RiskMethodOfDetection = fields.Text("detection_method");
            AddLinksToItem(redmineItem, resultItem);
            Lazy<RedmineIssue> control = null;
            var links = resultItem.LinkedItems.Where(link => link.LinkType == ItemLinkType.Related).ToList();
            if (links.Count > 1)
            {
                string message = $"Only a single related link to risk item \"{resultItem.ItemID}\" allowed. Cannot determine if traceability to risk item is correct.";
                if (preview == null)
                {
                    logger.Error(message);
                    throw new Exception(message);
                }
                preview.Diagnostics.Add(new PreviewDiagnostic(PreviewStatus.Error, message));
            }
            else if (links.Count == 1)
            {
                var link = links[0];
                link.LinkType = ItemLinkType.RiskControl;
                int controlId = int.Parse(link.TargetID);
                control = new Lazy<RedmineIssue>(() =>
                {
                    if (preview != null)
                    {
                        return GetPreviewIssue(controlId, preview, linked: true);
                    }
                    var ticket = GetIssue(controlId);
                    if (ticket == null)
                    {
                        logger.Warn($"Redmine ticket {controlId} linked to risk {resultItem.ItemID} could not be found. Check the related issue and access permissions.");
                    }
                    return ticket;
                });
            }
            resultItem.RiskControlMeasure = fields.Text("control_measure", control: control);
            resultItem.RiskControlImplementation = fields.Text("control_implementation", control: control);
            return resultItem;
        }

        private static void AddLinksToItem(RedmineIssue issue, LinkedItem item)
        {
            if (issue.Parent != null)
            {
                item.AddLinkedItem(new ItemLink(issue.Parent.Id.ToString(), ItemLinkType.Parent));
            }
            foreach (var relation in issue.Relations ?? [])
            {
                if (relation.RelationType == "relates")
                {
                    int target = relation.IssueId == issue.Id ? relation.IssueToId : relation.IssueId;
                    item.AddLinkedItem(new ItemLink(target.ToString(), ItemLinkType.Related));
                }
            }
        }

        private bool ShouldIgnoreIssue(RedmineIssue redmineItem, TruthItemConfig config, out string reason)
        {
            reason = string.Empty;
            if (!config.Filtered || !HasFilters)
                return false;

            // Filters use the original issue property names and raw values, independently of document mappings.
            foreach (var property in typeof(RedmineIssue).GetProperties())
            {
                if (property.Name is nameof(RedmineIssue.CustomFields) or nameof(RedmineIssue.EstimatedHours)
                    or nameof(RedmineIssue.Relations) or nameof(RedmineIssue.Category))
                {
                    continue;
                }
                var value = property.GetValue(redmineItem);
                string text = value switch
                {
                    string or int or bool => value.ToString(),
                    DateTime date => date.ToString("MM-dd-yyyy"),
                    null when property.Name == nameof(RedmineIssue.DoneRatio) => "0",
                    null when property.Name == nameof(RedmineIssue.IsPrivate) => bool.FalseString,
                    _ => value?.GetType().GetProperty("Name")?.GetValue(value) as string
                };
                if (text != null && Filtered(property.Name, [text], out reason))
                {
                    return true;
                }
            }

            foreach (var field in redmineItem.CustomFields ?? [])
            {
                if (field.Value is not JsonElement value)
                {
                    continue;
                }
                IEnumerable<JsonElement> selections = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [value];
                bool versionField = redmineVersionFields.Contains(field.Name);
                var values = selections.Select(selection => selection.ValueKind == JsonValueKind.Null ? null : selection.ToString())
                    .Select(text => versionField && text != null ? versions.GetValueOrDefault(text, text) : text)
                    .ToHashSet();
                if (Filtered(field.Name, values, out reason))
                {
                    return true;
                }
            }
            return false;

            bool Filtered(string name, HashSet<string> values, out string message)
            {
                if (!IncludeItem(name, values))
                    message = $"Item does not match inclusion filter for \"{name}\" with value \"{string.Join(", ", values)}\"";
                else if (ExcludeItem(name, values))
                    message = $"Item matches exclusion filter for \"{name}\" with value \"{string.Join(", ", values)}\"";
                else
                {
                    message = string.Empty;
                    return false;
                }
                logger.Warn($"Ignoring {redmineItem.Tracker.Name} item {redmineItem.Id}. {message}");
                return true;
            }
        }

        private RequirementItem CreateRequirement(IReadOnlyList<RedmineIssue> issues, RedmineIssue redmineItem, RequirementType requirementType, RedmineIssueFields fields)
        {
            logger.Debug($"Creating requirement item: {redmineItem.Id}");
            var resultItem = new RequirementItem(requirementType);
            SetCommonIssueFields(resultItem, redmineItem, fields);
            resultItem.RequirementState = resultItem.ItemStatus;
            resultItem.ItemTitle = fields.Text("title");
            resultItem.RequirementAssignee = fields.Text("assignee");
            resultItem.RequirementDescription = fields.Read("description", field => ConvertText(field.ReadText()), string.Empty);
            resultItem.ItemCategory = fields.Text("category", "Unknown");
            foreach (var issue in issues)
            {
                if (issue.Parent != null && issue.Parent.Id == redmineItem.Id)
                {
                    resultItem.AddLinkedItem(new ItemLink(issue.Id.ToString(), ItemLinkType.Child));
                }
            }

            AddLinksToItem(redmineItem, resultItem);

            //ensure that the relationships to SoftwareSystemTests are of type "TestedBy"
            foreach (var link in resultItem.LinkedItems)
            {
                foreach (var issue in issues)
                {
                    if (issue.Id.ToString() == link.TargetID && issue.Tracker.Name == TcConfig.Name)
                    {
                        link.LinkType = ItemLinkType.TestedBy;
                    }
                }
            }
            return resultItem;
        }

        private T GetFromRedmine<T>(RestRequest request) where T : new()
        {
            try
            {
                return client.Get<T>(request);
            }
            catch (Exception ex) when (ex is TimeoutException or
                HttpRequestException { StatusCode: null, HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError }
                || ResponseEndedEarly(ex))
            {
                var address = new Uri(apiEndpoint).GetComponents(
                    UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
                var problem = ResponseEndedEarly(ex) ? "closed the connection before completing its response" : "is not reachable";
                throw new InvalidOperationException($"The Redmine server at {address} {problem}. " +
                    "Check that the address is correct and Redmine is running, then try again.", ex);
            }
        }

        // HttpClient can wrap a premature EOF in a generic request error while a server is starting up.
        private static bool ResponseEndedEarly(Exception ex) => ex is
            HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded } or
            HttpRequestException { StatusCode: null, HttpRequestError: HttpRequestError.ResponseEnded } or
            HttpRequestException { StatusCode: null, InnerException: HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded } };

        private IEnumerable<T> GetPages<T>(RestRequest request) where T : RedminePage, new()
        {
            int offset = 0;
            request.AddOrUpdateParameter("limit", 100);
            while (true)
            {
                var page = GetFromRedmine<T>(request);
                yield return page;

                int next = page.Offset + page.Limit;
                if (next >= page.TotalCount)
                {
                    yield break;
                }
                if (next <= offset)
                {
                    throw new InvalidOperationException($"Redmine returned a non-advancing page for {request.Resource}.");
                }
                offset = next;
                request.AddOrUpdateParameter("offset", offset);
            }
        }

        private static RestRequest IssueRequest() => new RestRequest("issues.json", Method.Get)
            .AddParameter("include", "relations")
            .AddParameter("status_id", "*");

        private RedmineIssue GetIssue(int issueID)
        {
            var response = GetFromRedmine<RedmineIssues>(IssueRequest().AddParameter("issue_id", issueID));
            return response?.Issues?.FirstOrDefault(issue => issue.Id == issueID);
        }

        private List<RedmineIssue> PullAllIssuesFromServer()
        {
            versions.Clear();
            var issues = new List<RedmineIssue>();
            var projects = GetPages<RedmineProjects>(new RestRequest("projects.json")).SelectMany(page => page.Projects).ToList();
            var trackers = GetFromRedmine<RedmineTrackers>(new RestRequest("trackers.json"))
                .Trackers.ToDictionary(tracker => tracker.Name, tracker => tracker.Id);
            foreach (var projectName in projectNames)
            {
                var project = projects.Find(p => p.Name == projectName)
                    ?? throw new Exception($"Could not find project \"{projectName}\" in Redmine. Please check plugin configuration file and Redmine server.");
                if (redmineVersionFields.Count > 0)
                {
                    var request = new RestRequest($"projects/{project.Id}/versions.json", Method.Get);
                    foreach (var version in GetFromRedmine<VersionList>(request).Versions ?? [])
                    {
                        versions[version.Id.ToString()] = version.Name;
                    }
                }
                foreach (string name in sectionsByTracker.Keys)
                {
                    if (!trackers.TryGetValue(name, out int id))
                    {
                        throw new Exception($"Tracker \"{name}\" is not present on the Redmine server. Please check plugin configuration file and Redmine server.");
                    }
                    var request = IssueRequest().AddParameter("project_id", project.Id).AddParameter("tracker_id", id);
                    issues.AddRange(GetPages<RedmineIssues>(request).SelectMany(page => page.Issues));
                }
            }
            return issues;
        }
    }
}
