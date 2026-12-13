using NUnit.Framework;
using NUnit.Framework.Legacy;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using NSubstitute;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using RoboClerk.Tests;
using System.IO.Abstractions.TestingHelpers;
using Tomlyn;
using Tomlyn.Model;
using Microsoft.Extensions.DependencyInjection;
using RestSharp;

namespace RoboClerk.Redmine.Tests
{
    [TestFixture]
    [Description("These tests test the Redmine plugin JSON object deserialization and RedmineSLMSPlugin functionality")]
    public class TestRedminePlugin
    {
        #region Test Setup Helpers

        private static readonly (string Section, string Name)[] Trackers =
        [
            ("SystemRequirement", "SystemRequirement"),
            ("SoftwareRequirement", "SoftwareRequirement"),
            ("DocumentationRequirement", "Documentation"),
            ("SoftwareSystemTest", "SoftwareSystemTest"),
            ("Anomaly", "Bug"),
            ("Risk", "Risk"),
            ("SOUP", "SOUP"),
            ("DocContent", "DocContent")
        ];

        private readonly string configPath = TestingHelpers.ConvertFilePath(@"C:\PluginConfig\RedmineSLMSPlugin.toml");
        private MockFileSystem fileSystem;
        private IConfiguration configuration;
        private IRedmineClient redmineClient;
        private RedmineSLMSPlugin plugin;

        [SetUp]
        public void SetUp()
        {
            fileSystem = new MockFileSystem();
            configuration = Substitute.For<IConfiguration>();
            configuration.PluginConfigDir.Returns(fileSystem.Path.GetDirectoryName(configPath));
            configuration.OutputFormat.Returns("ASCIIDOC");
            configuration.ConfigOverrideOrDefault(Arg.Any<string>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));
            redmineClient = Substitute.For<IRedmineClient>();
            plugin = new RedmineSLMSPlugin(new LocalFileSystemPlugin(fileSystem), redmineClient);
        }

        private static TomlTable CreateBaseConfiguration()
        {
            var config = new TomlTable
            {
                ["RedmineAPIEndpoint"] = "http://localhost:3001/",
                ["RedmineAPIKey"] = "test_api_key",
                ["RedmineProjects"] = new TomlArray { "TestProject" },
                ["RedmineBaseURL"] = "http://localhost:3001/issues/",
                ["ConvertTextile"] = false,
                ["Ignore"] = new TomlArray()
            };
            foreach (var (section, name) in Trackers)
            {
                config[section] = new TomlTable { ["name"] = name, ["filter"] = section == "SoftwareRequirement" };
            }
            return config;
        }

        private void InitializePlugin(string settings = "", TomlTable config = null)
        {
            var toml = TomlSerializer.Serialize(config ?? CreateBaseConfiguration());
            fileSystem.AddFile(configPath, new MockFileData(toml + "\n" + settings));
            plugin.InitializePlugin(configuration);
        }

        private static RedmineIssue CreateIssue(int id, string trackerName,
            params (string Label, object Value)[] customFields)
        {
            return new RedmineIssue
            {
                Id = id,
                Tracker = new RedmineTracker { Id = Array.FindIndex(Trackers, t => t.Name == trackerName) + 1, Name = trackerName },
                Project = new RedmineProject { Id = 1, Name = "TestProject" },
                Status = new Status { Id = 1, Name = "New" },
                Subject = "Test issue",
                Description = "Issue description",
                Relations = new List<Relation>(),
                UpdatedOn = DateTime.UtcNow,
                CustomFields = customFields.Select(field => new CustomField
                {
                    Name = field.Label,
                    Value = field.Value == null ? null : JsonSerializer.SerializeToElement(field.Value)
                }).ToList()
            };
        }

        private void SetupIssues(params RedmineIssue[] issues)
        {
            redmineClient.Get<RedmineProjects>(Arg.Any<RestRequest>()).Returns(new RedmineProjects
            {
                Projects = [new RedmineProject { Id = 1, Name = "TestProject" }]
            });
            redmineClient.Get<RedmineTrackers>(Arg.Any<RestRequest>()).Returns(new RedmineTrackers
            {
                Trackers = Trackers.Select((tracker, index) => new RedmineTracker { Id = index + 1, Name = tracker.Name }).ToList()
            });
            redmineClient.Get<RedmineIssues>(Arg.Any<RestRequest>()).Returns(call =>
            {
                var filter = call.Arg<RestRequest>().Parameters.Single(p => p.Name is "issue_id" or "tracker_id");
                int id = Convert.ToInt32(filter.Value);
                var matches = issues.Where(issue => filter.Name == "issue_id" ? issue.Id == id : issue.Tracker.Id == id).ToList();
                return new RedmineIssues { Issues = matches, TotalCount = matches.Count, Limit = 100 };
            });
        }

        private static NLog.Targets.MemoryTarget CaptureLogMessages(NLog.LogLevel level)
        {
            var target = new NLog.Targets.MemoryTarget { Layout = "${message}" };
            var logging = new NLog.Config.LoggingConfiguration();
            logging.AddRule(level, level, target);
            NLog.LogManager.Configuration = logging;
            return target;
        }

        private void InitializePluginForRequestFailure(string endpoint = "http://localhost:3001/")
        {
            configuration.ConfigOverrideOrDefault("RedmineAPIEndpoint", Arg.Any<string>()).Returns(endpoint);
            InitializePlugin();
        }

        #endregion

        #region JSON Object Tests

        [UnitTestAttribute(
        Identifier = "A1B2C3D4-E5F6-7890-ABED-EF1234567890",
        Purpose = "CustomRedmineField is deserialized correctly",
        PostCondition = "All properties are correctly mapped from JSON")]
        [Test]
        public void TestCustomRedmineFieldDeserialization()
        {
            string json = @"{
                ""id"": 1,
                ""name"": ""Test Field"",
                ""customized_type"": ""issue"",
                ""field_format"": ""string"",
                ""regexp"": ""^[A-Z]+$"",
                ""min_length"": 5,
                ""max_length"": 20,
                ""is_required"": true,
                ""is_filter"": false,
                ""searchable"": true,
                ""multiple"": false,
                ""default_value"": ""DEFAULT"",
                ""visible"": true,
                ""possible_values"": [
                    { ""value"": ""VAL1"", ""label"": ""Value 1"" },
                    { ""value"": ""VAL2"", ""label"": ""Value 2"" }
                ],
                ""trackers"": [
                    { ""id"": 1, ""name"": ""Bug"" },
                    { ""id"": 2, ""name"": ""Feature"" }
                ],
                ""roles"": []
            }";

            var field = JsonSerializer.Deserialize<CustomRedmineField>(json);

