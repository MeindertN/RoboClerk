using NSubstitute;
using NUnit.Framework;
using RoboClerk.ContentCreators;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using System;

namespace RoboClerk.Tests
{
    [TestFixture]
    public class TestTagRenderingService
    {
        private readonly DocumentConfig config = new("Doc1", "D1", "Overview", "OV", "overview.docx");
        private IContentCreatorFactory creators;
        private TagRenderingService renderer;

        [SetUp]
        public void Setup()
        {
            creators = Substitute.For<IContentCreatorFactory>();
            renderer = new TagRenderingService(creators);
        }

        private static IRoboClerkTag Tag(DataSource source, string id, string contents = "original")
        {
            var tag = Substitute.For<IRoboClerkTag>();
            tag.Source.Returns(source);
            tag.ContentCreatorID.Returns(id);
            tag.Contents = contents;
            return tag;
        }

        private IContentCreator RegisterCreator(DataSource source, string id)
        {
            var creator = Substitute.For<IContentCreator>();
            creators.CreateContentCreator(source, id).Returns(creator);
            return creator;
        }

        private void RenderDocument(params IRoboClerkTag[] tags)
        {
            var document = Substitute.For<IDocument>();
            document.RoboClerkTags.Returns(tags);
            renderer.RenderDocument(document, config);
        }

        [UnitTestAttribute(
            Identifier = "2c915fc0-c6cc-4356-80fa-7a41a4f53442",
            Purpose = "Render a trace tag that produces two inline configuration tags",
            PostCondition = "The default trace creator receives the document and both substitutions appear in order")]
        [Test]
        public void RenderDocument_TraceWithNestedSiblings_ExpandsBoth()
        {
            var tag = Tag(DataSource.Trace, "Requirement");
            RegisterCreator(DataSource.Trace, null).GetContent(tag, config)
                .Returns("Release @@Config:Value(key=Name)@@ / @@Config:Value(key=Version)@@.");
            RegisterCreator(DataSource.Config, "Value").GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns(call => call.Arg<IRoboClerkTag>().GetParameterOrDefault("key"));

            RenderDocument(tag);

            Assert.That(tag.Contents, Is.EqualTo("Release Name / Version."));
        }

        [UnitTestAttribute(
            Identifier = "39e6466d-f0c5-4538-b06f-4f2f752ddb10",
            Purpose = "Process an unknown tag and an unchanged template tag containing a nested expression",
            PostCondition = "Both keep their original contents without invoking an unknown or nested creator")]
        [Test]
        public void RenderDocument_UnknownAndUnchangedTags_SkipsExpansion()
        {
            const string expression = "@@Config:Value(key=Version)@@";
            var unknown = Tag(DataSource.Unknown, "Missing");
            var unchanged = Tag(DataSource.Document, "Title", expression);
            RegisterCreator(DataSource.Document, "Title").GetContent(unchanged, config).Returns(expression);

            RenderDocument(unknown, unchanged);

            Assert.That(unknown.Contents, Is.EqualTo("original"));
            Assert.That(unchanged.Contents, Is.EqualTo(expression));
            creators.DidNotReceive().CreateContentCreator(DataSource.Unknown, Arg.Any<string>());
            creators.DidNotReceive().CreateContentCreator(DataSource.Config, Arg.Any<string>());
        }

        [UnitTestAttribute(
            Identifier = "d93b2521-a49e-4d74-a8dd-890a68249fca",
            Purpose = "Render a template with an unavailable creator followed by a comment",
            PostCondition = "The failed tag displays its creator name and rendering continues through the empty comment")]
        [Test]
        public void RenderDocument_MissingCreator_InsertsDiagnosticAndContinues()
        {
            var missing = Tag(DataSource.Source, "Missing");
            var comment = Tag(DataSource.Comment, "Note");
            creators.CreateContentCreator(DataSource.Source, "Missing").Returns(_ => throw new InvalidOperationException());
            RegisterCreator(DataSource.Comment, "Note").GetContent(comment, config).Returns(string.Empty);

            RenderDocument(missing, comment);

            Assert.That(missing.Contents, Is.EqualTo(
                "UNABLE TO CREATE CONTENT, ENSURE THAT THE CONTENT CREATOR CLASS 'Source:Missing' IS KNOWN TO ROBOCLERK.\n"));
            Assert.That(comment.Contents, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "4f507147-3b7d-498a-a352-f7d84c6f7d25",
            Purpose = "Process a trace tag whose creator rejects a trace relationship",
            PostCondition = "The trace failure reaches the caller and the original content remains unchanged")]
        [Test]
        public void RenderDocument_TraceFailure_PropagatesException()
        {
            var tag = Tag(DataSource.Trace, "Requirement");
            var failure = new InvalidOperationException("Invalid trace");
            RegisterCreator(DataSource.Trace, null).GetContent(tag, config).Returns(_ => throw failure);

            Assert.That(Assert.Throws<InvalidOperationException>(() => RenderDocument(tag)), Is.SameAs(failure));
            Assert.That(tag.Contents, Is.EqualTo("original"));
        }

