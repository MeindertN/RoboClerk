using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.Configuration;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace RoboClerk.Tests;

[TestFixture]
internal class TestProjectCalculator
{
    private const string Matrix = "SLMS:TraceMatrix(source=SYS)";
    private const string Count = "Document:CountEntities(entity=SystemRequirement)";
    private IConfiguration configuration;
    private DataSourcesBase data;
    private List<RequirementItem> requirements;
    private CalculationTraceAnalysis analysis;
    private ProjectCalculator calculator;
    private ServiceProvider services;
    private IItemTemplateResolver templates;

    [SetUp]
    public void SetUp()
    {
        configuration = Substitute.For<IConfiguration>();
        configuration.OutputFormat.Returns("DOCX");
        configuration.AIPlugin.Returns(string.Empty);
        configuration.ConfigVals.Returns(new ConfigurationValues());
        configuration.TruthEntities.Returns(new List<TraceEntity>
        {
            new("SystemRequirement", "System Requirement", "SYS", TraceEntityType.Truth),
            new("SoftwareRequirement", "Software Requirement", "SW", TraceEntityType.Truth),
            new("SoftwareSystemTest", "Software System Test", "SST", TraceEntityType.Truth),
            new("UnitTest", "Unit Test", "UT", TraceEntityType.Truth),
            new("Anomaly", "Anomaly", "AN", TraceEntityType.Truth),
            new("Eliminated", "Eliminated", "EL", TraceEntityType.Eliminated),
            new("Risk", "Risk", "RSK", TraceEntityType.Truth)
        });
        configuration.Documents.Returns(new List<DocumentConfig>
        {
            new("A", "101", "Document A", "DA", "a.docx"),
            new("B", "102", "Document B", "DB", "b.docx"),
            new("C", "103", "Document C", "DC", "c.docx")
        });
        var rules = new TraceConfig("SystemRequirement");
        rules.Traces["A"] = new TraceConfigElement { ForwardLinkType = "DOC", BackwardLinkType = "DocumentedBy" };
        configuration.TraceConfig.Returns(new List<TraceConfig> { rules });
        data = Substitute.ForPartsOf<DataSourcesBase>(configuration, Substitute.For<IFileProviderPlugin>());
        requirements =
        [
            new(RequirementType.SystemRequirement) { ItemID = "21", ItemTitle = "Selected" },
            new(RequirementType.SystemRequirement) { ItemID = "22", ItemTitle = "Other" }
        ];
        data.GetAllSystemRequirements().Returns(requirements);
        data.GetAllSoftwareRequirements().Returns(new List<RequirementItem>
            { new(RequirementType.SoftwareRequirement) { ItemID = "31" } });
        data.GetAllDocumentationRequirements().Returns(new List<RequirementItem>());
        data.GetAllSoftwareSystemTests().Returns(new List<SoftwareSystemTestItem>());
        data.GetAllUnitTests().Returns(new List<UnitTestItem>());
        data.GetAllDocContents().Returns(new List<DocContentItem>());
        data.GetAllTestResults().Returns(new List<TestResult>());
        data.GetAllAnomalies().Returns(new List<AnomalyItem>());
        data.GetAllRisks().Returns(new List<RiskItem>());
        data.GetAllSOUP().Returns(new List<SOUPItem>());
        templates = Substitute.For<IItemTemplateResolver>();
        ConfigureCalculator();
    }

    private void ConfigureCalculator()
    {
        services?.Dispose();
        analysis = new CalculationTraceAnalysis(configuration, () => data);
        services = new ServiceCollection()
            .AddSingleton(configuration)
            .AddSingleton(templates)
            .AddSingleton<IDataSources>(data)
            .AddSingleton<ITraceabilityAnalysis>(analysis)
            .AddContentCreators()
            .BuildServiceProvider();
        calculator = new ProjectCalculator(configuration, services.GetRequiredService<IContentCreatorFactory>(), analysis);
    }

    [TearDown]
    public void TearDown() => services.Dispose();

    private static ControlSnapshot Tag(string key, string text) =>
        new(key, RoboClerkTextParser.ExtractRoboClerkTags($"@@{text}@@").Single());

    private static void AssertComplete(CalculationResult result) =>
        Assert.That(result.Complete, Is.True, string.Join(Environment.NewLine, result.Diagnostics));

