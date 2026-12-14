using RoboClerk.ContentCreators;
using RoboClerk.Core.Configuration;

namespace RoboClerk.Core
{
    /// <summary>Renders document templates and individual content controls using the project's creators.</summary>
    public sealed class TagRenderingService(IContentCreatorFactory creators)
    {
        internal const int MaxNestedPasses = 5;
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public void RenderDocument(IDocument document, DocumentConfig config)
        {
            var changed = false;
            foreach (var tag in document.RoboClerkTags.ToList())
            {
                if (!RenderTemplateTag(tag, config))
                    continue;

                changed = true;
                ExpandNestedTags(tag);
            }

            // Text tags have offsets into the original text. DOCX controls retain their XML and metadata.
            if (changed && document.DocumentType == DocumentType.Text)
                document.FromString(document.ToText());
        }

        // Word requests must report creator failures and refresh nested values even if the outer text is unchanged.
        public void RenderControl(IRoboClerkTag tag, DocumentConfig config)
        {
            tag.Contents = GetContent(tag, config);
            ExpandNestedTags(tag);
        }

        private string GetContent(IRoboClerkTag tag, DocumentConfig config) =>
            creators.CreateContentCreator(tag.Source, tag.ContentCreatorID).GetContent(tag, config);

        private bool RenderTemplateTag(IRoboClerkTag tag, DocumentConfig config)
        {
            if (tag.Source == DataSource.Unknown)
                return false;

            string content;
            if (tag.Source == DataSource.Trace)
            {
                // Trace failures invalidate the document and must reach the caller.
                logger.Debug("Rendering trace tag {Id}", tag.GetParameterOrDefault("ID", "ERROR"));
                content = creators.CreateContentCreator(DataSource.Trace).GetContent(tag, config);
            }
            else
            {
                try
                {
                    content = GetContent(tag, config);
                }
                catch (InvalidOperationException ex)
                {
                    logger.Warn(ex, "Cannot render template tag {Source}:{Creator}", tag.Source, tag.ContentCreatorID);
                    content = $"UNABLE TO CREATE CONTENT, ENSURE THAT THE CONTENT CREATOR CLASS '{tag.Source}:{tag.ContentCreatorID}' IS KNOWN TO ROBOCLERK.\n";
                }
            }

            if (tag.Contents == content)
                return false;

            tag.Contents = content;
            return true;
        }

        private void ExpandNestedTags(IRoboClerkTag parent)
        {
            for (var pass = 0; pass < MaxNestedPasses && !string.IsNullOrEmpty(parent.Contents); pass++)
            {
                var text = parent.Contents;
                var tags = RoboClerkTextParser.ExtractRoboClerkTags(text);
                var changed = false;
                foreach (var nested in tags)
                {
                    // Each nested creator gets independent document counters.
                    var temporary = new DocumentConfig("temp", "temp", "temp", "temp", "temp");
                    changed |= RenderTemplateTag(nested, temporary);
                }
                if (!changed)
                    break;

                parent.Contents = RoboClerkTextParser.ReInsertRoboClerkTags(text, tags);
            }
        }
    }
}