            ClassicAssert.NotNull(field);
            ClassicAssert.AreEqual(1, field.Id);
            ClassicAssert.AreEqual("Test Field", field.Name);
            ClassicAssert.AreEqual("issue", field.CustomizedType);
            ClassicAssert.AreEqual("string", field.FieldFormat);
            ClassicAssert.AreEqual("^[A-Z]+$", field.Regexp);
            ClassicAssert.AreEqual(5, field.MinLength);
            ClassicAssert.AreEqual(20, field.MaxLength);
            ClassicAssert.IsTrue(field.IsRequired);
            ClassicAssert.IsFalse(field.IsFilter);
            ClassicAssert.IsTrue(field.Searchable);
            ClassicAssert.IsFalse(field.Multiple);
            ClassicAssert.AreEqual("DEFAULT", field.DefaultValue);
            ClassicAssert.IsTrue(field.Visible);
            ClassicAssert.AreEqual(2, field.PossibleValues.Count);
            ClassicAssert.AreEqual("VAL1", field.PossibleValues[0].Value);
            ClassicAssert.AreEqual("Value 1", field.PossibleValues[0].Label);
            ClassicAssert.AreEqual(2, field.Trackers.Count);
            ClassicAssert.AreEqual("Bug", field.Trackers[0].Name);
            ClassicAssert.NotNull(field.Roles);
        }

        [UnitTestAttribute(
        Identifier = "0850E6E5-17F9-43DC-AD26-023A1EB7AA3F",
        Purpose = "CustomFieldList is deserialized correctly",
        PostCondition = "All custom fields are properly parsed from JSON")]
        [Test]
        public void TestCustomFieldListDeserialization()
        {
            string json = @"{
                ""custom_fields"": [
                    {
                        ""id"": 1,
                        ""name"": ""Field 1"",
                        ""customized_type"": ""issue"",
                        ""field_format"": ""string"",
                        ""is_required"": true,
                        ""is_filter"": false,
                        ""searchable"": true,
                        ""multiple"": false,
                        ""visible"": true,
                        ""possible_values"": [],
                        ""trackers"": [],
                        ""roles"": []
                    },
                    {
                        ""id"": 2,
                        ""name"": ""Field 2"",
                        ""customized_type"": ""issue"",
                        ""field_format"": ""int"",
                        ""is_required"": false,
                        ""is_filter"": true,
                        ""searchable"": false,
                        ""multiple"": true,
                        ""visible"": true,
                        ""possible_values"": [],
                        ""trackers"": [],
                        ""roles"": []
                    }
                ]
            }";

            var list = JsonSerializer.Deserialize<CustomFieldList>(json);

            ClassicAssert.NotNull(list);
            ClassicAssert.NotNull(list.CustomFields);
            ClassicAssert.AreEqual(2, list.CustomFields.Count);
            ClassicAssert.AreEqual("Field 1", list.CustomFields[0].Name);
            ClassicAssert.AreEqual("Field 2", list.CustomFields[1].Name);
            ClassicAssert.IsTrue(list.CustomFields[0].IsRequired);
            ClassicAssert.IsFalse(list.CustomFields[1].IsRequired);
            ClassicAssert.IsTrue(list.CustomFields[1].Multiple);
        }

        [UnitTestAttribute(
        Identifier = "3D11F5AD-5799-4630-95C2-176E336179CB",
        Purpose = "Version object is deserialized correctly",
        PostCondition = "All version properties including dates are correctly parsed")]
        [Test]
        public void TestVersionDeserialization()
        {
            string json = @"{
                ""id"": 1,
                ""project"": {
                    ""id"": 2,
                    ""name"": ""Test Project""
                },
                ""name"": ""Version 1.0"",
                ""description"": ""First release"",
                ""status"": ""open"",
                ""due_date"": ""2024-01-01"",
                ""sharing"": ""none"",
                ""wiki_page_title"": ""Version_1.0"",
                ""created_on"": ""2023-01-01T10:00:00Z"",
                ""updated_on"": ""2023-06-01T15:30:00Z""
            }";

            var version = JsonSerializer.Deserialize<Version>(json);

            ClassicAssert.NotNull(version);
            ClassicAssert.AreEqual(1, version.Id);
            ClassicAssert.NotNull(version.Project);
            ClassicAssert.AreEqual(2, version.Project.Id);
            ClassicAssert.AreEqual("Test Project", version.Project.Name);
            ClassicAssert.AreEqual("Version 1.0", version.Name);
            ClassicAssert.AreEqual("First release", version.Description);
            ClassicAssert.AreEqual("open", version.Status);
            ClassicAssert.AreEqual("2024-01-01", version.DueDate);
            ClassicAssert.AreEqual("none", version.Sharing);
            ClassicAssert.AreEqual("Version_1.0", version.WikiPageTitle);
            ClassicAssert.AreEqual(new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc), version.CreatedOn);
            ClassicAssert.AreEqual(new DateTime(2023, 6, 1, 15, 30, 0, DateTimeKind.Utc), version.UpdatedOn);
        }

        [UnitTestAttribute(
        Identifier = "31B6DC78-5B50-4AB6-9AEF-A070C7D21C29",
        Purpose = "VersionList with multiple versions is deserialized correctly",
        PostCondition = "All versions in the list are properly parsed")]
        [Test]
        public void TestVersionListDeserialization()
        {
            string json = @"{
                ""versions"": [
                    {
                        ""id"": 1,
                        ""project"": { ""id"": 2, ""name"": ""Test Project"" },
                        ""name"": ""Version 1.0"",
                        ""description"": ""First release"",
                        ""status"": ""open"",
                        ""due_date"": ""2024-01-01"",
                        ""sharing"": ""none"",
                        ""wiki_page_title"": ""Version_1.0"",
                        ""created_on"": ""2023-01-01T10:00:00Z"",
                        ""updated_on"": ""2023-06-01T15:30:00Z""
                    },
                    {
                        ""id"": 2,
                        ""project"": { ""id"": 2, ""name"": ""Test Project"" },
                        ""name"": ""Version 2.0"",
                        ""description"": ""Second release"",
                        ""status"": ""locked"",
                        ""due_date"": ""2024-06-01"",
                        ""sharing"": ""none"",
                        ""wiki_page_title"": ""Version_2.0"",
                        ""created_on"": ""2023-06-01T10:00:00Z"",
                        ""updated_on"": ""2023-12-01T15:30:00Z""
                    }
                ],
                ""total_count"": 2
            }";

            var versionList = JsonSerializer.Deserialize<VersionList>(json);

            ClassicAssert.NotNull(versionList);
            ClassicAssert.NotNull(versionList.Versions);
            ClassicAssert.AreEqual(2, versionList.Versions.Count);
            ClassicAssert.AreEqual(2, versionList.TotalCount);
            ClassicAssert.AreEqual("Version 1.0", versionList.Versions[0].Name);
            ClassicAssert.AreEqual("Version 2.0", versionList.Versions[1].Name);
        }

        [UnitTestAttribute(
        Identifier = "047ABA42-1D5B-4A03-94F8-91855900F7F4",
        Purpose = "RedmineIssue with all fields is deserialized correctly",
        PostCondition = "All issue properties including nested objects are properly parsed")]
        [Test]
        public void TestRedmineIssueDeserialization()
        {
            string json = @"{
                ""id"": 1,
                ""project"": {
                    ""id"": 1,
                    ""name"": ""Test Project"",
                    ""identifier"": ""test-project"",
                    ""description"": ""A test project"",
                    ""status"": 1,
                    ""is_public"": true,
                    ""inherit_members"": false,
                    ""created_on"": ""2023-01-01T10:00:00Z"",
                    ""updated_on"": ""2023-06-01T15:30:00Z"",
                    ""parent"": null
                },
                ""tracker"": {
                    ""id"": 1,
                    ""name"": ""Bug"",
                    ""default_status"": {
                        ""id"": 1,
                        ""name"": ""New""
                    },
                    ""description"": ""Bug tracker""
                },
                ""status"": {
                    ""id"": 1,
                    ""name"": ""New""
                },
                ""priority"": {
                    ""id"": 2,
                    ""name"": ""Normal""
                },
                ""author"": {
                    ""id"": 1,
                    ""name"": ""John Doe""
                },
                ""assigned_to"": {
                    ""id"": 2,
                    ""name"": ""Jane Smith""
                },
                ""fixed_version"": {
                    ""id"": 1,
                    ""name"": ""Version 1.0""
                },
                ""subject"": ""Test Issue"",
                ""description"": ""This is a test issue"",
                ""start_date"": ""2023-01-01"",
                ""due_date"": ""2023-02-01"",
                ""done_ratio"": 50,
                ""is_private"": false,
                ""estimated_hours"": 10.5,
                ""custom_fields"": [
                    {
                        ""id"": 1,
                        ""name"": ""Severity"",
                        ""multiple"": false,
                        ""value"": ""High""
                    }
                ],
                ""created_on"": ""2023-01-01T10:00:00Z"",
                ""updated_on"": ""2023-06-01T15:30:00Z"",
                ""closed_on"": ""2023-07-01T12:00:00Z"",
                ""relations"": [
                    {
                        ""id"": 1,
                        ""issue_id"": 1,
                        ""issue_to_id"": 2,
                        ""relation_type"": ""relates"",
                        ""delay"": null
                    }
                ],
                ""parent"": {
                    ""id"": 10,
                    ""name"": ""Parent Issue""
                }
            }";

            var issue = JsonSerializer.Deserialize<RedmineIssue>(json);

            ClassicAssert.NotNull(issue);
            ClassicAssert.AreEqual(1, issue.Id);
            ClassicAssert.NotNull(issue.Project);
            ClassicAssert.AreEqual("Test Project", issue.Project.Name);
            ClassicAssert.NotNull(issue.Tracker);
            ClassicAssert.AreEqual("Bug", issue.Tracker.Name);
            ClassicAssert.NotNull(issue.Status);
            ClassicAssert.AreEqual("New", issue.Status.Name);
            ClassicAssert.NotNull(issue.Priority);
            ClassicAssert.AreEqual("Normal", issue.Priority.Name);
            ClassicAssert.NotNull(issue.Author);
            ClassicAssert.AreEqual("John Doe", issue.Author.Name);
            ClassicAssert.NotNull(issue.AssignedTo);
            ClassicAssert.AreEqual("Jane Smith", issue.AssignedTo.Name);
            ClassicAssert.NotNull(issue.FixedVersion);
            ClassicAssert.AreEqual("Version 1.0", issue.FixedVersion.Name);
            ClassicAssert.AreEqual("Test Issue", issue.Subject);
            ClassicAssert.AreEqual("This is a test issue", issue.Description);
            ClassicAssert.AreEqual("2023-01-01", issue.StartDate);
            ClassicAssert.AreEqual("2023-02-01", issue.DueDate);
            ClassicAssert.AreEqual(50, issue.DoneRatio);
            Assert.That(issue.IsPrivate, Is.False);
            ClassicAssert.NotNull(issue.EstimatedHours);
            ClassicAssert.AreEqual(10.5, issue.EstimatedHours.Value.GetDouble());
            ClassicAssert.NotNull(issue.CustomFields);
            ClassicAssert.AreEqual(1, issue.CustomFields.Count);
            ClassicAssert.AreEqual("Severity", issue.CustomFields[0].Name);
            ClassicAssert.AreEqual("High", issue.CustomFields[0].Value.Value.GetString());
            ClassicAssert.NotNull(issue.Relations);
            ClassicAssert.AreEqual(1, issue.Relations.Count);
            ClassicAssert.AreEqual(1, issue.Relations[0].IssueId);
            ClassicAssert.AreEqual(2, issue.Relations[0].IssueToId);
            ClassicAssert.AreEqual("relates", issue.Relations[0].RelationType);
            ClassicAssert.NotNull(issue.Parent);
            ClassicAssert.AreEqual(10, issue.Parent.Id);
            ClassicAssert.AreEqual("Parent Issue", issue.Parent.Name);
        }

        [UnitTestAttribute(
        Identifier = "C12BB42F-2340-4B8B-A3E5-A1C6A1AE61DF",
        Purpose = "RedmineIssues list with multiple issues is deserialized correctly",
        PostCondition = "All issues and pagination information are properly parsed")]
        [Test]
        public void TestRedmineIssuesDeserialization()
        {
            string json = @"{
                ""issues"": [
                    {
                        ""id"": 1,
                        ""subject"": ""Issue 1"",
                        ""project"": { ""id"": 1, ""name"": ""Project 1"" },
                        ""tracker"": { ""id"": 1, ""name"": ""Bug"" },
                        ""status"": { ""id"": 1, ""name"": ""New"" },
                        ""priority"": { ""id"": 2, ""name"": ""Normal"" },
                        ""author"": { ""id"": 1, ""name"": ""Author 1"" },
                        ""created_on"": ""2023-01-01T10:00:00Z"",
                        ""updated_on"": ""2023-06-01T15:30:00Z"",
                        ""custom_fields"": [],
                        ""relations"": []
                    },
                    {
                        ""id"": 2,
                        ""subject"": ""Issue 2"",
                        ""project"": { ""id"": 1, ""name"": ""Project 1"" },
                        ""tracker"": { ""id"": 2, ""name"": ""Feature"" },
                        ""status"": { ""id"": 2, ""name"": ""In Progress"" },
                        ""priority"": { ""id"": 3, ""name"": ""High"" },
                        ""author"": { ""id"": 2, ""name"": ""Author 2"" },
                        ""created_on"": ""2023-01-15T11:00:00Z"",
                        ""updated_on"": ""2023-06-15T16:30:00Z"",
                        ""custom_fields"": [],
                        ""relations"": []
                    }
                ],
                ""total_count"": 2,
                ""offset"": 0,
                ""limit"": 25
            }";

            var issues = JsonSerializer.Deserialize<RedmineIssues>(json);

            ClassicAssert.NotNull(issues);
            ClassicAssert.NotNull(issues.Issues);
            ClassicAssert.AreEqual(2, issues.Issues.Count);
            ClassicAssert.AreEqual(2, issues.TotalCount);
            ClassicAssert.AreEqual(0, issues.Offset);
            ClassicAssert.AreEqual(25, issues.Limit);
            ClassicAssert.AreEqual("Issue 1", issues.Issues[0].Subject);
            ClassicAssert.AreEqual("Issue 2", issues.Issues[1].Subject);
            ClassicAssert.AreEqual("Bug", issues.Issues[0].Tracker.Name);
            ClassicAssert.AreEqual("Feature", issues.Issues[1].Tracker.Name);
        }

        [UnitTestAttribute(
        Identifier = "21D61511-45FF-4ABA-8D23-5D59E2F182D8",
        Purpose = "RedmineProject is deserialized correctly",
        PostCondition = "All project properties are properly parsed")]
        [Test]
        public void TestRedmineProjectDeserialization()
        {
            string json = @"{
                ""id"": 1,
                ""name"": ""Test Project"",
                ""identifier"": ""test-project"",
                ""description"": ""A test project description"",
                ""status"": 1,
                ""is_public"": true,
                ""inherit_members"": false,
                ""created_on"": ""2023-01-01T10:00:00Z"",
                ""updated_on"": ""2023-06-01T15:30:00Z"",
                ""parent"": {
                    ""id"": 2,
                    ""name"": ""Parent Project""
                }
            }";

            var project = JsonSerializer.Deserialize<RedmineProject>(json);

            ClassicAssert.NotNull(project);
            ClassicAssert.AreEqual(1, project.Id);
            ClassicAssert.AreEqual("Test Project", project.Name);
            ClassicAssert.AreEqual("test-project", project.Identifier);
            ClassicAssert.AreEqual("A test project description", project.Description);
            ClassicAssert.AreEqual(1, project.Status);
            ClassicAssert.IsTrue(project.IsPublic);
            ClassicAssert.IsFalse(project.InheritMembers);
            ClassicAssert.AreEqual(new DateTime(2023, 1, 1, 10, 0, 0, DateTimeKind.Utc), project.CreatedOn);
            ClassicAssert.AreEqual(new DateTime(2023, 6, 1, 15, 30, 0, DateTimeKind.Utc), project.UpdatedOn);
            ClassicAssert.NotNull(project.Parent);
            ClassicAssert.AreEqual(2, project.Parent.Id);
            ClassicAssert.AreEqual("Parent Project", project.Parent.Name);
        }

        [UnitTestAttribute(
        Identifier = "9CC3AD74-0056-4CF7-A20E-C150D80F9FAA",
        Purpose = "RedmineTracker is deserialized correctly",
        PostCondition = "All tracker properties including default status are properly parsed")]
        [Test]
        public void TestRedmineTrackerDeserialization()
        {
            string json = @"{
                ""id"": 1,
                ""name"": ""Bug"",
                ""default_status"": {
                    ""id"": 1,
                    ""name"": ""New""
                },
                ""description"": ""Bug tracker description""
            }";

            var tracker = JsonSerializer.Deserialize<RedmineTracker>(json);

            ClassicAssert.NotNull(tracker);
            ClassicAssert.AreEqual(1, tracker.Id);
            ClassicAssert.AreEqual("Bug", tracker.Name);
            ClassicAssert.NotNull(tracker.DefaultStatus);
            ClassicAssert.AreEqual(1, tracker.DefaultStatus.Id);
            ClassicAssert.AreEqual("New", tracker.DefaultStatus.Name);
            ClassicAssert.AreEqual("Bug tracker description", tracker.Description);
        }

        [UnitTestAttribute(
        Identifier = "7C0E3033-2A7A-4235-BB7D-1860ADAEA1D7",
        Purpose = "RedmineProjects list with multiple projects is deserialized correctly",
        PostCondition = "All projects and pagination information are properly parsed")]
        [Test]
        public void TestRedmineProjectsDeserialization()
        {
            string json = @"{
                ""projects"": [
                    {
                        ""id"": 1,
                        ""name"": ""Project 1"",
                        ""identifier"": ""project-1"",
                        ""description"": ""First test project"",
                        ""status"": 1,
                        ""is_public"": true,
                        ""inherit_members"": false,
                        ""created_on"": ""2023-01-01T10:00:00Z"",
                        ""updated_on"": ""2023-06-01T15:30:00Z""
                    },
                    {
                        ""id"": 2,
                        ""name"": ""Project 2"",
                        ""identifier"": ""project-2"", 
                        ""description"": ""Second test project"",
                        ""status"": 1,
                        ""is_public"": false,
                        ""inherit_members"": true,
                        ""created_on"": ""2023-02-01T11:00:00Z"",
                        ""updated_on"": ""2023-07-01T16:30:00Z"",
                        ""parent"": {
                            ""id"": 1,
                            ""name"": ""Project 1""
                        }
                    }
                ],
                ""total_count"": 2,
                ""offset"": 0,
                ""limit"": 25
            }";

            var projects = JsonSerializer.Deserialize<RedmineProjects>(json);

            ClassicAssert.NotNull(projects);
            ClassicAssert.NotNull(projects.Projects);
            ClassicAssert.AreEqual(2, projects.Projects.Count);
            ClassicAssert.AreEqual(2, projects.TotalCount);
            ClassicAssert.AreEqual(0, projects.Offset);
            ClassicAssert.AreEqual(25, projects.Limit);

            // Verify first project
            ClassicAssert.AreEqual(1, projects.Projects[0].Id);
            ClassicAssert.AreEqual("Project 1", projects.Projects[0].Name);
            ClassicAssert.AreEqual("project-1", projects.Projects[0].Identifier);
            ClassicAssert.AreEqual("First test project", projects.Projects[0].Description);
            ClassicAssert.IsTrue(projects.Projects[0].IsPublic);
            ClassicAssert.IsFalse(projects.Projects[0].InheritMembers);
            ClassicAssert.IsNull(projects.Projects[0].Parent);

            // Verify second project
            ClassicAssert.AreEqual(2, projects.Projects[1].Id);
            ClassicAssert.AreEqual("Project 2", projects.Projects[1].Name);
            ClassicAssert.AreEqual("project-2", projects.Projects[1].Identifier);
            ClassicAssert.AreEqual("Second test project", projects.Projects[1].Description);
            ClassicAssert.IsFalse(projects.Projects[1].IsPublic);
            ClassicAssert.IsTrue(projects.Projects[1].InheritMembers);
            ClassicAssert.NotNull(projects.Projects[1].Parent);
            ClassicAssert.AreEqual(1, projects.Projects[1].Parent.Id);
            ClassicAssert.AreEqual("Project 1", projects.Projects[1].Parent.Name);
        }

        [UnitTestAttribute(
        Identifier = "6FE12BB3-58C2-41FE-BFFB-0105CC5299F6",
        Purpose = "RedmineTrackers list with multiple trackers is deserialized correctly",
        PostCondition = "All trackers are properly parsed")]
        [Test]
        public void TestRedmineTrackersDeserialization()
        {
            string json = @"{
                ""trackers"": [
                    {
                        ""id"": 1,
                        ""name"": ""Bug"",
                        ""default_status"": {
                            ""id"": 1,
                            ""name"": ""New""
                        },
                        ""description"": ""Bug tracker""
                    },
                    {
                        ""id"": 2,
                        ""name"": ""Feature"",
                        ""default_status"": {
                            ""id"": 1,
                            ""name"": ""New""
                        },
                        ""description"": ""Feature tracker""
                    },
                    {
                        ""id"": 3,
                        ""name"": ""Support"",
                        ""default_status"": {
                            ""id"": 2,
                            ""name"": ""Open""
                        },
                        ""description"": ""Support request tracker""
                    }
                ]
            }";

            var trackers = JsonSerializer.Deserialize<RedmineTrackers>(json);

            ClassicAssert.NotNull(trackers);
            ClassicAssert.NotNull(trackers.Trackers);
            ClassicAssert.AreEqual(3, trackers.Trackers.Count);

            // Verify first tracker
            ClassicAssert.AreEqual(1, trackers.Trackers[0].Id);
            ClassicAssert.AreEqual("Bug", trackers.Trackers[0].Name);
            ClassicAssert.AreEqual("Bug tracker", trackers.Trackers[0].Description);
            ClassicAssert.NotNull(trackers.Trackers[0].DefaultStatus);
            ClassicAssert.AreEqual(1, trackers.Trackers[0].DefaultStatus.Id);
            ClassicAssert.AreEqual("New", trackers.Trackers[0].DefaultStatus.Name);

            // Verify second tracker
            ClassicAssert.AreEqual(2, trackers.Trackers[1].Id);
            ClassicAssert.AreEqual("Feature", trackers.Trackers[1].Name);
            ClassicAssert.AreEqual("Feature tracker", trackers.Trackers[1].Description);

            // Verify third tracker
            ClassicAssert.AreEqual(3, trackers.Trackers[2].Id);
            ClassicAssert.AreEqual("Support", trackers.Trackers[2].Name);
            ClassicAssert.AreEqual("Support request tracker", trackers.Trackers[2].Description);
            ClassicAssert.AreEqual(2, trackers.Trackers[2].DefaultStatus.Id);
            ClassicAssert.AreEqual("Open", trackers.Trackers[2].DefaultStatus.Name);
        }

        [UnitTestAttribute(
        Identifier = "E7F89012-3456-7890-ABCD-EF0123456789",
        Purpose = "ShouldIgnoreIssue correctly filters issues based on configuration",
        PostCondition = "Issues are correctly filtered based on status and custom fields")]
        [Test]
        public void TestShouldIgnoreIssue()
        {
            var issue = CreateIssue(1, "SoftwareRequirement", ("Priority", "Low"));
            SetupIssues(issue);
            InitializePlugin("""
                [IncludedItemFilter]
                Status = ["New", "In Progress"]
                [ExcludedItemFilter]
                Priority = ["Low"]
                """);

            issue.Status.Name = "Closed";
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().EliminationReason, Does.Contain("Closed"));

            issue.Status.Name = "New";
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().EliminationReason, Does.Contain("Low"));
        }

        #endregion

        #region RedmineSLMSPlugin Tests

        [UnitTestAttribute(
        Identifier = "59B29E15-E8D0-4AC0-9842-85F4798BE9BE",
        Purpose = "RedmineSLMSPlugin is created successfully",
        PostCondition = "No exception is thrown and plugin has correct name and description")]
        [Test]
        public void TestRedmineSLMSPluginCreation()
        {
            ClassicAssert.AreEqual("RedmineSLMSPlugin", plugin.Name);
            ClassicAssert.AreEqual("A plugin that can interrogate Redmine via its REST API to retrieve information needed by RoboClerk to create documentation.", plugin.Description);
        }

        [UnitTestAttribute(
        Identifier = "D0E1F2F3-B456-789A-D456-0123ABCDEF01",
        Purpose = "RedmineSLMSPlugin initialization works with valid configuration",
        PostCondition = "Plugin is initialized without throwing exceptions")]
        [Test]
        public void TestRedmineSLMSPluginInitialization()
        {
            InitializePlugin();
            redmineClient.Received(1).Configure("http://localhost:3001/", "test_api_key");
        }

        [UnitTestAttribute(
            Identifier = "293636d9-8c0f-43bd-b36d-7613d296c082",
            Purpose = "Redmine refresh reads custom fields using the mappings for each tracker",
            PostCondition = "Mapped fields populate their expected items, omitted mappings use the original labels, and the command-line label takes precedence")]
        [Test]
        public void TestRefreshItemsUsesPerTrackerFieldMappings()
        {
            configuration.ConfigOverrideOrDefault("Redmine.DocContent.fields.category", Arg.Any<string>()).Returns("Chapter");
            InitializePlugin("""
                [SoftwareRequirement.fields]
                category = "Subsystem"

                [DocumentationRequirement.fields]
                category = "Audience"

                [DocContent.fields]
                category = "Section"

                [SoftwareSystemTest.fields]
                test_method = "Execution method"

                [Anomaly.fields]
                severity = "Customer impact"

                [Risk.fields]
                severity = "Impact rating"

                [SOUP.fields]
                manufacturer = "Supplier"
                """);
            SetupIssues(
                CreateIssue(1, "SystemRequirement", ("Functional Area", "System")),
                CreateIssue(2, "SoftwareRequirement", ("Subsystem", "Reporting"), ("Functional Area", "Legacy")),
                CreateIssue(3, "Documentation", ("Audience", "Operators")),
                CreateIssue(4, "SoftwareSystemTest", ("Execution method", "Automated"), ("Test Method", "Manual")),
                CreateIssue(5, "Bug", ("Customer impact", "High"), ("Justification", "Accepted")),
                CreateIssue(6, "Risk", ("Impact rating", "3-High"), ("Hazard Probability", "2-Low")),
                CreateIssue(7, "SOUP", ("Supplier", "Example Vendor"), ("Version", "2.1")),
                CreateIssue(8, "DocContent", ("Chapter", "Installation"), ("Section", "Legacy")));

            plugin.RefreshItems();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(plugin.GetSystemRequirements().Single().ItemCategory, Is.EqualTo("System"));
                Assert.That(plugin.GetSoftwareRequirements().Single().ItemCategory, Is.EqualTo("Reporting"));
                Assert.That(plugin.GetDocumentationRequirements().Single().ItemCategory, Is.EqualTo("Operators"));
                Assert.That(plugin.GetDocContents().Single().ItemCategory, Is.EqualTo("Installation"));
                Assert.That(plugin.GetSoftwareSystemTests().Single().TestCaseAutomated, Is.True);
                Assert.That(plugin.GetAnomalies().Single().AnomalySeverity, Is.EqualTo("High"));
                Assert.That(plugin.GetAnomalies().Single().AnomalyJustification, Is.EqualTo("Accepted"));
                Assert.That(plugin.GetRisks().Single().RiskSeverityScore, Is.EqualTo(3));
                Assert.That(plugin.GetRisks().Single().RiskOccurenceScore, Is.EqualTo(2));
                Assert.That(plugin.GetSOUP().Single().SOUPManufacturer, Is.EqualTo("Example Vendor"));
                Assert.That(plugin.GetSOUP().Single().SOUPVersion, Is.EqualTo("2.1"));
            }
        }

        [UnitTestAttribute(
            Identifier = "03201269-ec00-46c5-9ef5-b6ae9def6dec",
            Purpose = "Redmine custom labels can supply document values that normally come from standard issue fields",
            PostCondition = "Each tracker uses the configured values with the original fields as defaults, and the Redmine issue links still resolve")]
        [Test]
        public void TestRefreshItemsMapsStandardDocumentFields()
        {
            InitializePlugin("""
                [SystemRequirement.fields]
                title = "System Title"

                [SoftwareRequirement.fields]
                title = "Requirement Title"
                description = "Requirement Text"
                assignee = "Requirement Owner"
                project = "Document Project"
                status = "Approval State"
                target_version = "Document Release"
                revision = "Document Revision"
                last_updated = "Review Date"

                [DocumentationRequirement.fields]
                description = "Documentation Text"

                [DocContent.fields]
                content = "Document Body"

                [SoftwareSystemTest.fields]
                title = "Test Name"
                test_steps = "Verification Steps"
                status = "Test State"

                [Anomaly.fields]
                title = "Anomaly Title"
                description = "Reproduction Details"
                assignee = "Triage Owner"
                status = "Review State"

                [Risk.fields]
                failure_mode = "Failure Summary"
                cause_of_failure = "Root Cause"
                control_measure = "Mitigation Summary"
                control_implementation = "Mitigation Details"

                [SOUP.fields]
                name = "Component Name"

                [IncludedItemFilter]
                Status = ["New"]
                """);

            var control = CreateIssue(1, "SystemRequirement", ("System Title", "Controlled export"));
            var requirement = CreateIssue(2, "SoftwareRequirement",
                ("Requirement Title", "Summary export"), ("Requirement Text", "Users can export summaries."),
                ("Requirement Owner", "Mira"), ("Document Project", "Reporting"), ("Approval State", "Approved"),
                ("Document Release", "R2"), ("Document Revision", "Rev B"), ("Review Date", "2026-02-10"));
            var fallback = CreateIssue(9, "SoftwareRequirement",
                ("Requirement Title", null), ("Requirement Text", ""), ("Review Date", ""));
            fallback.FixedVersion = new FixedVersion { Name = "R1" };
            var risk = CreateIssue(6, "Risk", ("Failure Summary", "No export"), ("Root Cause", "Disk full"),
                ("Mitigation Summary", "Check free space"), ("Mitigation Details", "Verify disk capacity before export."));
            risk.Relations.Add(new Relation { IssueId = risk.Id, IssueToId = control.Id, RelationType = "relates" });

            SetupIssues(control, requirement, fallback,
                CreateIssue(3, "Documentation", ("Documentation Text", "Describe export settings.")),
                CreateIssue(4, "SoftwareSystemTest", ("Test Name", "Verify export"), ("Test State", "Ready"),
                    ("Verification Steps", "WHEN: Export the summary\nTHEN: A file is created")),
                CreateIssue(5, "Bug", ("Anomaly Title", "Export fails"), ("Reproduction Details", "Retry an export."),
                    ("Triage Owner", "Ada"), ("Review State", "Reviewed")),
                risk,
                CreateIssue(7, "SOUP", ("Component Name", "Export Library")),
                CreateIssue(8, "DocContent", ("Document Body", "Export instructions")));

            plugin.RefreshItems();
            redmineClient.DidNotReceive().Get<RedmineIssues>(Arg.Is<RestRequest>(request =>
                request.Parameters.Any(parameter => parameter.Name == "issue_id")));

            var mappedRequirement = plugin.GetSoftwareRequirements().Single(item => item.ItemID == "2");
            var fallbackRequirement = plugin.GetSoftwareRequirements().Single(item => item.ItemID == "9");
            var testCase = plugin.GetSoftwareSystemTests().Single();
            var anomaly = plugin.GetAnomalies().Single();
            var mappedRisk = plugin.GetRisks().Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(plugin.GetSystemRequirements().Single().ItemTitle, Is.EqualTo("Controlled export"));
                Assert.That(mappedRequirement.ItemTitle, Is.EqualTo("Summary export"));
                Assert.That(mappedRequirement.RequirementDescription, Is.EqualTo("Users can export summaries."));
                Assert.That(mappedRequirement.RequirementAssignee, Is.EqualTo("Mira"));
                Assert.That(mappedRequirement.ItemProject, Is.EqualTo("Reporting"));
                Assert.That(mappedRequirement.RequirementState, Is.EqualTo("Approved"));
                Assert.That(mappedRequirement.ItemStatus, Is.EqualTo("Approved"));
                Assert.That(mappedRequirement.ItemTargetVersion, Is.EqualTo("R2"));
                Assert.That(mappedRequirement.ItemRevision, Is.EqualTo("Rev B"));
                Assert.That(mappedRequirement.ItemLastUpdated, Is.EqualTo(new DateTime(2026, 2, 10)));
                Assert.That(mappedRequirement.Link, Is.EqualTo(new Uri("http://localhost:3001/issues/2")));
                Assert.That(fallbackRequirement.ItemTitle, Is.EqualTo(fallback.Subject));
                Assert.That(fallbackRequirement.RequirementDescription, Is.Empty);
                Assert.That(fallbackRequirement.ItemLastUpdated, Is.EqualTo(fallback.UpdatedOn));
                Assert.That(fallbackRequirement.ItemTargetVersion, Is.EqualTo("R1"));
                Assert.That(plugin.GetDocumentationRequirements().Single().RequirementDescription, Is.EqualTo("Describe export settings."));
                Assert.That(plugin.GetDocContents().Single().DocContent, Is.EqualTo("Export instructions"));
                Assert.That(testCase.ItemTitle, Is.EqualTo("Verify export"));
                Assert.That(testCase.TestCaseState, Is.EqualTo("Ready"));
                Assert.That(testCase.TestCaseSteps.Single().Action, Is.EqualTo("WHEN: Export the summary"));
                Assert.That(testCase.TestCaseSteps.Single().ExpectedResult, Is.EqualTo("THEN: A file is created"));
                Assert.That(anomaly.ItemTitle, Is.EqualTo("Export fails"));
                Assert.That(anomaly.AnomalyDetailedDescription, Is.EqualTo("Retry an export."));
                Assert.That(anomaly.AnomalyState, Is.EqualTo("Reviewed"));
                Assert.That(anomaly.AnomalyAssignee, Is.EqualTo("Ada"));
                Assert.That(mappedRisk.RiskFailureMode, Is.EqualTo("No export"));
                Assert.That(mappedRisk.RiskCauseOfFailure, Is.EqualTo("Disk full"));
                Assert.That(mappedRisk.RiskControlMeasure, Is.EqualTo("Check free space"));
                Assert.That(mappedRisk.RiskControlImplementation, Is.EqualTo("Verify disk capacity before export."));
                Assert.That(mappedRisk.LinkedItems.Single().TargetID, Is.EqualTo("1"));
                Assert.That(mappedRisk.LinkedItems.Single().LinkType, Is.EqualTo(ItemLinkType.RiskControl));
                Assert.That(plugin.GetSOUP().Single().SOUPName, Is.EqualTo("Export Library"));
            }
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "f6100fa9-2634-44c5-8c84-024d026fd6f5",
            Purpose = "Preview resolves configured sources, CLI overrides, dropdowns and the linked risk control using targeted GET requests",
            PostCondition = "The report distinguishes duplicate source names, displays the converted score and linked values and suggests valid TOML without modifying the import")]
        public void TestPreviewRiskMappings()
        {
            configuration.ConfigOverrideOrDefault("Redmine.Risk.fields.failure_mode", Arg.Any<string>()).Returns("standard:Description");
            InitializePlugin("""
                [Risk.fields]
                cause_of_failure = "Subject"
                severity = "Impact Rating"
                """);
            var risk = CreateIssue(41, "Risk", ("Subject", "Loose cable"), ("Impact Rating", "3-High"),
                ("Unused field", "Available"));
            risk.Relations.Add(new Relation { IssueId = 41, IssueToId = 42, RelationType = "relates" });
            var control = CreateIssue(42, "SystemRequirement");
            control.Subject = "Secure the cable";
            SetupIssues(CreateIssue(5, "SoftwareRequirement"));
            plugin.RefreshItems();
            var original = plugin.GetSoftwareRequirements().Single();
            redmineClient.ClearReceivedCalls();
            SetupIssues(risk, control);

            var preview = plugin.PreviewItem("41");

            var mappings = preview.Mappings.ToDictionary(m => m.Target);
            var snippet = TomlSerializer.Deserialize<TomlTable>(preview.SuggestedConfiguration);
            var suggested = (TomlTable)((TomlTable)snippet["Risk"])["fields"];
            using (Assert.EnterMultipleScope())
            {
                Assert.That(preview.HasErrors, Is.False);
                Assert.That(preview.AvailableFields.Select(f => f.Source), Does.Contain("standard:subject")
                    .And.Contain("custom:Subject").And.Contain("custom:Unused field"));
                Assert.That(mappings["Risk.fields.failure_mode"].Value, Is.EqualTo(risk.Description));
                Assert.That(mappings["Risk.fields.cause_of_failure"].Source, Is.EqualTo("custom:Subject"));
                Assert.That(mappings["Risk.fields.cause_of_failure"].Value, Is.EqualTo("Loose cable"));
                Assert.That(mappings["Risk.fields.severity"].RawValue.ToString(), Is.EqualTo("3-High"));
                Assert.That(mappings["Risk.fields.severity"].Value, Is.EqualTo(3));
                Assert.That(mappings["Risk.fields.control_measure"].Source, Does.Contain("42"));
                Assert.That(mappings["Risk.fields.control_measure"].Value, Is.EqualTo(control.Subject));
                Assert.That(suggested["severity"], Is.EqualTo("custom:Impact Rating"));
                Assert.That(suggested.ContainsKey("control_measure"), Is.False);
                Assert.That(plugin.GetRisks(), Is.Empty);
                Assert.That(plugin.GetSoftwareRequirements().Single(), Is.SameAs(original));
            }
            redmineClient.Received(2).Get<RedmineIssues>(Arg.Is<RestRequest>(request =>
                request.Method == Method.Get && request.Resource == "issues.json"
                && request.Parameters.Any(p => p.Name == "issue_id")));
            redmineClient.DidNotReceive().Get<RedmineProjects>(Arg.Any<RestRequest>());
            redmineClient.DidNotReceive().Get<RedmineTrackers>(Arg.Any<RestRequest>());
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "fc06285d-1f61-4da4-9c16-e37b9fde65f6",
            Purpose = "Control mappings on a risk ticket only require a linked lookup when a value is missing",
            PostCondition = "Direct mappings avoid the extra request and missing values share one lookup of the linked control")]
        public void TestPreviewReadsLinkedControlOnlyWhenNeeded()
        {
            InitializePlugin("""
                [Risk.fields]
                control_measure = "Mitigation"
                control_implementation = "Action"
                """);
            var risk = CreateIssue(20, "Risk", ("Mitigation", "Review"), ("Action", "Check inputs"));
            var control = CreateIssue(21, "SoftwareRequirement");
            risk.Relations.Add(new Relation { IssueId = 20, IssueToId = 21, RelationType = "relates" });
            SetupIssues(risk, control);

            var direct = plugin.PreviewItem("20");
            redmineClient.Received(1).Get<RedmineIssues>(Arg.Any<RestRequest>());
            Assert.That(direct.Mappings.Single(m => m.Target == "Risk.fields.control_measure").Value, Is.EqualTo("Review"));
            Assert.That(direct.Mappings.Single(m => m.Target == "Risk.fields.control_implementation").Value, Is.EqualTo("Check inputs"));

            risk.CustomFields.Clear();
            var fallback = plugin.PreviewItem("20");
            redmineClient.Received(3).Get<RedmineIssues>(Arg.Any<RestRequest>());
            var measure = fallback.Mappings.Single(m => m.Target == "Risk.fields.control_measure");
            Assert.That(measure.Status, Is.EqualTo(PreviewStatus.Warning));
            Assert.That(measure.Value, Is.EqualTo(control.Subject));
            Assert.That(fallback.Mappings.Single(m => m.Target == "Risk.fields.control_implementation").Value, Is.EqualTo(control.Description));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "51fb9207-3c2a-4c7a-9bef-c41f6a45488c",
            Purpose = "An expected result without an action is reported against the mapped test steps",
            PostCondition = "Preview and import identify the same ticket and field and import retains no partial results")]
        public void TestInvalidTestStepsHaveMappingContext()
        {
            InitializePlugin("""
                [SoftwareSystemTest.fields]
                test_steps = "Instructions"
                """);
            SetupIssues(CreateIssue(1, "SystemRequirement"),
                CreateIssue(2, "SoftwareSystemTest", ("Instructions", "\nthen: Unexpected result")));

            var preview = plugin.PreviewItem("2");
            var error = Assert.Throws<FormatException>(() => plugin.RefreshItems());
            var mapping = preview.Mappings.Single(m => m.Status == PreviewStatus.Error);

            Assert.That(mapping.Target, Is.EqualTo("SoftwareSystemTest.fields.test_steps"));
            Assert.That(mapping.Message, Does.Contain("issue 2").And.Contain("Instructions").And.Contain("action"));
            Assert.That(error.Message, Is.EqualTo(mapping.Message));
            Assert.That(plugin.GetSystemRequirements(), Is.Empty);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "38ade044-2dcc-40a0-8e58-ae3640b64be9",
            Purpose = "A suggested revision override can be used verbatim without changing date formatting",
            PostCondition = "The explicit timestamp source is preserved while the default local revision stays implicit")]
        public void TestPreviewRevisionSuggestionRoundTrip()
        {
            var issue = CreateIssue(6, "Risk");
            SetupIssues(issue);
            InitializePlugin();
            Assert.That(plugin.PreviewItem("6").SuggestedConfiguration, Does.Not.Contain("revision"));

            InitializePlugin("""
                [Risk.fields]
                revision = "Updated on"
                """);
            var preview = plugin.PreviewItem("6");
            Assert.That(preview.SuggestedConfiguration, Does.Contain("revision").And.Contain("standard:updated_on"));

            InitializePlugin(preview.SuggestedConfiguration);
            plugin.RefreshItems();
            Assert.That(plugin.GetRisks().Single().ItemRevision, Is.EqualTo(issue.UpdatedOn.Value.ToString("O")));
            redmineClient.Received(1).Get<RedmineProjects>(Arg.Any<RestRequest>());
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "2cbfee18-28a0-42ed-81a2-e1af0d923f32",
            Purpose = "Preview collects independent format errors and warnings without stopping at the first invalid mapping",
            PostCondition = "All bad values, missing overrides and valid results are shown together and incompatible fields are omitted from the TOML suggestion")]
        public void TestPreviewCollectsAllMappingProblems()
        {
            InitializePlugin("""
                [Risk.fields]
                last_updated = "Review Date"
                failure_mode = "Absent field"
                severity = "Impact"
                probability = "Chance"
                detectability = "Missing choice"
                """);
            var risk = CreateIssue(10, "Risk", ("Review Date", "Yesterday"), ("Impact", "High"),
                ("Chance", new[] { "1", "2" }), ("Detection Method", new[] { "A", "B" }));
            SetupIssues(risk);

            var result = plugin.PreviewItem("10");
            var fields = result.Mappings.ToDictionary(m => m.Target);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.HasErrors, Is.True);
                Assert.That(result.Mappings.Count(m => m.Status == PreviewStatus.Error), Is.EqualTo(3));
                Assert.That(fields["Risk.fields.last_updated"].Message, Does.Contain("ISO 8601"));
                Assert.That(fields["Risk.fields.severity"].Message, Does.Contain("3-High"));
                Assert.That(fields["Risk.fields.severity"].Value, Is.Null);
                Assert.That(fields["Risk.fields.probability"].Message, Does.Contain("multi-select"));
                Assert.That(fields["Risk.fields.detectability"].Status, Is.EqualTo(PreviewStatus.Warning));
                Assert.That(fields["Risk.fields.failure_mode"].Message, Does.Contain("standard:subject"));
                Assert.That(fields["Risk.fields.failure_mode"].Value, Is.EqualTo(risk.Subject));
                Assert.That(fields["Risk.fields.detection_method"].Status, Is.EqualTo(PreviewStatus.Warning));
                Assert.That(fields["Risk.fields.detection_method"].Value, Is.EqualTo("A, B"));
                Assert.That(fields["Risk.fields.residual_probability"].Status, Is.EqualTo(PreviewStatus.Unset));
                Assert.That(fields["Risk.fields.residual_probability"].Value, Is.Null);
                Assert.That(result.SuggestedConfiguration, Does.Not.Contain("severity").And.Not.Contain("Absent field"));
            }
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "85d037c4-8f8d-4cfe-b3db-2dbf68a17fc3",
            Purpose = "The mapping preview uses the configured tracker labels and the same item builders as the Redmine import",
            PostCondition = "All eight trackers expose their document fields and representative converted values match a normal import")]
        public void TestPreviewAllTrackers()
        {
            InitializePlugin();
            var issues = new[]
            {
                CreateIssue(1, "SystemRequirement"),
                CreateIssue(2, "SoftwareRequirement", ("Functional Area", "Reports")),
                CreateIssue(3, "Documentation"),
                CreateIssue(4, "SoftwareSystemTest", ("Test Method", "Other"), ("Identifier", "A, B")),
                CreateIssue(5, "Bug", ("Severity", "High")),
                CreateIssue(6, "Risk", ("Hazard Severity", "3-High")),
                CreateIssue(7, "SOUP", ("Linked Library", "1")),
                CreateIssue(8, "DocContent")
            };
            issues[3].Description = "WHEN: Open report\nTHEN: Report opens";
            issues[3].Relations.Add(new Relation { IssueId = 4, IssueToId = 2, RelationType = "relates" });
            SetupIssues(issues);
            var reports = issues.Select(issue => plugin.PreviewItem(issue.Id.ToString())).ToArray();
            var fields = reports.SelectMany(r => r.Mappings).ToDictionary(m => m.Target);

            plugin.RefreshItems();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(reports.All(r => !r.HasErrors), Is.True);
                Assert.That(fields.Count, Is.EqualTo(87));
                Assert.That(fields["SystemRequirement.fields.title"].Value, Is.EqualTo(plugin.GetSystemRequirements().Single().ItemTitle));
                Assert.That(fields["SoftwareRequirement.fields.category"].Value, Is.EqualTo(plugin.GetSoftwareRequirements().Single().ItemCategory));
                Assert.That(fields["DocumentationRequirement.fields.description"].Value, Is.EqualTo(plugin.GetDocumentationRequirements().Single().RequirementDescription));
                Assert.That(fields["SoftwareSystemTest.fields.test_method"].Value, Is.EqualTo("Manual"));
                Assert.That(fields["SoftwareSystemTest.fields.test_method"].Status, Is.EqualTo(PreviewStatus.Warning));
                Assert.That(((List<TestStep>)fields["SoftwareSystemTest.fields.test_steps"].Value).Single().ExpectedResult,
                    Is.EqualTo(plugin.GetSoftwareSystemTests().Single().TestCaseSteps.Single().ExpectedResult));
                Assert.That(fields["Anomaly.fields.severity"].Value, Is.EqualTo(plugin.GetAnomalies().Single().AnomalySeverity));
                Assert.That(fields["Risk.fields.severity"].Value, Is.EqualTo(plugin.GetRisks().Single().RiskSeverityScore));
                Assert.That(fields["SOUP.fields.linked_library"].Value, Is.EqualTo(plugin.GetSOUP().Single().SOUPLinkedLib));
                Assert.That(fields["DocContent.fields.content"].Value, Is.EqualTo(plugin.GetDocContents().Single().DocContent));
            }
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "143f6b3a-3a10-49dc-8438-3dc3977a7097",
            Purpose = "Preview handles malformed IDs, inaccessible tickets and unconfigured trackers without importing unrelated issues",
            PostCondition = "Each problem has an actionable diagnostic and a ticket with an unknown tracker still exposes its available field names")]
        public void TestPreviewIssueDiagnostics()
        {
            InitializePlugin();
            SetupIssues(CreateIssue(42, "Unconfigured", ("Notes", "Example")));
            Assert.That(plugin.PreviewItem("-1").HasErrors, Is.True);
            redmineClient.DidNotReceive().Get<RedmineIssues>(Arg.Any<RestRequest>());

            var missing = plugin.PreviewItem("41");
            var unknown = plugin.PreviewItem("42");
            Assert.That(missing.Diagnostics.Single().Message, Does.Contain("not found"));
            Assert.That(unknown.Diagnostics.Single().Message, Does.Contain("Unconfigured"));
            Assert.That(unknown.AvailableFields.Select(f => f.Source), Does.Contain("custom:Notes"));
            Assert.That(unknown.Mappings, Is.Empty);
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "12a03abb-7545-41aa-826e-563ddba41098",
            Purpose = "A failed Redmine preview request does not expose the authentication key in server exception text",
            PostCondition = "The error identifies the HTTP status and omits sensitive request details")]
        public void TestPreviewRedactsRequestDetails()
        {
            InitializePlugin();
            redmineClient.Get<RedmineIssues>(Arg.Any<RestRequest>()).Returns<RedmineIssues>(
                _ => throw new HttpRequestException("issues.json?key=test_api_key", null, HttpStatusCode.Forbidden));

            var preview = plugin.PreviewItem("42");

            Assert.That(preview.HasErrors, Is.True);
            Assert.That(preview.Diagnostics.Single().Message, Does.Contain("403").And.Not.Contain("test_api_key"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "dfe51958-b1d1-400b-aaf5-912a13f2a94e",
            Purpose = "Preview distinguishes omitted Redmine fields from actual zero and false values",
            PostCondition = "Only returned fields are listed and missing overrides use the same fallback as the importer")]
        public void TestPreviewOmittedStandardValues()
        {
            InitializePlugin("""
                [SoftwareRequirement.fields]
                title = "standard:done_ratio"
                description = "standard:is_private"
                """);
            var missing = CreateIssue(11, "SoftwareRequirement");
            var present = CreateIssue(12, "SoftwareRequirement");
            present.DoneRatio = 0;
            present.IsPrivate = false;
            SetupIssues(missing, present);

            var absent = plugin.PreviewItem("11");
            var supplied = plugin.PreviewItem("12");
            Assert.That(absent.AvailableFields.Select(f => f.Source), Does.Not.Contain("standard:done_ratio").And.Not.Contain("standard:is_private"));
            Assert.That(absent.Mappings.Single(m => m.Target == "SoftwareRequirement.fields.title").Value, Is.EqualTo(missing.Subject));
            Assert.That(supplied.AvailableFields.Select(f => f.Source), Does.Contain("standard:done_ratio").And.Contain("standard:is_private"));
            Assert.That(supplied.Mappings.Single(m => m.Target == "SoftwareRequirement.fields.title").Value, Is.EqualTo("0"));
            Assert.That(supplied.Mappings.Single(m => m.Target == "SoftwareRequirement.fields.description").Value, Is.EqualTo("False"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "6cfd14f5-8367-471e-9609-facbb8bf60b6",
            Purpose = "SOUP previews show the explanation and its interpreted flag alongside other validation errors",
            PostCondition = "A valid negative explanation produces a false flag and the incompatible Boolean input is reported separately")]
        public void TestPreviewSoupExplanations()
        {
            InitializePlugin();
            SetupIssues(CreateIssue(24, "SOUP", ("Performance Critical?", "This item is not performance critical."),
                ("CyberSecurity Critical?", "true"), ("Installed by end user?", "No")));

            var preview = plugin.PreviewItem("24");
            var fields = preview.Mappings.ToDictionary(m => m.Target);
            var performance = JsonSerializer.SerializeToElement(fields["SOUP.fields.performance_critical"].Value);
            Assert.That(performance.GetProperty("Text").GetString(), Does.Contain("is not"));
            Assert.That(performance.GetProperty("Applies").GetBoolean(), Is.False);
            Assert.That(fields["SOUP.fields.cybersecurity_critical"].Status, Is.EqualTo(PreviewStatus.Error));
            Assert.That(fields["SOUP.fields.installed_by_end_user"].Status, Is.EqualTo(PreviewStatus.Valid));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "3ee24e1d-301e-4569-bc2c-6a30a2e0b2b0",
            Purpose = "A missing linked control ticket does not prevent previewing values mapped directly from the risk",
            PostCondition = "The preview reports the missing control and still evaluates both control fields")]
        public void TestPreviewMissingLinkedControl()
        {
            InitializePlugin("""
                [Risk.fields]
                control_measure = "Mitigation"
                """);
            var risk = CreateIssue(10, "Risk", ("Mitigation", "Check inputs"));
            risk.Relations.Add(new Relation { IssueId = 10, IssueToId = 11, RelationType = "relates" });
            SetupIssues(risk);

            var result = plugin.PreviewItem("10");
            Assert.That(result.HasErrors, Is.False);
            Assert.That(result.Diagnostics.Single().Message, Does.Contain("11"));
            Assert.That(result.Mappings.Single(m => m.Target == "Risk.fields.control_measure").Value, Is.EqualTo("Check inputs"));
            Assert.That(result.Mappings.Single(m => m.Target == "Risk.fields.control_implementation").Status, Is.EqualTo(PreviewStatus.Unset));
        }

        [UnitTestAttribute(
            Identifier = "cd51fefe-13dd-4afd-99b0-632cd443fa35",
            Purpose = "Redmine bare source names select standard fields when a ticket has no matching custom field",
            PostCondition = "Risk subject and description can be swapped and exact custom labels retain priority")]
        [Test]
        public void TestRefreshItemsMapsStandardRiskSources()
        {
            InitializePlugin("""
                [Risk.fields]
                failure_mode = "Description"
                cause_of_failure = "Subject"
                severity = "done_ratio"
                """);
            var standardIssue = CreateIssue(1, "Risk", ("Hazard Severity", "9-High"));
            standardIssue.Subject = "Controller overload";
            standardIssue.Description = "Controller stops";
            standardIssue.DoneRatio = 3;
            var customIssue = CreateIssue(2, "Risk", ("Description", "Custom failure"), ("Subject", "Custom cause"));
            var blankCustomIssue = CreateIssue(3, "Risk", ("Description", null), ("Subject", ""));
            SetupIssues(standardIssue, customIssue, blankCustomIssue);

            plugin.RefreshItems();
            var risksById = plugin.GetRisks().ToDictionary(item => item.ItemID);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(risksById["1"].RiskFailureMode, Is.EqualTo("Controller stops"));
                Assert.That(risksById["1"].RiskCauseOfFailure, Is.EqualTo("Controller overload"));
                Assert.That(risksById["1"].RiskSeverityScore, Is.EqualTo(3));
                Assert.That(risksById["2"].RiskFailureMode, Is.EqualTo("Custom failure"));
                Assert.That(risksById["2"].RiskCauseOfFailure, Is.EqualTo("Custom cause"));
                Assert.That(risksById["3"].RiskFailureMode, Is.EqualTo(blankCustomIssue.Subject));
                Assert.That(risksById["3"].RiskCauseOfFailure, Is.Empty);
            }
        }

        [UnitTestAttribute(
            Identifier = "10048a1b-7b6e-4c6d-9c0d-0493afc8832e",
            Purpose = "Redmine explicit field sources distinguish custom labels from standard issue fields",
            PostCondition = "The selected source is used even when the other source shares its label, including when supplied on the command line")]
        [Test]
        public void TestRefreshItemsMapsExplicitFieldSources()
        {
            configuration.ConfigOverrideOrDefault("Redmine.Risk.fields.failure_mode", Arg.Any<string>())
                .Returns("standard:description");
            InitializePlugin("""
                [Risk.fields]
                failure_mode = "Subject"
                cause_of_failure = "custom:Subject"

                [SoftwareRequirement.fields]
                category = "standard:Category"
                last_updated = "standard:Created on"
                revision = "Target version"
                """);
            var risk = CreateIssue(1, "Risk", ("Description", "Custom description"), ("Subject", "Custom cause"));
            var riskWithoutCustomFields = CreateIssue(2, "Risk");
            var requirement = JsonSerializer.Deserialize<RedmineIssue>("""
                {
                    "id": 3,
                    "tracker": { "id": 2, "name": "SoftwareRequirement" },
                    "status": { "name": "New" },
                    "category": { "id": 4, "name": "Reporting" },
                    "fixed_version": { "name": "Release B" },
                    "created_on": "2026-02-10T10:11:12Z",
                    "updated_on": "2026-03-10T10:11:12Z",
                    "relations": [],
                    "custom_fields": [ { "name": "Category", "value": "Other" } ]
                }
                """);
            SetupIssues(risk, riskWithoutCustomFields, requirement);

            plugin.RefreshItems();
            var risksById = plugin.GetRisks().ToDictionary(item => item.ItemID);
            var mappedRequirement = plugin.GetSoftwareRequirements().Single();

            using (Assert.EnterMultipleScope())
            {
                Assert.That(risksById["1"].RiskFailureMode, Is.EqualTo(risk.Description));
                Assert.That(risksById["1"].RiskCauseOfFailure, Is.EqualTo("Custom cause"));
                Assert.That(risksById["2"].RiskCauseOfFailure, Is.EqualTo(riskWithoutCustomFields.Description));
                Assert.That(mappedRequirement.ItemCategory, Is.EqualTo("Reporting"));
                Assert.That(mappedRequirement.ItemRevision, Is.EqualTo("Release B"));
                Assert.That(mappedRequirement.ItemLastUpdated, Is.EqualTo(requirement.CreatedOn));
            }
        }

        [UnitTestAttribute(
            Identifier = "a0eb3ebd-83f0-4d85-9d2a-f29986237a06",
            Purpose = "Redmine can import multi-select dropdowns into text and report choices that need review",
            PostCondition = "Selected values are joined in text and can be filtered individually. Unknown test methods remain manual with a warning.")]
        [Test]
        [NonParallelizable]
        public void TestRefreshItemsWarnsWhenUsingDropdownValuesAsText()
        {
            InitializePlugin("""
                [SoftwareRequirement.fields]
                description = "Failure Causes"

                [SoftwareSystemTest.fields]
                test_method = "Execution Mode"

                [IncludedItemFilter]
                "Failure Causes" = ["Overheating"]
                """);
            var requirement = CreateIssue(42, "SoftwareRequirement");
            requirement.CustomFields.Add(JsonSerializer.Deserialize<CustomField>("""
                {
                    "id": 5,
                    "name": "Failure Causes",
                    "multiple": true,
                    "value": ["Overheating", "Power loss"]
                }
                """));
            SetupIssues(requirement, CreateIssue(43, "SoftwareSystemTest", ("Execution Mode", "CI job")));

            var previousLogging = NLog.LogManager.Configuration;
            var target = CaptureLogMessages(NLog.LogLevel.Warn);
            try
            {
                plugin.RefreshItems();

                var descriptionWarning = target.Logs.Single(message => message.Contains("SoftwareRequirement.fields.description"));
                var testMethodWarning = target.Logs.Single(message => message.Contains("SoftwareSystemTest.fields.test_method"));
                using (Assert.EnterMultipleScope())
                {
                    Assert.That(plugin.GetSoftwareRequirements().Single().RequirementDescription, Is.EqualTo("Overheating, Power loss"));
                    Assert.That(plugin.GetSoftwareSystemTests().Single().TestCaseAutomated, Is.False);
                    Assert.That(descriptionWarning, Does.Contain("issue 42 field \"Failure Causes\"").And.Contain("multi-select list"));
                    Assert.That(testMethodWarning, Does.Contain("issue 43 field \"Execution Mode\"").And.Contain("unrecognized test method"));
                }
            }
            finally
            {
                NLog.LogManager.Configuration = previousLogging;
            }
        }

        [UnitTestAttribute(
            Identifier = "c891ac39-aa75-480c-b0b1-d040ee90511d",
            Purpose = "Redmine reports invalid risk score choices without retaining a partial import",
            PostCondition = "An invalid score logs the issue, source, mapping, and expected format and leaves the risk list empty")]
        [Test]
        [NonParallelizable]
        public void TestRefreshItemsLogsInvalidMappedRiskScores()
        {
            InitializePlugin("""
                [Risk.fields]
                severity = "Impact Rating"
                """);
            var valid = CreateIssue(1, "Risk", ("Impact Rating", "3-High"));
            var invalid = CreateIssue(42, "Risk", ("Impact Rating", "High"));
            SetupIssues(valid, invalid);

            var previousLogging = NLog.LogManager.Configuration;
            var target = CaptureLogMessages(NLog.LogLevel.Error);
            try
            {
                var invalidScore = Assert.Throws<FormatException>(() => plugin.RefreshItems());
                Assert.That(invalidScore.Message, Does.Contain("issue 42").And.Contain("Impact Rating")
                    .And.Contain("Risk.fields.severity").And.Contain("3-High"));
                Assert.That(target.Logs.Single(), Is.EqualTo(invalidScore.Message));
                Assert.That(plugin.GetRisks(), Is.Empty);

                invalid.CustomFields[0].Value = JsonSerializer.SerializeToElement(new[] { "2", "3" });
                invalid.CustomFields[0].Multiple = true;
                var multipleScores = Assert.Throws<FormatException>(() => plugin.RefreshItems());
                Assert.That(multipleScores.Message, Does.Contain("Risk.fields.severity").And.Contain("multi-select list"));
                Assert.That(target.Logs.Last(), Is.EqualTo(multipleScores.Message));
                Assert.That(plugin.GetRisks(), Is.Empty);
            }
            finally
            {
                NLog.LogManager.Configuration = previousLogging;
            }
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "d567765f-2b77-4b43-a286-aa1e934b9d7c",
            Purpose = "Risk score conversions distinguish a numbered label from a date or timestamp",
            PostCondition = "Preview reports date fields as errors and importing the same ticket never uses a year as a score")]
        public void TestRiskScoresRejectDates()
        {
            InitializePlugin("""
                [Risk.fields]
                severity = "Updated on"
                probability = "Due date"
                detectability = "Impact"
                """);
            var issue = CreateIssue(42, "Risk", ("Impact", "2026-03-15T10:20:00Z"), ("Residual Probability", "2-Low"));
            issue.DueDate = "2026-03-15";
            SetupIssues(issue);

            var preview = plugin.PreviewItem("42");
            var errors = preview.Mappings.Where(m => m.Status == PreviewStatus.Error).ToList();
            Assert.That(errors.Select(m => m.Target), Is.EquivalentTo(new[]
                { "Risk.fields.severity", "Risk.fields.probability", "Risk.fields.detectability" }));
            Assert.That(preview.Mappings.Single(m => m.Target == "Risk.fields.residual_probability").Value, Is.EqualTo(2));
            var error = Assert.Throws<FormatException>(() => plugin.RefreshItems());
            Assert.That(error.Message, Does.Contain("Risk.fields.severity").And.Contain("date or timestamp"));
        }

        [UnitTestAttribute(
            Identifier = "ed1357e9-a09e-434d-b0f7-12e929867aad",
            Purpose = "Redmine distinguishes Boolean values from the narrative explanations used for SOUP flags",
            PostCondition = "A Boolean value supplies linked_library. A Boolean value supplied for a narrative flag causes a mapping error.")]
        [Test]
        public void TestRefreshItemsValidatesMappedSoupFlags()
        {
            InitializePlugin("""
                [SOUP.fields]
                linked_library = "Linked"
                performance_critical = "Criticality Explanation"
                installed_by_end_user = "Installed"
                """);
            var issue = CreateIssue(42, "SOUP",
                ("Linked", "true"), ("Criticality Explanation", "This component is not performance critical."),
                ("Installed", "No"));
            SetupIssues(issue);

            plugin.RefreshItems();
            var component = plugin.GetSOUP().Single();
            Assert.That(component.SOUPLinkedLib, Is.True);
            Assert.That(component.SOUPPerformanceCritical, Is.False);
            Assert.That(component.SOUPInstalledByUser, Is.False);

            foreach (string choice in new[] { "0", "No" })
            {
                issue.CustomFields[1].Value = JsonSerializer.SerializeToElement(choice);
                var error = Assert.Throws<FormatException>(() => plugin.RefreshItems());
                Assert.That(error.Message, Does.Contain("SOUP.fields.performance_critical")
                    .And.Contain("Criticality Explanation").And.Contain("Boolean-style value"));
            }

            issue.CustomFields[1].Value = JsonSerializer.SerializeToElement("This component is performance critical.");
            issue.CustomFields[0].Value = JsonSerializer.SerializeToElement("Sometimes");
            var invalidBoolean = Assert.Throws<FormatException>(() => plugin.RefreshItems());
            Assert.That(invalidBoolean.Message, Does.Contain("SOUP.fields.linked_library").And.Contain("1, 0, true, or false"));
        }

        [UnitTestAttribute(
            Identifier = "c4a31e86-d759-4a72-a17f-fc86483959a0",
            Purpose = "Redmine explains an invalid date supplied through a configured document field",
            PostCondition = "The error identifies the issue and the setting that requires an ISO 8601 value")]
        [Test]
        public void TestRefreshItemsRejectsInvalidMappedLastUpdatedDate()
        {
            InitializePlugin("""
                [SoftwareRequirement.fields]
                last_updated = "Review Date"
                """);
            SetupIssues(CreateIssue(42, "SoftwareRequirement", ("Review Date", "Pending")));

            var error = Assert.Throws<FormatException>(() => plugin.RefreshItems());

            Assert.That(error.Message, Does.Contain("SoftwareRequirement.fields.last_updated")
                .And.Contain("ISO 8601").And.Contain("issue 42").And.Contain("Review Date"));
        }

        [UnitTestAttribute(
            Identifier = "8e6c1a07-7f18-4f57-a877-c7df835416c9",
            Purpose = "Redmine validates field mapping keys and values at initialization",
            PostCondition = "An invalid mapping raises an error that identifies the setting and explains how to correct it")]
        [Test]
        public void TestRedmineRejectsInvalidFieldMappings()
        {
            var invalidMappings = new[]
            {
                (Toml: "severtiy = \"Impact rating\"", Path: "Risk.fields.severtiy", Detail: "Supported keys"),
                (Toml: "severity = 3", Path: "Risk.fields.severity", Detail: "non-empty string"),
                (Toml: "severity = \" \"", Path: "Risk.fields.severity", Detail: "non-empty string"),
                (Toml: "failure_mode = \"standard:subjet\"", Path: "Risk.fields.failure_mode", Detail: "unknown standard field"),
                (Toml: "failure_mode = \"custom:\"", Path: "Risk.fields.failure_mode", Detail: "requires a custom field label")
            };

            foreach (var (toml, path, detail) in invalidMappings)
            {
                var error = Assert.Throws<FormatException>(() => InitializePlugin($"[Risk.fields]\n{toml}"));
                Assert.That(error.Message, Does.Contain(path).And.Contain(detail));
            }
        }

        [UnitTestAttribute(
            Identifier = "4076f09a-45ad-4392-a9d9-6d36e1d372d9",
            Purpose = "Redmine reports missing mapped labels once per refresh using the fields returned for that tracker",
            PostCondition = "A missing label produces one warning with the available labels, a blank field counts as present, and a tracker without issues produces no warning")]
        [Test]
        [NonParallelizable]
        public void TestRefreshItemsWarnsAboutMissingMappedFields()
        {
            InitializePlugin("""
                [SoftwareRequirement.fields]
                category = "Subsytem"

                [Anomaly.fields]
                severity = "Customer impact"

                [Risk.fields]
                severity = "Impact rating"

                [DocContent.fields]
                content = "Description"
                """);
            var issueWithoutFields = CreateIssue(2, "SoftwareRequirement");
            issueWithoutFields.CustomFields = null;
            SetupIssues(
                CreateIssue(1, "SoftwareRequirement", ("Subsystem", "Reporting"), ("Functional Area", "Legacy")),
                issueWithoutFields,
                CreateIssue(3, "Bug", ("Customer impact", null)),
                CreateIssue(4, "DocContent"));

            var previousLogging = NLog.LogManager.Configuration;
            var target = CaptureLogMessages(NLog.LogLevel.Warn);
            try
            {
                plugin.RefreshItems();

                using (Assert.EnterMultipleScope())
                {
                    Assert.That(target.Logs, Has.Count.EqualTo(1));
                    Assert.That(target.Logs.Single(), Does.Contain("SoftwareRequirement.fields.category")
                        .And.Contain("\"Subsytem\"").And.Contain("\"Subsystem\""));
                    Assert.That(plugin.GetSoftwareRequirements().Select(item => item.ItemCategory),
                        Is.EqualTo(new[] { "Unknown", "Unknown" }));
                }
            }
            finally
            {
                NLog.LogManager.Configuration = previousLogging;
            }
        }

        [UnitTestAttribute(
        Identifier = "A6FD94C7-1850-4C88-95F0-F7A4B9EE7225",
        Purpose = "RedmineSLMSPlugin throws when required configuration is missing",
        PostCondition = "Exception is thrown for missing required configuration")]
        [Test]
        public void TestRedmineSLMSPluginMissingConfiguration()
        {
            // Arrange
            var configTable = CreateBaseConfiguration();
            configTable.Remove("RedmineAPIKey");

            // Act & Assert
            ClassicAssert.Throws<Exception>(() => InitializePlugin(config: configTable));
        }

        [UnitTestAttribute(
        Identifier = "6F838C42-D8E4-4FA5-8147-30E87C7633CB",
        Purpose = "ConfigureServices registers IRedmineClient correctly",
        PostCondition = "IRedmineClient is registered in the service collection")]
        [Test]
        public void TestConfigureServices()
        {
            var services = new ServiceCollection();
            plugin.ConfigureServices(services);
            using var provider = services.BuildServiceProvider();
            Assert.That(provider.GetService<IRedmineClient>(), Is.TypeOf<RestSharpRedmineClient>());
        }

        [UnitTestAttribute(
        Identifier = "4D9550F5-A133-46C8-A886-62AC7994A451",
        Purpose = "RedmineSLMSPlugin works with mocked IRedmineClient",
        PostCondition = "Plugin is able to refresh items using the mocked client")]
        [Test]
        public void TestRedmineSLMSPluginWithMockedClient()
        {
            SetupIssues(CreateIssue(1, "SoftwareRequirement"));
            InitializePlugin();
            plugin.RefreshItems();
            Assert.That(plugin.GetSoftwareRequirements().Single().ItemID, Is.EqualTo("1"));
        }

        [Test]
        [UnitTestAttribute(
            Identifier = "a8d2ccdb-1fbb-4fc1-9196-992f2c36e936",
            Purpose = "The Redmine import follows project and issue pagination while preview targets one issue",
            PostCondition = "The project on page two is found, both issues are imported once and preview does not walk the list")]
        public void TestPreviewAndImportReadTheRequestedPages()
        {
            InitializePlugin();
            var first = CreateIssue(101, "SoftwareRequirement");
            var second = CreateIssue(102, "SoftwareRequirement");
            SetupIssues(first, second);

            static int Offset(RestRequest request)
                => Convert.ToInt32(request.Parameters.SingleOrDefault(parameter => parameter.Name == "offset")?.Value);

            redmineClient.Get<RedmineProjects>(Arg.Any<RestRequest>()).Returns(call =>
            {
                int offset = Offset(call.Arg<RestRequest>());
                var project = new RedmineProject { Id = offset + 1, Name = offset == 0 ? "Other" : "TestProject" };
                return new RedmineProjects { Projects = [project], Offset = offset, Limit = 1, TotalCount = 2 };
            });
            redmineClient.Get<RedmineIssues>(Arg.Is<RestRequest>(r => r.Parameters.Any(p =>
                p.Name == "tracker_id" && Convert.ToInt32(p.Value) == 2))).Returns(call =>
            {
                int offset = Offset(call.Arg<RestRequest>());
                return new RedmineIssues { Issues = [offset == 0 ? first : second], Offset = offset, Limit = 1, TotalCount = 2 };
            });

            Assert.That(plugin.PreviewItem("102").HasErrors, Is.False);
            redmineClient.Received(1).Get<RedmineIssues>(Arg.Any<RestRequest>());
            redmineClient.DidNotReceive().Get<RedmineProjects>(Arg.Any<RestRequest>());
            plugin.RefreshItems();
            Assert.That(plugin.GetSoftwareRequirements().Select(item => item.ItemID), Is.EqualTo(new[] { "101", "102" }));
            redmineClient.Received(2).Get<RedmineProjects>(Arg.Any<RestRequest>());
            redmineClient.DidNotReceive().Get<VersionList>(Arg.Any<RestRequest>());
        }

        [UnitTestAttribute(
            Identifier = "1cdadad5-4c31-4d7c-9259-98a7c84cee8a",
            Purpose = "Refreshing Redmine items reports the configured address when the connection fails",
            PostCondition = "The error names Redmine and includes the address without credentials or query parameters. The original exception is retained for logging.")]
        [Test]
        public void TestRefreshItemsReportsUnreachableRedmineAddress()
        {
            InitializePluginForRequestFailure("http://test-user:test-password@redmine.example:3001/redmine/?token=test-token");
            var failure = new HttpRequestException(HttpRequestError.ConnectionError, "Connection timed out.");
            redmineClient.Get<RedmineProjects>(Arg.Any<RestRequest>())
                .Returns(_ => throw failure);

            var exception = Assert.Throws<InvalidOperationException>(() => plugin.RefreshItems());

            Assert.That(exception.Message, Is.EqualTo("The Redmine server at http://redmine.example:3001/redmine/ is not reachable. " +
                "Check that the address is correct and Redmine is running, then try again."));
            Assert.That(exception.InnerException, Is.SameAs(failure));
        }

        [UnitTestAttribute(
            Identifier = "8493f66b-1bf5-4cce-b2a3-a7635741c486",
            Purpose = "Refreshing Redmine items reports an unreachable server when a request times out",
            PostCondition = "The error includes the Redmine server address and retains the original timeout.")]
        [Test]
        public void TestRefreshItemsReportsRedmineRequestTimeout()
        {
            SetupIssues();
            InitializePluginForRequestFailure();
            var failure = new TimeoutException("Request timed out.");
            redmineClient.Get<RedmineTrackers>(Arg.Any<RestRequest>())
                .Returns(_ => throw failure);

            var exception = Assert.Throws<InvalidOperationException>(() => plugin.RefreshItems());

            Assert.That(exception.Message, Is.EqualTo("The Redmine server at http://localhost:3001/ is not reachable. " +
                "Check that the address is correct and Redmine is running, then try again."));
            Assert.That(exception.InnerException, Is.SameAs(failure));
        }

        [UnitTestAttribute(
            Identifier = "520b193a-0195-4ce7-954e-b84b182ee6d9",
            Purpose = "Refresh Redmine when the server closes the HTTP connection prematurely",
            PostCondition = "The error names the local Redmine address and explains how to retry without exposing credentials or the raw transport error")]
        [Test]
        public void TestRefreshItemsReportsPrematureRedmineResponse()
        {
            InitializePluginForRequestFailure("http://user:password@localhost:3001/?token=secret");
            var ended = new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
            var failure = new HttpRequestException("An error occurred while sending the request.", ended);
            redmineClient.Get<RedmineProjects>(Arg.Any<RestRequest>()).Returns(_ => throw failure);

            var exception = Assert.Throws<InvalidOperationException>(() => plugin.RefreshItems());

            Assert.That(exception.InnerException, Is.SameAs(failure));
            Assert.That(exception.Message, Is.EqualTo("The Redmine server at http://localhost:3001/ closed the connection before completing its response. " +
                "Check that the address is correct and Redmine is running, then try again."));
        }

        [UnitTestAttribute(
            Identifier = "e239179c-ce83-4d9c-bfba-6f1e10b4e262",
            Purpose = "Refreshing Redmine items preserves HTTP errors received from a reachable server",
            PostCondition = "An unauthorized response still reports its original error.")]
        [Test]
        public void TestRefreshItemsPreservesRedmineAuthenticationError()
        {
            InitializePluginForRequestFailure();
            var failure = new HttpRequestException("Unauthorized", null, HttpStatusCode.Unauthorized);
            redmineClient.Get<RedmineProjects>(Arg.Any<RestRequest>())
                .Returns(_ => throw failure);

            var exception = Assert.Throws<HttpRequestException>(() => plugin.RefreshItems());

            Assert.That(exception, Is.SameAs(failure));
        }

        [UnitTestAttribute(
        Identifier = "C9D0E1F2-A345-6789-C345-90123ABCDEF1",
        Purpose = "RedmineSLMSPlugin throws exception when trying to pull issues for non-existent tracker",
        PostCondition = "Appropriate exception is thrown with descriptive message")]
        [Test]
        public void TestRedmineSLMSPluginNonExistentTracker()
        {
            // Arrange
            var configTable = CreateBaseConfiguration();
            ((TomlTable)configTable["SystemRequirement"])["name"] = "NonExistentTracker";
            SetupIssues();

            InitializePlugin(config: configTable);

            // Act & Assert
            var exception = ClassicAssert.Throws<Exception>(() => plugin.RefreshItems());
            ClassicAssert.That(exception.Message, Does.Contain("NonExistentTracker"));
            ClassicAssert.That(exception.Message, Does.Contain("not present"));
        }

        [UnitTestAttribute(
        Identifier = "75C51783-86D7-46DD-8F8E-68CD05736816",
        Purpose = "CreateTestCase correctly creates a SoftwareSystemTestItem from Redmine issues",
        PostCondition = "SoftwareSystemTestItem is created with correct properties from Redmine issues")]
        [Test]
        public void TestCreateTestCase()
        {
            var testCaseIssue = CreateIssue(2, "SoftwareSystemTest",
                ("Test Method", "Unit Tested"),
                ("Identifier", "UnitTestIdentifier"));
            testCaseIssue.Subject = "Test Case 2";
            testCaseIssue.Description = "Test case description with steps:\n1. First step\n2. Second step\n3. Expected result";
            testCaseIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            testCaseIssue.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            SetupIssues(CreateIssue(1, "SoftwareRequirement"), testCaseIssue);
            InitializePlugin();

            plugin.RefreshItems();

            var testCase = plugin.GetSoftwareSystemTests().Single();
            ClassicAssert.AreEqual("2", testCase.ItemID);
            ClassicAssert.AreEqual("Test Case 2", testCase.ItemTitle);
            ClassicAssert.AreEqual(4, testCase.TestCaseSteps.Count());
            ClassicAssert.AreEqual(2, testCase.LinkedItems.Count());
            ClassicAssert.AreEqual("1", testCase.LinkedItems.Last().TargetID);
            ClassicAssert.AreEqual("UnitTestIdentifier", testCase.LinkedItems.First().TargetID);
            ClassicAssert.AreEqual(ItemLinkType.Tests, testCase.LinkedItems.Last().LinkType);
            ClassicAssert.AreEqual(ItemLinkType.UnitTest, testCase.LinkedItems.First().LinkType);
            ClassicAssert.AreEqual("New", testCase.ItemStatus);
            ClassicAssert.AreEqual(true, testCase.TestCaseAutomated);
            ClassicAssert.AreEqual(true, testCase.TestCaseToUnitTest);
            ClassicAssert.AreEqual("theFixedVersion", testCase.ItemTargetVersion);
        }

        [UnitTestAttribute(
        Identifier = "D0C3D04C-1AD4-4447-9380-E5DD5D0C5DE5",
        Purpose = "CreateDocContent correctly creates a DocContentItem from Redmine issues",
        PostCondition = "DocContentItem is created with correct properties from Redmine issues")]
        [Test]
        public void TestCreateDocContent()
        {
            var docContentIssue = CreateIssue(2, "DocContent",
                ("Functional Area", "the functional area"));
            docContentIssue.Description = "Documentation content with sections:\n1. Introduction\n2. Main Content\n3. Conclusion";
            docContentIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            docContentIssue.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            docContentIssue.Parent = new Parent { Id = 3 };
            SetupIssues(CreateIssue(1, "SoftwareRequirement"), CreateIssue(3, "SystemRequirement"), docContentIssue);
            InitializePlugin();

            plugin.RefreshItems();

            var docContent = plugin.GetDocContents().Single();
            ClassicAssert.AreEqual("2", docContent.ItemID);
            ClassicAssert.AreEqual("Documentation content with sections:\n1. Introduction\n2. Main Content\n3. Conclusion", docContent.DocContent);
            Assert.That(docContent.LinkedItems.Single(link => link.LinkType == ItemLinkType.Related).TargetID, Is.EqualTo("1"));
            Assert.That(docContent.LinkedItems.Single(link => link.LinkType == ItemLinkType.Parent).TargetID, Is.EqualTo("3"));
            ClassicAssert.AreEqual("New", docContent.ItemStatus);
            ClassicAssert.AreEqual("theFixedVersion", docContent.ItemTargetVersion);
            ClassicAssert.AreEqual("the functional area", docContent.ItemCategory);
        }

        [UnitTestAttribute(
        Identifier = "7ADAAD57-B049-4AE9-AD6A-61068E9C30B9",
        Purpose = "CreateSOUP correctly creates a SOUPItem from Redmine issues",
        PostCondition = "SOUPItem is created with correct properties from Redmine issues")]
        [Test]
        public void TestCreateSOUP()
        {
            var soupIssue = CreateIssue(2, "SOUP",
                ("Version", "1.0.0"),
                ("Linked Library", "1"),
                ("SOUP Detailed Description", "Detailed description of the SOUP component"),
                ("Performance Critical?", "This component is performance critical"),
                ("CyberSecurity Critical?", "This component is not cybersecurity critical"),
                ("Anomaly List Examination", "List of known anomalies in the component"),
                ("Installed by end user?", "Yes, installed by end user"),
                ("End user training", "Required training for end users"),
                ("SOUP License", "MIT"),
                ("Manufacturer", "Test Manufacturer"));
            soupIssue.Subject = "SOUP Item 2";
            soupIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            soupIssue.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            SetupIssues(CreateIssue(1, "SoftwareRequirement"), soupIssue);
            InitializePlugin();

            plugin.RefreshItems();

            var soup = plugin.GetSOUP().Single();
            ClassicAssert.AreEqual("2", soup.ItemID);
            ClassicAssert.AreEqual("Detailed description of the SOUP component", soup.SOUPDetailedDescription);
            ClassicAssert.AreEqual(1, soup.LinkedItems.Count());
            ClassicAssert.AreEqual("1", soup.LinkedItems.First().TargetID);
            ClassicAssert.AreEqual(ItemLinkType.Related, soup.LinkedItems.First().LinkType);
            ClassicAssert.AreEqual("New", soup.ItemStatus);
            ClassicAssert.AreEqual("theFixedVersion", soup.ItemTargetVersion);
            ClassicAssert.AreEqual("SOUP Item 2", soup.SOUPName);
            ClassicAssert.AreEqual("1.0.0", soup.SOUPVersion);
            ClassicAssert.AreEqual(true, soup.SOUPLinkedLib);
            ClassicAssert.AreEqual(true, soup.SOUPPerformanceCritical);
            ClassicAssert.AreEqual("This component is performance critical", soup.SOUPPerformanceCriticalText);
            ClassicAssert.AreEqual(false, soup.SOUPCybersecurityCritical);
            ClassicAssert.AreEqual("This component is not cybersecurity critical", soup.SOUPCybersecurityCriticalText);
            ClassicAssert.AreEqual("List of known anomalies in the component", soup.SOUPAnomalyListDescription);
            ClassicAssert.AreEqual(true, soup.SOUPInstalledByUser);
            ClassicAssert.AreEqual("Yes, installed by end user", soup.SOUPInstalledByUserText);
            ClassicAssert.AreEqual("Required training for end users", soup.SOUPEnduserTraining);
            ClassicAssert.AreEqual("MIT", soup.SOUPLicense);
            ClassicAssert.AreEqual("Test Manufacturer", soup.SOUPManufacturer);
        }

        [UnitTestAttribute(
        Identifier = "C6C91BCB-7B48-4E19-B58B-235752F738E9",
        Purpose = "CreateBug correctly creates an AnomalyItem from Redmine issues",
        PostCondition = "AnomalyItem is created with correct properties from Redmine issues")]
        [Test]
        public void TestCreateBug()
        {
            var bugIssue = CreateIssue(2, "Bug",
                ("Justification", "Bug justification text"),
                ("Severity", "High"));
            bugIssue.Subject = "Bug Title";
            bugIssue.Description = "Detailed bug description with steps to reproduce";
            bugIssue.AssignedTo = new AssignedTo { Name = "Test User" };
            bugIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            bugIssue.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            SetupIssues(CreateIssue(1, "SoftwareRequirement"), bugIssue);
            InitializePlugin();

            plugin.RefreshItems();

            var bug = plugin.GetAnomalies().Single();
            ClassicAssert.AreEqual("2", bug.ItemID);
            ClassicAssert.AreEqual("Bug Title", bug.ItemTitle);
            ClassicAssert.AreEqual("Detailed bug description with steps to reproduce", bug.AnomalyDetailedDescription);
            ClassicAssert.AreEqual(1, bug.LinkedItems.Count());
            ClassicAssert.AreEqual("1", bug.LinkedItems.First().TargetID);
            ClassicAssert.AreEqual(ItemLinkType.Related, bug.LinkedItems.First().LinkType);
            ClassicAssert.AreEqual("New", bug.ItemStatus);
            ClassicAssert.AreEqual("New", bug.AnomalyState);
            ClassicAssert.AreEqual("theFixedVersion", bug.ItemTargetVersion);
            ClassicAssert.AreEqual("Test User", bug.AnomalyAssignee);
            ClassicAssert.AreEqual("Bug justification text", bug.AnomalyJustification);
            ClassicAssert.AreEqual("High", bug.AnomalySeverity);
            ClassicAssert.AreEqual(bugIssue.UpdatedOn.ToString(), bug.ItemRevision);
            ClassicAssert.AreEqual(bugIssue.UpdatedOn, bug.ItemLastUpdated);
            ClassicAssert.AreEqual(new Uri("http://localhost:3001/issues/2"), bug.Link);
        }

        [UnitTestAttribute(
        Identifier = "E2E99465-1B08-4580-9E60-CBDEF7BF0355",
        Purpose = "CreateRisk correctly creates a RiskItem from Redmine issues",
        PostCondition = "RiskItem is created with correct properties from Redmine issues")]
        [Test]
        public void TestCreateRisk()
        {
            var riskIssue = CreateIssue(2, "Risk",
                ("Risk Type", "Technical"),
                ("Risk", "System failure"),
                ("Hazard Severity", "5-Critical"),
                ("Hazard Probability", "4-High"),
                ("Hazard Detectability", "3-Medium"),
                ("Residual Probability", "2-Low"),
                ("Residual Detectability", "1-Very Low"),
                ("Risk Control Category", "Prevention\tAdditional info"),
                ("Detection Method", "Automated testing"));
            riskIssue.Subject = "Risk Title";
            riskIssue.Description = "Detailed risk description with failure mode analysis";
            riskIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            riskIssue.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            var control = CreateIssue(1, "SystemRequirement");
            control.Subject = "Control Measure";
            control.Description = "Implementation details of the control measure";
            SetupIssues(control, riskIssue);
            InitializePlugin();

            plugin.RefreshItems();

            var risk = plugin.GetRisks().Single();
            ClassicAssert.AreEqual("2", risk.ItemID);
            ClassicAssert.AreEqual("Risk Title", risk.RiskFailureMode);
            ClassicAssert.AreEqual("Detailed risk description with failure mode analysis", risk.RiskCauseOfFailure);
            ClassicAssert.AreEqual(1, risk.LinkedItems.Count());
            ClassicAssert.AreEqual("1", risk.LinkedItems.First().TargetID);
            ClassicAssert.AreEqual(ItemLinkType.RiskControl, risk.LinkedItems.First().LinkType);
            ClassicAssert.AreEqual("New", risk.ItemStatus);
            ClassicAssert.AreEqual("theFixedVersion", risk.ItemTargetVersion);
            ClassicAssert.AreEqual("Technical", risk.ItemCategory);
            ClassicAssert.AreEqual("System failure", risk.RiskPrimaryHazard);
            ClassicAssert.AreEqual(5, risk.RiskSeverityScore);
            ClassicAssert.AreEqual(4, risk.RiskOccurenceScore);
            ClassicAssert.AreEqual(3, risk.RiskDetectabilityScore);
            ClassicAssert.AreEqual(2, risk.RiskModifiedOccScore);
            ClassicAssert.AreEqual(1, risk.RiskModifiedDetScore);
            ClassicAssert.AreEqual("Prevention", risk.RiskControlMeasureType);
            ClassicAssert.AreEqual("Automated testing", risk.RiskMethodOfDetection);
            ClassicAssert.AreEqual("Control Measure", risk.RiskControlMeasure);
            ClassicAssert.AreEqual("Implementation details of the control measure", risk.RiskControlImplementation);
            ClassicAssert.AreEqual(riskIssue.UpdatedOn.ToString(), risk.ItemRevision);
            ClassicAssert.AreEqual(riskIssue.UpdatedOn, risk.ItemLastUpdated);
            ClassicAssert.AreEqual(new Uri("http://localhost:3001/issues/2"), risk.Link);
        }

        [UnitTestAttribute(
        Identifier = "C2CA30F2-340A-4D6C-8C26-0039DFF79AFB",
        Purpose = "CreateRisk throws exception when risk has multiple related issues",
        PostCondition = "Exception is thrown with appropriate message when risk has more than one related issue")]
        [Test]
        public void TestCreateRiskMultipleRelatedIssues()
        {
            var risk = CreateIssue(2, "Risk");
            risk.Relations.Add(new Relation { IssueId = 1, IssueToId = 2, RelationType = "relates" });
            risk.Relations.Add(new Relation { IssueId = 2, IssueToId = 3, RelationType = "relates" });
            InitializePlugin();
            SetupIssues(risk);

            var preview = plugin.PreviewItem("2");
            var error = Assert.Throws<Exception>(() => plugin.RefreshItems());

            Assert.That(error.Message, Does.Contain("Only a single related link to risk item").And.Contain("2"));
            Assert.That(preview.Diagnostics.Single(d => d.Status == PreviewStatus.Error).Message, Is.EqualTo(error.Message));
        }

        [UnitTestAttribute(
        Identifier = "30687215-3927-47E5-AABF-A5481F187B5E",
        Purpose = "CreateRequirement correctly creates a RequirementItem with proper properties and child links",
        PostCondition = "RequirementItem is created with correct properties and child links for issues that reference it as their parent")]
        [Test]
        public void TestCreateRequirement()
        {
            var requirementIssue = CreateIssue(1, "SystemRequirement",
                ("Functional Area", "Test Area"));
            requirementIssue.Subject = "Parent Requirement";
            requirementIssue.Description = "Parent requirement description";
            requirementIssue.AssignedTo = new AssignedTo { Name = "Test User" };
            requirementIssue.FixedVersion = new FixedVersion { Name = "theFixedVersion" };
            var first = CreateIssue(2, "SoftwareRequirement");
            first.Parent = new Parent { Id = 1 };
            var second = CreateIssue(3, "SoftwareRequirement");
            second.Parent = new Parent { Id = 1 };
            var unrelated = CreateIssue(4, "SoftwareRequirement");
            unrelated.Parent = new Parent { Id = 5 };
            SetupIssues(requirementIssue, first, second, unrelated);
            InitializePlugin();

            plugin.RefreshItems();

            var requirement = plugin.GetSystemRequirements().Single();
            ClassicAssert.AreEqual("1", requirement.ItemID);
            ClassicAssert.AreEqual("Parent Requirement", requirement.ItemTitle);
            ClassicAssert.AreEqual("Parent requirement description", requirement.RequirementDescription);
            ClassicAssert.AreEqual("Test Area", requirement.ItemCategory);
            ClassicAssert.AreEqual("New", requirement.ItemStatus);
            ClassicAssert.AreEqual("theFixedVersion", requirement.ItemTargetVersion);
            ClassicAssert.AreEqual("Test User", requirement.RequirementAssignee);
            ClassicAssert.AreEqual(new Uri("http://localhost:3001/issues/1"), requirement.Link);
            ClassicAssert.AreEqual(requirementIssue.UpdatedOn.ToString(), requirement.ItemRevision);
            ClassicAssert.AreEqual(requirementIssue.UpdatedOn, requirement.ItemLastUpdated);

            ClassicAssert.AreEqual(2, requirement.LinkedItems.Count());
            ClassicAssert.IsTrue(requirement.LinkedItems.Any(l => l.TargetID == "2" && l.LinkType == ItemLinkType.Child));
            ClassicAssert.IsTrue(requirement.LinkedItems.Any(l => l.TargetID == "3" && l.LinkType == ItemLinkType.Child));
            ClassicAssert.IsFalse(requirement.LinkedItems.Any(l => l.TargetID == "4"));
        }

        #endregion

        #region Custom Field Filtering Tests

        [UnitTestAttribute(
            Identifier = "7d350278-dd55-4f68-bd0c-a5021a8b4d4f",
            Purpose = "Verify the bundled Redmine configuration imports demo requirements for both US region labels and EU.",
            PostCondition = "Ticket 10 retains Data Management, US and EU requirements keep their functional areas, and IOWA is excluded.")]
        [Test]
        public void TestBundledReleaseRegionsPreserveFunctionalAreas()
        {
            fileSystem.AddFileFromEmbeddedResource(configPath, typeof(TestRedminePlugin).Assembly, "RedmineSLMSPlugin.toml");
            plugin.InitializePlugin(configuration);
            SetupIssues(
                CreateIssue(10, "SoftwareRequirement", ("ReleaseRegion", "USA"), ("Functional Area", "Data Management")),
                CreateIssue(4, "SoftwareRequirement", ("ReleaseRegion", "US"), ("Functional Area", "Risk Control Measure")),
                CreateIssue(26, "SoftwareRequirement", ("ReleaseRegion", "EU"), ("Functional Area", "User Interface")),
                CreateIssue(12, "SoftwareRequirement", ("ReleaseRegion", "IOWA"), ("Functional Area", "Performance")));

            plugin.RefreshItems();

            Assert.That(plugin.GetSoftwareRequirements().Select(item => (item.ItemID, item.ItemCategory)),
                Is.EquivalentTo(new[] { ("10", "Data Management"), ("4", "Risk Control Measure"), ("26", "User Interface") }));
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().ItemID, Is.EqualTo("12"));
        }

        [UnitTestAttribute(
        Identifier = "9422CF5F-719C-476C-9391-2C111CAC02E6",
        Purpose = "ShouldIgnoreIssue correctly filters items based on custom field values",
        PostCondition = "Items are correctly filtered based on custom field inclusion and exclusion rules")]
        [Test]
        public void TestShouldIgnoreIssueCustomFieldFiltering()
        {
            var issue = CreateIssue(1, "SoftwareRequirement",
                ("Priority", "High"), ("Tags", new[] { "feature", "important" }), ("Version", "1"));
            InitializePlugin("""
                [IncludedItemFilter]
                Priority = ["High", "Medium"]
                Version = ["1.0"]
                [ExcludedItemFilter]
                Tags = ["deprecated"]
                [VersionCustomFields]
                FieldNames = ["Version"]
                """);
            SetupIssues(issue);
            redmineClient.Get<VersionList>(Arg.Any<RestRequest>()).Returns(new VersionList
            {
                Versions = [new Version { Id = 1, Name = "1.0" }]
            });

            plugin.RefreshItems();
            Assert.That(plugin.GetSoftwareRequirements().Single().ItemID, Is.EqualTo("1"));

            issue.CustomFields[0].Value = JsonSerializer.SerializeToElement("Low");
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().EliminationReason, Does.Contain("Priority").And.Contain("Low"));

            issue.CustomFields[0].Value = JsonSerializer.SerializeToElement("Medium");
            issue.CustomFields[1].Value = JsonSerializer.SerializeToElement(new[] { "deprecated", "important" });
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().EliminationReason, Does.Contain("Tags").And.Contain("deprecated"));

            issue.CustomFields[1].Value = JsonSerializer.SerializeToElement(new[] { "feature", "important" });
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements(), Is.Empty);
            Assert.That(plugin.GetSoftwareRequirements().Single().ItemID, Is.EqualTo("1"));

            issue.CustomFields[2].Value = JsonSerializer.SerializeToElement("2");
            plugin.RefreshItems();
            Assert.That(plugin.GetEliminatedSoftwareRequirements().Single().EliminationReason, Does.Contain("Version"));
        }

        #endregion

        [UnitTestAttribute(
        Identifier = "5393cf01-681c-4aa8-b700-107d25719701",
        Purpose = "RefreshItems() clears all items from previous calls before loading new ones",
        PostCondition = "Previous items are removed and only current items remain after subsequent RefreshItems() calls")]
        [Test]
        public void TestRefreshItemsClearsOldItems()
        {
            InitializePlugin();
            SetupIssues(CreateIssue(1, "SoftwareRequirement"), CreateIssue(2, "SoftwareSystemTest"));
            plugin.RefreshItems();
            Assert.That(plugin.GetSoftwareRequirements().Single().ItemID, Is.EqualTo("1"));
            Assert.That(plugin.GetSoftwareSystemTests().Single().ItemID, Is.EqualTo("2"));

            SetupIssues(CreateIssue(3, "SoftwareRequirement"));
            plugin.RefreshItems();
            Assert.That(plugin.GetSoftwareRequirements().Single().ItemID, Is.EqualTo("3"));
            Assert.That(plugin.GetSoftwareSystemTests(), Is.Empty);
        }

    }
}