    [Test]
    [UnitTestAttribute(Identifier = "0b77deba-1ef8-4b16-8d15-e04edcd5ea7b",
        Purpose = "Review the seven trace controls from the Software Design Specification against current project data.",
        PostCondition = "Five owners receive one specific issue each in document order and only two valid traces contribute facts.")]
    public void TraceIssuesBelongToTheFiveFailedControls()
    {
        configuration.TruthEntities[1] = new("SoftwareRequirement", "Software Requirement", "SWR", TraceEntityType.Truth);
        requirements[0].ItemID = "2";
        var software = data.GetAllSoftwareRequirements();
        software.Single().ItemID = "3";
        software.Add(new(RequirementType.SoftwareRequirement) { ItemID = "4" });
        ConfigureCalculator();
        var document = new DocumentSnapshot("A",
        [
            Tag("a", "Trace:SWR(id=10)"), Tag("b", "Trace:SWR(Id=1234321)"), Tag("c", "Trace:SWR(id=12)"),
            Tag("d", "Trace:SWR(id=3)"), Tag("e", "Trace:SR(id=4)"), Tag("f", "Trace:SYS(id=2)"),
            Tag("g", "Trace:SWR(id=89)")
        ]);
        var result = calculator.Calculate("A", [document]);
        var failed = result.Results.Where(r => !r.Success).ToArray();
        var issues = failed.Select(r => r.Issues.Single()).ToArray();
        Assert.That(result.Complete, Is.False);
        Assert.That(failed.Select(r => r.Key), Is.EqualTo(new[] { "a", "b", "c", "e", "g" }));
        Assert.That(issues.Select(i => i.TargetId), Is.EqualTo(new[] { "10", "1234321", "12", "4", "89" }));
        Assert.That(issues.All(i => i.Severity == "error" && i.ItemId == null && i.NestedPath == null), Is.True);
        Assert.That(issues.Count(i => i.Code == "trace.targetUnavailable"), Is.EqualTo(4));
        Assert.That(issues[0].Message, Does.Contain("software requirement").And.Not.Contain("excluded"));
        Assert.That(issues[3].Code, Is.EqualTo("trace.unknownType"));
        Assert.That(issues[3].Title, Does.Contain("SR"));
        Assert.That(issues[3].Remedy, Does.Contain("Trace:SWR(id=4)"));
        Assert.That(result.Diagnostics.Count, Is.EqualTo(5));
        Assert.That(result.Results.Where(r => r.Success).All(r => r.Issues.Count == 0), Is.True);
        Assert.That(result.Evidence.Select(f => f.SourceId), Is.EqualTo(new[] { "3", "2" }));
    }

