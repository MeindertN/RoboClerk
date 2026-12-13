using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using System.IO;

namespace RoboClerk.Tests.Server
{
    internal static class WordDocumentTestData
    {
        internal static byte[] CreateValidDocx(OpenXmlElement bodyContent = null)
        {
            using var stream = new MemoryStream();
            using (var wordDocument = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
            {
                var mainPart = wordDocument.AddMainDocumentPart();
                mainPart.Document = new Document(new Body(bodyContent ?? new Paragraph(new Run(new Text("Test")))));
            }
            return stream.ToArray();
        }

        internal static SdtBlock CreateControl(string tagDefinition, string source, int id = 12345) =>
            new(new SdtProperties(new SdtId { Val = id }, new Tag { Val = tagDefinition }),
                new SdtContentBlock(new Paragraph(new Run(new Text(source)))));
    }
}
