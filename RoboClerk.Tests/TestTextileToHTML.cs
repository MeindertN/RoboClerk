using NUnit.Framework;
using NUnit.Framework.Legacy;
using RoboClerk.Redmine;
using System;
using System.Linq;
using System.Xml.Linq;

namespace RoboClerk.Tests
{
    [TestFixture]
    [Description("Tests for the TextileToHTMLConverter class")]
    public class TextileToHTMLConverterTests
    {
        private TextileToHTMLConverter converter;

        [SetUp]
        public void TestSetup()
        {
            converter = new TextileToHTMLConverter();
        }

        [UnitTestAttribute(
            Identifier = "8F3A5E92-D713-4E8B-9F3C-A4B5D7C86E9E",
            Purpose = "Verify that the converter handles null input appropriately",
            PostCondition = "An ArgumentNullException is thrown")]
        [Test]
        public void TestNullInput()
        {
            // Arrange & Act & Assert
            Assert.Throws<ArgumentNullException>(() => converter.Convert(null));
        }

        [UnitTestAttribute(
            Identifier = "7B42E981-F5A3-4D69-B8D2-6EDF7C54E3A9",
            Purpose = "Verify that the converter handles empty input appropriately",
            PostCondition = "An empty string is returned")]
        [Test]
        public void TestEmptyInput()
        {
            // Arrange
            string textile = string.Empty;

            // Act
            string result = converter.Convert(textile);

            // Assert
            ClassicAssert.AreEqual("", result);
        }

        [UnitTestAttribute(
            Identifier = "A1B2C3D4-E5F6-7890-ABCD-EF1234567892",
            Purpose = "Verify that the converter correctly preserves inline RoboClerk tags",
            PostCondition = "Inline RoboClerk tags are preserved unchanged")]
        [Test]
        public void TestInlineRoboClerkTags()
        {
            // Arrange
            string textile = "This is some text with @@inline tag@@ and more text.";

            // Act
            string result = converter.Convert(textile);

            // Assert
            ClassicAssert.IsTrue(result.Contains("@@inline tag@@"));
        }

        [UnitTestAttribute(
            Identifier = "B2C3D4E5-F6A7-8901-2345-6789ABCDEF03",
            Purpose = "Verify that the converter correctly preserves block RoboClerk tags",
            PostCondition = "Block RoboClerk tags are preserved unchanged")]
        [Test]
        public void TestBlockRoboClerkTags()
        {
            // Arrange
            string textile = "This is some text.\n@@@\nBlock tag content\nwith multiple lines\n@@@\nAnd more text.";

            // Act
            string result = converter.Convert(textile);

            // Assert
            ClassicAssert.IsTrue(result.Contains("@@@\nBlock tag content\nwith multiple lines\n@@@"));
        }

        [UnitTestAttribute(
            Identifier = "C3D4E5F6-A7B8-9012-3456-789ABCDEF014",
            Purpose = "Verify that the converter correctly preserves multiple RoboClerk tags",
            PostCondition = "Multiple RoboClerk tags are all preserved unchanged")]
        [Test]
        public void TestMultipleRoboClerkTags()
        {
            // Arrange
            string textile = "Text with @@tag1@@ and @@tag2@@ and @@@\nblock tag\n@@@ content.";

            // Act
            string result = converter.Convert(textile);

            // Assert
            ClassicAssert.IsTrue(result.Contains("@@tag1@@"));
            ClassicAssert.IsTrue(result.Contains("@@tag2@@"));
            ClassicAssert.IsTrue(result.Contains("@@@\nblock tag\n@@@"));
        }

        [UnitTestAttribute(
            Identifier = "56A69C00-7994-468B-BA43-6F22C5A2D4F4",
            Purpose = "Verify that the converter correctly handles RoboClerk tags with textile formatting",
            PostCondition = "RoboClerk tags are preserved while textile formatting is converted")]
        [Test]
        public void TestRoboClerkTagsWithTextileFormatting()
        {
            const string block = "@@@\nBlock tag with *bold* and _italic_\n@@@";
            const string textile = "h1. Heading\n\nSome *bold* text with @@inline tag@@ and _italic_ text.\n\n" + block;

            var html = ConvertFragment(textile);

            Assert.That(html.Elements().Select(FormatElement),
                Is.EqualTo(new[]
                {
                    "<h1>Heading</h1>",
                    "<p>Some <strong>bold</strong> text with @@inline tag@@ and <em>italic</em> text.</p>",
                    $"<p>{block}</p>"
                }));
        }

        [UnitTestAttribute(
            Identifier = "5108B522-E67D-4E81-8ACD-253FCC62429F",
            Purpose = "Verify that the converter correctly handles empty RoboClerk tags",
            PostCondition = "Empty RoboClerk tags are preserved unchanged")]
        [Test]
        public void TestEmptyRoboClerkTags()
        {
            // Arrange
            string textile = "Text with @@@@ and @@@@@@@ content.";

            // Act
            string result = converter.Convert(textile);

            // Assert
            ClassicAssert.IsTrue(result.Contains("@@@@"));
            ClassicAssert.IsTrue(result.Contains("@@@@@@@"));
        }

        [UnitTestAttribute(
            Identifier = "C3F3ECFC-D700-4857-B9B0-A5E8302CCC26",
            Purpose = "Convert a Textile list, code block and table containing the same RoboClerk tag",
            PostCondition = "Each tag appears once in its original list item, code block or table cell")]
        [Test]
        public void TestRoboClerkTagsInComplexScenarios()
        {
            string textile = "h1. Main Heading\n\n* List item with @@tag@@\n* Another item\n\n<pre>Code with @@tag@@</pre>\n\n|_. Header|_. Content|\n|@@tag@@|Normal content|";

            var html = ConvertFragment(textile);

            Assert.That(html.Elements().Select(element => element.Name.LocalName),
                Is.EqualTo(new[] { "h1", "ul", "pre", "table" }));
            Assert.That(html.Element("h1").Value, Is.EqualTo("Main Heading"));
            Assert.That(html.Element("ul").Elements("li").Select(item => item.Value),
                Is.EqualTo(new[] { "List item with @@tag@@", "Another item" }));
            Assert.That(html.Element("pre").Value, Is.EqualTo("Code with @@tag@@"));
            Assert.That(html.Element("table").Descendants("td").Select(cell => cell.Value),
                Is.EqualTo(new[] { "@@tag@@", "Normal content" }));
            Assert.That(html.Value.Split("@@tag@@").Length - 1, Is.EqualTo(3));
        }

        [UnitTestAttribute(
            Identifier = "EB577702-7A9F-4999-82CD-C210D6B6A35B",
            Purpose = "Verify that the converter correctly converts basic textile formatting",
            PostCondition = "Basic textile formatting is converted to HTML")]
        [Test]
        public void TestBasicTextileFormatting()
        {
            var html = ConvertFragment("h1. Heading\n\n*Bold text* and _italic text_.");

            Assert.That(html.Elements().Select(FormatElement),
                Is.EqualTo(new[] { "<h1>Heading</h1>", "<p><strong>Bold text</strong> and <em>italic text</em>.</p>" }));
        }

        private XElement ConvertFragment(string textile) =>
            XElement.Parse($"<root>{converter.Convert(textile)}</root>");

        private static string FormatElement(XElement element) =>
            element.ToString(SaveOptions.DisableFormatting).ReplaceLineEndings("\n");
    }
} 