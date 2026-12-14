using DocumentFormat.OpenXml.Wordprocessing;
using DocumentFormat.OpenXml;
using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.DocxSupport;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Models
{
    /// <summary>
    /// Virtual implementation of RoboClerkDocxTag that doesn't modify the original document.
    /// Used for dynamic content control creation in the Word add-in scenario.
    /// </summary>
    public class VirtualDocxTag : RoboClerkDocxTag
    {
        private readonly string virtualContentControlId;

        public VirtualDocxTag(string contentControlId, string roboclerkTag, IConfiguration? configuration = null,
            string? originalSource = null)
            : base(CreateVirtualContentControl(contentControlId, roboclerkTag, originalSource), configuration)
        {
            virtualContentControlId = contentControlId;
        }

        /// <summary>
        /// Creates a minimal SDT element that serves as a placeholder for OpenXML generation
        /// without affecting any actual document structure.
        /// </summary>
        private static SdtElement CreateVirtualContentControl(string contentControlId, string roboclerkTag, string? originalSource)
        {
            // Parse the content control ID to int, defaulting to a hash if not numeric
            int numericId;
            if (uint.TryParse(contentControlId, out var unsigned))
                numericId = unchecked((int)unsigned);
            else if (!int.TryParse(contentControlId, out numericId))
            {
                int hash = contentControlId.GetHashCode();
                numericId = hash == int.MinValue ? int.MaxValue : Math.Abs(hash);
            }

            // Create a minimal SDT element structure
            var sdt = new SdtBlock();
            var properties = new SdtProperties();
            properties.Append(new SdtId() { Val = numericId });
            properties.Append(new Tag() { Val = roboclerkTag }); // Will be overridden by property setting
            sdt.Append(properties);
            var content = new SdtContentBlock();
            if (originalSource != null)
                content.Append(new Paragraph(new Run(new Text(originalSource))));
            sdt.Append(content);
            
            return sdt;
        }

        /// <summary>
        /// Override to return the virtual content control ID
        /// </summary>
        public new string ContentControlId => virtualContentControlId;
    }
}