        [UnitTestAttribute(
            Identifier = "8455ab4b-2819-479d-875d-c699252eecda",
            Purpose = "Refresh a Word control whose top-level creator returns its existing nested expression",
            PostCondition = "The requested creator ID is honored and the nested value is refreshed")]
        [Test]
        public void RenderControl_UnchangedExpression_StillExpandsNestedTag()
        {
            const string expression = "@@Config:Value(key=Version)@@";
            var tag = Tag(DataSource.Trace, "Requirement", expression);
            RegisterCreator(DataSource.Trace, "Requirement").GetContent(tag, config).Returns(expression);
            RegisterCreator(DataSource.Config, "Value").GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns("2.0");

            renderer.RenderControl(tag, config);

            Assert.That(tag.Contents, Is.EqualTo("2.0"));
        }

        [UnitTestAttribute(
            Identifier = "5a15faba-4835-4e6b-bb72-405157ede17c",
            Purpose = "Refresh an individual Word control with an unavailable creator",
            PostCondition = "The caller receives the creator failure and the control keeps its original content")]
        [Test]
        public void RenderControl_MissingCreator_PropagatesException()
        {
            var tag = Tag(DataSource.Source, "Missing");
            var failure = new InvalidOperationException("Creator unavailable");
            creators.CreateContentCreator(DataSource.Source, "Missing").Returns(_ => throw failure);

            Assert.That(Assert.Throws<InvalidOperationException>(() => renderer.RenderControl(tag, config)), Is.SameAs(failure));
            Assert.That(tag.Contents, Is.EqualTo("original"));
        }

        [UnitTestAttribute(
            Identifier = "38af2126-4696-450e-91de-53fe30a0f021",
            Purpose = "Render a Word control with an unavailable nested creator followed by a configuration value",
            PostCondition = "The failing nested tag produces the template diagnostic and its sibling still renders with independent counters")]
        [Test]
        public void RenderControl_NestedCreatorFails_RendersDiagnosticAndSibling()
        {
            var tag = Tag(DataSource.Document, "Title");
            RegisterCreator(DataSource.Document, "Title").GetContent(tag, config)
                .Returns("@@Source:Missing()@@ / @@Config:Version()@@");
            DocumentConfig first = null;
            DocumentConfig second = null;
            RegisterCreator(DataSource.Source, "Missing").GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns(call =>
                {
                    first = call.Arg<DocumentConfig>();
                    throw new InvalidOperationException("Cannot generate content");
                });
            RegisterCreator(DataSource.Config, "Version").GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns(call =>
                {
                    second = call.Arg<DocumentConfig>();
                    return "2.0";
                });

            renderer.RenderControl(tag, config);

            Assert.That(tag.Contents, Does.Contain("Source:Missing").And.EndWith(" / 2.0"));
            Assert.That(first, Is.Not.SameAs(config));
            Assert.That(second, Is.Not.SameAs(config).And.Not.SameAs(first));
        }

        [UnitTestAttribute(
            Identifier = "1ccbcf36-d60a-4dc4-96cf-5468f2b7d7fd",
            Purpose = "Render a creator that keeps emitting another nested tag",
            PostCondition = "Expansion ends after five nested passes with the next expression still present")]
        [Test]
        public void RenderControl_RepeatedNestedTag_StopsAfterFivePasses()
        {
            const string next = "@@Config:Next()@@";
            var tag = Tag(DataSource.Document, "Title");
            RegisterCreator(DataSource.Document, "Title").GetContent(tag, config).Returns(next);
            var nested = RegisterCreator(DataSource.Config, "Next");
            nested.GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>())
                .Returns("1" + next, "2" + next, "3" + next, "4" + next, "5" + next, "end");

            renderer.RenderControl(tag, config);

            Assert.That(tag.Contents, Is.EqualTo("12345" + next));
            nested.Received(5).GetContent(Arg.Any<IRoboClerkTag>(), Arg.Any<DocumentConfig>());
        }
    }
}