    [Test]
    [UnitTestAttribute(Identifier = "0078031c-3959-4e67-8402-8f3f47e7db97",
        Purpose = "Avoid advising a replacement for an unknown trace type without a unique active target.",
        PostCondition = "Ambiguous and missing targets do not produce a proposed trace and bare IDs retain their ambiguity error.")]
    public void UnknownTypeRequiresUniqueActiveItemForSuggestions()
    {
        data.GetAllSoftwareRequirements().Single().ItemID = "21";
        var result = calculator.Calculate("A", [new("A",
            [Tag("x", "Trace:SR(id=21)"), Tag("y", "Trace:SR(id=999)"), Tag("z", "Trace:Trace(id=21)")])]);
        var issues = result.Results.Select(r => r.Issues.Single()).ToArray();
        Assert.That(issues.All(i => !i.Remedy.Contains("Trace:")), Is.True);
        Assert.That(issues[2].Code, Is.EqualTo("trace.ambiguousTarget"));
        Assert.That(result.Evidence, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "44d6f3fa-faa4-47f9-ad26-190c09cc71aa",
        Purpose = "Capture a broken parent at the actual template lookup when a list reuses the bridge.",
        PostCondition = "The affected child and parent are identified, no list facts survive and dependent output is blocked.")]
    public void UnavailableParentIdentifiesTheSourceItemAndBlocksDependentResults()
    {
        requirements[0].AddLinkedItem(new ItemLink("31", ItemLinkType.Parent));
        requirements[1].AddLinkedItem(new ItemLink("99", ItemLinkType.Parent));
        using var script = CompiledItemTemplate.Compile("""
            [csx:
            using RoboClerk;
            AddTrace(Item.ItemID);
            string parent = GetLinkedField(Item, ItemLinkType.Parent);
            ]
            [csx:parent]
            """);
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(script));
        var result = calculator.Calculate("A", [new("A",
            [Tag("items", "SLMS:SYS()"), Tag("count", Count), Tag("matrix", Matrix)])]);
        var issues = result.Results.Select(r => r.Issues.Single()).ToArray();
        Assert.That(issues.Select(i => i.Code),
            Is.EqualTo(new[] { "trace.parentUnavailable", "count.incomplete", "matrix.incomplete" }));
        Assert.That(issues[0].ItemId, Is.EqualTo("22"));
        Assert.That(issues[0].TargetId, Is.EqualTo("99"));
        Assert.That(issues[0].Message, Does.Contain("22").And.Contain("99").And.Not.Contain("excluded"));
        Assert.That(result.Results.All(r => !r.Success && r.Content == null), Is.True);
        Assert.That(result.Evidence, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "bfdc13a3-8fd5-484b-b912-e90fee6a4516",
        Purpose = "Keep nested failures local to the control and the specific calculation that encountered them.",
        PostCondition = "A failed nested trace has a path, a valid sibling stays clean and a later successful refresh clears the error.")]
    public void NestedIssuesAreAttemptLocal()
    {
        configuration.ConfigVals.SetValue("outer", "See @@Trace:SYS(ID=21)@@ and @@Trace:SYS(ID=999)@@");
        var doc = new DocumentSnapshot("A", [Tag("outer", "Config:outer()"), Tag("title", "Document:Title()")]);
        var first = calculator.Calculate("A", [doc]);
        var issue = first.Results[0].Issues.Single();
        Assert.That(issue.NestedPath, Is.EqualTo("/1"));
        Assert.That(issue.TargetId, Is.EqualTo("999"));
        Assert.That(first.Results[1].Issues, Is.Empty);
        Assert.That(first.Evidence, Is.Empty);
        configuration.ConfigVals.SetValue("outer", "See @@Trace:SYS(ID=21)@@");
        var retry = calculator.Calculate("A", [doc], ["outer"]);
        AssertComplete(retry);
        Assert.That(retry.Results.Single().Issues, Is.Empty);
        Assert.That(first.Results[0].Issues.Single(), Is.EqualTo(issue));
    }

    [Test]
    [UnitTestAttribute(Identifier = "719c164f-9082-4523-9ce0-c42d890b2874",
        Purpose = "Count selected list occurrences without generating output or using prior calculations.",
        PostCondition = "Repeated calculations return three and leave project counters and evidence unchanged.")]
    public void CountOnlyUsesFilteredPrefixWithoutExecutingTemplates()
    {
        var document = new DocumentSnapshot("A",
        [
            Tag("first", "SLMS:SYS(ItemID=21)"), Tag("all", "SLMS:SystemRequirement()"),
            Tag("count", Count), Tag("later", "SLMS:SystemRequirement()")
        ]);
        for (int attempt = 0; attempt < 100; attempt++)
        {
            var result = calculator.Calculate("A", [document], ["count"]);
            AssertComplete(result);
            Assert.That(result.Results.Single().Content, Is.EqualTo("3"));
            Assert.That(result.Evidence, Is.Empty);
        }
        Assert.That(configuration.Documents[0].GetEntityCount(configuration.TruthEntities[0]), Is.Zero);
        templates.DidNotReceiveWithAnyArgs().Resolve(default);
    }

    [Test]
    [UnitTestAttribute(Identifier = "98c6eeaa-53c3-49a9-bd91-21cf4de8ce9a",
        Purpose = "Calculate counts on both sides of a reset while preserving other entities.",
        PostCondition = "Only the matching entity is cleared and the reset returns a successful empty action.")]
    public void ResetOnlyAffectsItsOwnEntity()
    {
        var document = new DocumentSnapshot("A",
        [
            Tag("sys", "SLMS:SYS()"), Tag("sw", "SLMS:SW()"), Tag("before", Count),
            Tag("reset", "Document:CountEntities(entity=SYS,restart=true)"),
            Tag("after", Count), Tag("other", "Document:CountEntities(entity=SW)")
        ]);
        var result = calculator.Calculate("A", [document], ["before", "reset", "after", "other"]);
        AssertComplete(result);
        Assert.That(result.Results.Select(r => r.Content), Is.EqualTo(new string[] { "2", null, "0", "1" }));
        Assert.That(result.Results[1].NoOutput, Is.True);
    }

    [Test]
    [UnitTestAttribute(Identifier = "8fbf145e-84f6-4055-9259-932a66e923ad",
        Purpose = "Defer a matrix until all later producers have run and recalculate when producers are deleted.",
        PostCondition = "Two owners yield one visible relationship which disappears after deletion.")]
    public void MatrixConsumesCurrentEvidenceAndKeepsEveryOwner()
    {
        var matrix = Tag("matrix", Matrix);
        var result = calculator.Calculate("A", [new("A",
            [matrix, Tag("one", "Trace:SYS(ID=21)"), Tag("two", "Trace:Trace(ID=21)")])], ["matrix"]);
        AssertComplete(result);
        Assert.That(result.Evidence.Select(f => f.ControlKey), Is.EqualTo(new[] { "one", "two" }));
        Assert.That(result.Results.Single().Content.Split("Trace Present"), Has.Length.EqualTo(2));
        var after = calculator.Calculate("A", [new("A", [matrix])]);
        AssertComplete(after);
        Assert.That(after.Evidence, Is.Empty);
        Assert.That(after.Results.Single().Content, Does.Contain("MISSING").And.Not.Contain("Trace Present"));
        Assert.That(result.Evidence, Has.Count.EqualTo(2));
    }

    [Test]
    [UnitTestAttribute(Identifier = "c09ea9a1-f0b9-48a9-b4b3-2f7a878f0fb5",
        Purpose = "Keep producer identity separate from referenced document and human document numbers.",
        PostCondition = "Both referring documents survive deduplication and only current controls contribute.")]
    public void ReferencesRetainTheRealSourceAndTarget()
    {
        var a = new DocumentSnapshot("A", [Tag("same", "Ref:B()")]);
        var c = new DocumentSnapshot("C", [Tag("same", "Ref:B()")]);
        var result = calculator.Calculate("A", [a, c], evidenceOnly: true);
        AssertComplete(result);
        Assert.That(result.Results, Is.Empty);
        Assert.That(result.Evidence.Select(f => f.SourceId), Is.EqualTo(new[] { "A", "C" }));
        Assert.That(result.Evidence.All(f => f.TargetId == "B" && f.IsReference && f.SourceId == f.DocumentId), Is.True);
        Assert.That(analysis.GetTraceLinksForDocument(analysis.GetTraceEntityForID("B")).Count(), Is.EqualTo(2));
        var changed = calculator.Calculate("A", [new("A", [Tag("same", "Ref:C()")])]);
        AssertComplete(changed);
        Assert.That(changed.Results.Single().Content, Is.EqualTo("Document C"));
        Assert.That(changed.Evidence.Single().TargetId, Is.EqualTo("C"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "b4d851e3-fcb2-4136-91bb-ab7fabdb4350",
        Purpose = "Collect generated nested tags with control ownership and discard partially collected failures.",
        PostCondition = "Nested trace paths are preserved and a failed nested trace blocks dependent matrices only.")]
    public void NestedTraceFailuresAreAtomicAndLeaveIndependentOutput()
    {
        configuration.ConfigVals.SetValue("outer", "See @@Trace:SYS(ID=21)@@");
        var document = new DocumentSnapshot("A", [Tag("wrapper", "Config:outer()")]);
        var result = calculator.Calculate("A", [document]);
        AssertComplete(result);
        Assert.That(result.Evidence.Single().NestedPath, Is.EqualTo("/0"));
        Assert.That(result.Results.Single().Content, Is.EqualTo("See (21)"));
        configuration.ConfigVals.SetValue("outer", "See @@Trace:SYS(ID=21)@@ and @@Trace:SYS(ID=999)@@");
        var other = new DocumentSnapshot("B", [Tag("title", "Document:Title()"), Tag("matrix", Matrix)]);
        var failed = calculator.Calculate("B", [other, document]);
        Assert.That(failed.Complete, Is.False);
        Assert.That(failed.Evidence, Is.Empty);
        Assert.That(failed.Results.First().Content, Is.EqualTo("Document B"));
        Assert.That(failed.Results.Last().Success, Is.False);
        Assert.That(failed.Diagnostics.First(), Does.Contain("A/wrapper").And.Contain("999"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "ba6cc88e-adda-4f6c-ab60-e21d9cf9e3d8",
        Purpose = "Distinguish an unverified matrix column from a verified document with no controls.",
        PostCondition = "Only a supplied empty document can certify missing trace rows.")]
    public void MatrixNeedsOnlyItsConfiguredDocuments()
    {
        var b = new DocumentSnapshot("B", [Tag("matrix", Matrix)]);
        var missing = calculator.Calculate("B", [b]);
        Assert.That(missing.Complete, Is.False);
        Assert.That(missing.Results.Single().Content, Is.Null);
        var empty = calculator.Calculate("B", [b, new("A", [])]);
        AssertComplete(empty);
        Assert.That(empty.Results.Single().Content, Does.Contain("MISSING"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "46fd2e90-2c84-4f2b-9662-a3180bb7ad2f",
        Purpose = "Avoid guessing when two typed data sources use the same item identifier.",
        PostCondition = "A bare trace is rejected and a typed trace identifies the correct row.")]
    public void AmbiguousBareIdsDoNotOverrideExplicitTypes()
    {
        data.GetAllSoftwareRequirements().Single().ItemID = "21";
        var ambiguous = calculator.Calculate("A", [new("A", [Tag("x", "Trace:Trace(ID=21)")])]);
        Assert.That(ambiguous.Results.Single().Error, Does.Contain("Ambiguous"));
        var typed = calculator.Calculate("A", [new("A", [Tag("x", "Trace:SW(ID=21)"), Tag("m", Matrix)])]);
        AssertComplete(typed);
        Assert.That(typed.Evidence.Single().SourceType, Is.EqualTo("SoftwareRequirement"));
        Assert.That(typed.Results.Last().Content, Does.Not.Contain("Trace Present"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "752348ae-17a0-4e28-b6ff-931eddb5f94f",
        Purpose = "Prevent script bridge writes from changing project items, links or test steps.",
        PostCondition = "Within one bridge identity is preserved and other calculations retain original values.")]
    public void BridgeProvidesPrivateCopiesAndRejectsEarlyAnalysis()
    {
        var original = new SoftwareSystemTestItem { ItemID = "41", ItemTitle = "Original" };
        original.AddTestCaseStep(new TestStep("1", "Original", "Expected"));
        original.AddLinkedItem(new ItemLink("21", ItemLinkType.Parent));
        data.GetAllSoftwareSystemTests().Add(original);
        var bridge = new ScriptingBridge(data, analysis, analysis.GetTraceEntityForID("SoftwareSystemTest"), configuration)
            { Item = original, Items = [original] };
        var script = (SoftwareSystemTestItem)bridge.Item;
        Assert.That(bridge.Sources.GetItem("41"), Is.SameAs(script));
        Assert.That(bridge.Items.Single(), Is.SameAs(script));
        script.ItemTitle = "Edited";
        script.TestCaseSteps.Single().Action = "Edited";
        script.LinkedItems.Single().LinkType = ItemLinkType.Related;
        Assert.That(original.ItemTitle, Is.EqualTo("Original"));
        Assert.That(original.TestCaseSteps.Single().Action, Is.EqualTo("Original"));
        Assert.That(original.LinkedItems.Single().LinkType, Is.EqualTo(ItemLinkType.Parent));
        Assert.Throws<InvalidOperationException>(() => bridge.Sources.RefreshDataSources());
        Assert.Throws<InvalidOperationException>(() => bridge.TraceabilityAnalysis.PerformAnalysis(data, bridge.SourceTraceEntity));
    }

    [Test]
    [UnitTestAttribute(Identifier = "6ccf97b7-1d03-49fd-80fd-5db10d742201",
        Purpose = "Stop calculation at cancellation boundaries and reject cyclic nested outputs.",
        PostCondition = "Cancellation is propagated and a cyclic expansion is diagnosed without reusable evidence.")]
    public void CancellationAndCyclesCannotSucceed()
    {
        configuration.ConfigVals.SetValue("outer", "@@Config:outer()@@");
        var doc = new DocumentSnapshot("A", [Tag("cycle", "Config:outer()")]);
        Assert.Throws<OperationCanceledException>(() => calculator.Calculate("A", [doc], cancellationToken: new CancellationToken(true)));
        var cycle = calculator.Calculate("A", [doc]);
        Assert.That(cycle.Complete, Is.False);
        Assert.That(cycle.Reusable, Is.False);
        Assert.That(cycle.Diagnostics.Single(), Does.Contain("cycle"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "1d397c2c-5678-405c-86f0-637ab98ff8d3",
        Purpose = "Collect real conditional script, linked-field and direct analysis traces in one rendering pass.",
        PostCondition = "Changing a linked item selection changes only the evidence and each list is rendered once.")]
    public void ActualScriptLinksDriveMatricesEvenWhenOutputIsIdentical()
    {
        var software = data.GetAllSoftwareRequirements().Single();
        software.AddLinkedItem(new ItemLink("21", ItemLinkType.Parent));
        software.ItemStatus = "Approved";
        using var script = CompiledItemTemplate.Compile("""
            [csx:
            using RoboClerk;
            if (Item.ItemStatus == "Approved")
                GetLinkedField(Item, ItemLinkType.Parent);
            AddTrace(Item.ItemID);
            var doc = TraceabilityAnalysis.GetTraceEntityForID("A");
            var truth = TraceabilityAnalysis.GetTraceEntityForID("SystemRequirement");
            TraceabilityAnalysis.AddTrace(truth, "22", doc, "22");
            ]
            Fixed
            """);
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(script));
        var doc = new DocumentSnapshot("A",
        [
            Tag("matrix", Matrix), Tag("items", "SLMS:SW()"),
            Tag("count", "Document:CountEntities(entity=SW)")
        ]);
        var approved = calculator.Calculate("A", [doc]);
        AssertComplete(approved);
        Assert.That(approved.Results[0].Content, Does.Not.Contain("MISSING"));
        Assert.That(approved.Results[2].Content, Is.EqualTo("1"));
        Assert.That(approved.Evidence.Select(f => f.SourceId), Is.EquivalentTo(new[] { "21", "22", "31" }));
        software.ItemStatus = "Draft";
        var draft = calculator.Calculate("A", [doc]);
        AssertComplete(draft);
        Assert.That(draft.Results[0].Content, Does.Contain("MISSING"));
        Assert.That(draft.Results[1].Content, Is.EqualTo(approved.Results[1].Content));
        Assert.That(draft.Evidence.Select(f => f.SourceId), Is.EquivalentTo(new[] { "22", "31" }));
        templates.Received(2).Resolve("Requirement");
    }

    [Test]
    [UnitTestAttribute(Identifier = "80edc77b-a3b3-4004-8d53-feaad1717d73",
        Purpose = "Discard a failed script's direct trace writes, counter increments and edits to selected items.",
        PostCondition = "The producer and its dependent matrix and count fail with no leaked evidence or changes.")]
    public void FailedScriptCannotPublishState()
    {
        using var script = CompiledItemTemplate.Compile("""
            [csx:
            Item.ItemTitle = "edited";
            var doc = TraceabilityAnalysis.GetTraceEntityForID("A");
            TraceabilityAnalysis.AddTrace(SourceTraceEntity, Item.ItemID, doc, Item.ItemID);
            throw new InvalidOperationException("broken script");
            ]
            """, "Requirement.html");
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(script));
        var result = calculator.Calculate("A", [new("A",
            [Tag("items", "SLMS:SYS()"), Tag("count", Count), Tag("m", Matrix)])]);
        Assert.That(result.Complete, Is.False);
        Assert.That(result.Results.All(r => !r.Success), Is.True);
        Assert.That(result.Diagnostics.First(), Does.Contain("A/items").And.Contain("Requirement.html").And.Contain("broken script"));
        var issue = result.Results.First().Issues.Single();
        Assert.That(issue.Code, Is.EqualTo("template.failed"));
        Assert.That(issue.ItemId, Is.EqualTo("21"));
        Assert.That(issue.ToString(), Does.Not.Contain("broken script").And.Not.Contain("Requirement.html"));
        Assert.That(result.Evidence, Is.Empty);
        Assert.That(requirements[0].ItemTitle, Is.EqualTo("Selected"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "34f5253d-1cee-412a-9d8d-d191563078b9",
        Purpose = "Discover matrix dependencies inside generated text before issuing a complete result.",
        PostCondition = "A pure retry uses the required document and the outer result requires a full document guard.")]
    public void GeneratedMatrixExpandsTheRequiredDocuments()
    {
        configuration.ConfigVals.SetValue("outer", $"See @@Trace:SYS(ID=21)@@ and @@{Matrix}@@");
        var b = new DocumentSnapshot("B", [Tag("outer", "Config:outer()")]);
        var unverified = calculator.Calculate("B", [b]);
        Assert.That(unverified.Complete, Is.False);
        Assert.That(unverified.AdditionalDocumentIds, Is.EqualTo(new[] { "A" }));
        Assert.That(unverified.Evidence, Is.Empty);
        var a = new DocumentSnapshot("A", [Tag("x", "Trace:SYS(ID=21)")]);
        var result = calculator.Calculate("B", [b, a], additionalDocumentIds: unverified.AdditionalDocumentIds);
        AssertComplete(result);
        Assert.That(result.Results.Single().RequiresProject, Is.True);
        Assert.That(result.Results.Single().Content, Does.Contain("Trace Present"));
        Assert.That(result.Evidence.Select(f => f.DocumentId), Is.EquivalentTo(new[] { "A", "B" }));
    }

    [Test]
    [UnitTestAttribute(Identifier = "c2116226-41e1-4415-9146-c2fa2ab80152",
        Purpose = "Ensure every registered creator has a policy including variants which bypass templates.",
        PostCondition = "Known creators are classified and evidence reconstruction does not replay external actions.")]
    public void PoliciesCoverRegisteredCreatorsAndAvoidExternalWork()
    {
        foreach (var type in ContentCreatorRegistration.CreatorTypes)
        {
            var operation = type.Name switch
            {
                "CommentContentCreator" => "Comment:Note()",
                "ConfigurationValue" => "Config:Key()",
                "Document" => "Document:Title()",
                "Reference" => "Ref:B()",
                "Trace" => "Trace:SYS(ID=21)",
                "PostLayout" => "Post:TOC()",
                "AIContentCreator" => "AI:AIFeedback()",
                "KrokiDiagram" => "Web:KrokiDiagram()",
                "ExcelTable" or "TemplateSection" => $"File:{type.Name}()",
                _ => $"SLMS:{type.Name}()"
            };
            Assert.That(TagDependencies.Describe(Tag("x", operation).Tag, configuration).Unknown, Is.False, type.Name);
        }
        Assert.That(TagDependencies.Describe(Tag("x", "SLMS:UnitTest(CheckResults=true)").Tag, configuration).UsesTemplate, Is.False);
        Assert.That(TagDependencies.Describe(Tag("x", "SLMS:SOUP(Brief=true,CheckSOUP=true)").Tag, configuration).UsesTemplate, Is.True);
        var a = new DocumentSnapshot("A",
            [Tag("diagram", "Web:KrokiDiagram()"), Tag("ai", "AI:AIFeedback()"), Tag("insert", "File:TemplateSection()")]);
        var evidence = calculator.Calculate("A", [a], evidenceOnly: true);
        AssertComplete(evidence);
        Assert.That(evidence.Results, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "8d4decea-1779-4aeb-8329-6dc7797e535b",
        Purpose = "Use the configured truth type when reporting filtered issues for duplicate item IDs.",
        PostCondition = "A missing system trace remains visible despite a software item with the same ID in another project.")]
    public void FilteredMatricesUseTypedIssueSources()
    {
        requirements[0].ItemProject = "SelectedProject";
        data.GetAllSoftwareRequirements().Single().ItemID = "21";
        var doc = new DocumentSnapshot("A",
            [Tag("m", "SLMS:TraceMatrix(source=SYS,ItemProject=SelectedProject)")]);
        var result = calculator.Calculate("A", [doc]);
        AssertComplete(result);
        Assert.That(result.Results.Single().Content, Does.Contain("MISSING").And.Contain("An expected trace from 21"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "ffb49d58-a8f4-4338-ab14-5a0d07b7e13a",
        Purpose = "Invalidate only the affected counts when a generated matrix cannot be completed.",
        PostCondition = "The failed list loses its trace and count contribution and a later reset restores a valid zero.")]
    public void NestedMatrixFailureInvalidatesCountsUntilReset()
    {
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(bridge =>
        {
            bridge.AddTrace(bridge.Item.ItemID);
            return $"@@{Matrix}@@";
        }, ItemTemplateEngine.Dynamic));
        var active = new DocumentSnapshot("A",
        [
            Tag("list", "SLMS:SYS(ItemID=21)"), Tag("count", Count),
            Tag("reset", "Document:CountEntities(entity=SYS,restart=true)"), Tag("after", Count)
        ]);
        var first = calculator.Calculate("A", [active]);
        Assert.That(first.Complete, Is.False);
        Assert.That(first.Evidence, Is.Empty);
        Assert.That(first.Results.Select(r => r.Success), Is.EqualTo(new[] { false, false, true, true }));
        Assert.That(first.Results[0].Issues.Single().NestedPath, Is.EqualTo("/0"));
        Assert.That(first.Results[1].Issues.Single().Code, Is.EqualTo("count.incomplete"));
        Assert.That(first.Results.Last().Content, Is.EqualTo("0"));
        var retry = calculator.Calculate("A", [active], additionalDocumentIds: first.AdditionalDocumentIds);
        AssertComplete(retry);
        Assert.That(retry.Results[0].Content, Does.Contain("Trace Present"));
        Assert.That(retry.Results[1].Content, Is.EqualTo("1"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "17002b75-1a93-4f2c-a3f6-ea1cfec127fb",
        Purpose = "Collect active-item traces from a customized eliminated-item template.",
        PostCondition = "The selected template forwards the active parent exactly once to the owning document.")]
    public void EliminatedCreatorForwardsPendingBridgeTraces()
    {
        var removed = new RequirementItem(RequirementType.SystemRequirement) { ItemID = "40" };
        removed.AddLinkedItem(new ItemLink("21", ItemLinkType.Parent));
        data.GetAllEliminatedSystemRequirements().Returns(new List<EliminatedRequirementItem>
            { new(removed, "Filtered", EliminationReason.FilteredOut) });
        data.GetAllEliminatedSoftwareRequirements().Returns(new List<EliminatedRequirementItem>());
        data.GetAllEliminatedDocumentationRequirements().Returns(new List<EliminatedRequirementItem>());
        data.GetAllEliminatedSoftwareSystemTests().Returns(new List<EliminatedSoftwareSystemTestItem>());
        data.GetAllEliminatedDocContents().Returns(new List<EliminatedDocContentItem>());
        data.GetAllEliminatedAnomalies().Returns(new List<EliminatedAnomalyItem>());
        data.GetAllEliminatedRisks().Returns(new List<EliminatedRiskItem>());
        data.GetAllEliminatedSOUP().Returns(new List<EliminatedSOUPItem>());
        templates.Resolve("Eliminated").Returns(new ItemTemplateRenderer(bridge =>
            bridge.GetLinkedField(bridge.Items.Single(), ItemLinkType.Parent), ItemTemplateEngine.Dynamic));
        var result = calculator.Calculate("A", [new("A", [Tag("list", "SLMS:Eliminated(type=SYSTEM)")])]);
        AssertComplete(result);
        Assert.That(result.Evidence.Single().SourceId, Is.EqualTo("21"));
        Assert.That(result.Evidence.Single().ControlKey, Is.EqualTo("list"));
    }

    [Test]
    [UnitTestAttribute(Identifier = "f879fbd1-c1a1-4ce8-bb51-87f9e2b9cb86",
        Purpose = "Honor cancellation during a per-item template loop and prevent stale writes.",
        PostCondition = "Only the first script runs and the next invocation sees no retained evidence.")]
    public void CancellationStopsTheNextItem()
    {
        using var cancellation = new CancellationTokenSource();
        int invocations = 0;
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(bridge =>
        {
            invocations++;
            bridge.AddTrace(bridge.Item.ItemID);
            cancellation.Cancel();
            return "content";
        }, ItemTemplateEngine.Dynamic));
        var doc = new DocumentSnapshot("A", [Tag("list", "SLMS:SYS()")]);
        Assert.Throws<OperationCanceledException>(() => calculator.Calculate("A", [doc], cancellationToken: cancellation.Token));
        Assert.That(invocations, Is.EqualTo(1));
        var next = calculator.Calculate("A", [new("A", [Tag("matrix", Matrix)])]);
        AssertComplete(next);
        Assert.That(next.Evidence, Is.Empty);
    }

    [Test]
    [UnitTestAttribute(Identifier = "e4d37887-8e32-4a0d-a2e9-11678e273ea3",
        Purpose = "Count selected occurrences independently of rows intentionally omitted from display.",
        PostCondition = "A closed anomaly counts in both calculation modes even though only the open item is rendered and traced.")]
    public void ClosedAnomaliesCountEvenWhenOmitted()
    {
        data.GetAllAnomalies().AddRange([
            new AnomalyItem { ItemID = "41", AnomalyState = "Open" },
            new AnomalyItem { ItemID = "42", AnomalyState = "Closed" }
        ]);
        templates.Resolve("Anomaly").Returns(new ItemTemplateRenderer(bridge =>
        {
            bridge.AddTrace(bridge.Item.ItemID);
            return bridge.Item.ItemID;
        }, ItemTemplateEngine.Dynamic));
        var doc = new DocumentSnapshot("A",
            [Tag("items", "SLMS:Anomaly()"), Tag("count", "Document:CountEntities(entity=AN)")]);
        var count = calculator.Calculate("A", [doc], ["count"]);
        AssertComplete(count);
        Assert.That(count.Results.Single().Content, Is.EqualTo("2"));
        var all = calculator.Calculate("A", [doc]);
        AssertComplete(all);
        Assert.That(all.Results[0].Content, Is.EqualTo("41"));
        Assert.That(all.Results[1].Content, Is.EqualTo("2"));
        Assert.That(all.Evidence.Single().SourceId, Is.EqualTo("41"));
        templates.Received(1).Resolve("Anomaly");
    }

    [Test]
    [UnitTestAttribute(Identifier = "99d21972-aaa7-4bbe-9a8a-4d297a66b1fc",
        Purpose = "Reject custom script writes that would mark another document as having documented an item.",
        PostCondition = "The failed owner is identified and no evidence appears in the unrelated document.")]
    public void ScriptCannotDocumentAnItemOnBehalfOfAnotherDocument()
    {
        templates.Resolve("Requirement").Returns(new ItemTemplateRenderer(bridge =>
        {
            var target = bridge.TraceabilityAnalysis.GetTraceEntityForID("B");
            bridge.TraceabilityAnalysis.AddTrace(bridge.SourceTraceEntity, bridge.Item.ItemID, target, bridge.Item.ItemID);
            return "text";
        }, ItemTemplateEngine.Dynamic));
        var result = calculator.Calculate("A", [new("A", [Tag("list", "SLMS:SYS()")])]);
        Assert.That(result.Complete, Is.False);
        Assert.That(result.Diagnostics.Single(), Does.Contain("A/list").And.Contain("'B'"));
        Assert.That(result.Evidence, Is.Empty);
    }

    [Test]
    [Explicit("Reports warm calculation timings with the shipped DOCX renderer and large linked data sets.")]
    [UnitTestAttribute(Identifier = "ab57880f-260c-40ee-91f9-0953bd714b24",
        Purpose = "Exercise a combined list, count and two-column matrix on one and three thousand linked requirements.",
        PostCondition = "Each item and its parent contribute once and the document and data columns are complete.")]
    public void LargeRequirementCalculation()
    {
        configuration.TraceConfig.Single().Traces["SoftwareRequirement"] =
            new TraceConfigElement { ForwardLinkType = "Child", BackwardLinkType = "Parent" };
        ConfigureCalculator();
        var path = ItemTemplatePaths.Relative("DOCX", "Requirement");
        var assembly = typeof(ItemTemplatePaths).Assembly;
        using var source = assembly.GetManifestResourceStream(assembly.GetName().Name + ".ItemTemplates.DOCX.Requirement.html");
        using var reader = new StreamReader(source);
        var compiled = new ItemTemplateCompiler().Compile(new Dictionary<string, string> { [path] = reader.ReadToEnd() });
        var context = new TemplateLoadContext();
        try
        {
            templates.Resolve("Requirement").Returns(TemplateLoadContext.Bind(context.Load(compiled.Bytes),
                compiled.RendererTypes[path], ItemTemplateEngine.Dynamic));
            var document = new DocumentSnapshot("A",
            [
                Tag("matrix", Matrix), Tag("list", "SLMS:SW()"), Tag("count", "Document:CountEntities(entity=SW)")
            ]);
            foreach (var size in new[] { 1000, 3000 })
            {
                requirements.Clear();
                var software = data.GetAllSoftwareRequirements();
                software.Clear();
                for (int i = 0; i < size; ++i)
                {
                    requirements.Add(new RequirementItem(RequirementType.SystemRequirement)
                        { ItemID = $"SYS-{i}", ItemTitle = $"System requirement {i}" });
                    var item = new RequirementItem(RequirementType.SoftwareRequirement)
                        { ItemID = $"SW-{i}", ItemTitle = $"Software requirement {i}", RequirementDescription = $"Description {i}" };
                    item.AddLinkedItem(new ItemLink($"SYS-{i}", ItemLinkType.Parent));
                    software.Add(item);
                }
                foreach (var mode in new[] { "count", "all" })
                {
                    var timings = new List<double>();
                    for (int repeat = 0; repeat <= 5; repeat++)
                    {
                        var start = Stopwatch.GetTimestamp();
                        var result = calculator.Calculate("A", [document], mode == "all" ? null : ["count"]);
                        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        AssertComplete(result);
                        Assert.That(result.Results.Last().Content, Is.EqualTo(size.ToString()));
                        Assert.That(result.Evidence.Count, Is.EqualTo(mode == "all" ? size * 2 : 0));
                        if (mode == "all")
                        {
                            Assert.That(result.Results[0].Content, Does.Not.Contain("MISSING").And.Contain($"SW-{size - 1}"));
                            Assert.That(result.Results[1].Content, Does.Contain($"Description {size - 1}"));
                        }
                        if (repeat > 0)
                            timings.Add(elapsed);
                    }
                    TestContext.Out.WriteLine($"{size} {mode} median {timings.Order().ElementAt(2):F2} ms, range {timings.Min():F2}-{timings.Max():F2} ms");
                }
            }
        }
        finally
        {
            context.Unload();
        }
    }
}
