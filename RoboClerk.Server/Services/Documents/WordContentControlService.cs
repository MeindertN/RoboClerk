using RoboClerk.Core;
using RoboClerk.Core.Calculations;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Models;
using System.Text;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents
{
    internal delegate Task<string?> RenderStandalone(RoboClerkContentControlTagRequest request,
        string documentId, string? originalSource);

    /// <summary>Renders one real or virtual content control for the Word add-in.</summary>
    internal sealed class WordContentControlService(
        IConfiguration configuration, TemplateService templates, DocumentProcessingService documents,
        DocumentContentControlManager controls, RenderStandalone render)
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public Dictionary<string, int> GetVirtualTagStatistics() => controls.GetVirtualTagStatistics();

        public async Task<TagContentResult> RenderAsync(RoboClerkContentControlTagRequest request)
        {
            try
            {
                var (config, error) = templates.ResolveDocument(request.DocumentId);
                if (config == null)
                    return new TagContentResult { Success = false, Error = error };

                DocxDocument document;
                try
                {
                    document = documents.GetOrLoad(config);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "Could not load document {DocumentId}", config.RoboClerkID);
                    return new TagContentResult { Success = false, Error = $"Failed to load document: {ex.Message}" };
                }

                var existing = document.RoboClerkTags.OfType<RoboClerkDocxTag>()
                    .FirstOrDefault(candidate => candidate.ContentControlId == request.ContentControlId);
                if (existing == null)
                    controls.GetOrCreateContentControl(config.RoboClerkID, request.ContentControlId,
                        request.RoboClerkTag, configuration);

                var tag = new VirtualDocxTag(request.ContentControlId, request.RoboClerkTag,
                    configuration, existing?.OriginalContents);
                var dependency = TagDependencies.Describe(tag, configuration);
                if (dependency.IsCount || dependency.IsMatrix)
                    return new TagContentResult { Error = "This calculation requires a document snapshot. Refresh with the updated Word add-in." };

                var content = await render(request, config.RoboClerkID, existing?.OriginalContents);
                if (string.IsNullOrEmpty(content))
                    return new TagContentResult { Success = false, Error = "No content generated" };

                return new TagContentResult
                {
                    Success = true,
                    Content = content,
                    UpdatedTag = PreserveKrokiSource(tag, request.RoboClerkTag)
                };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to render Word control {ControlId}", request.ContentControlId);
                return new TagContentResult { Success = false, Error = $"Failed to generate content: {ex.Message}" };
            }
        }

        internal static string? PreserveKrokiSource(RoboClerkDocxTag tag, string tagDefinition)
        {
            if (tag.Source != DataSource.Web ||
                !string.Equals(tag.ContentCreatorID, "KrokiDiagram", StringComparison.OrdinalIgnoreCase) ||
                !string.IsNullOrEmpty(tag.GetParameterOrDefault("payload")) ||
                string.IsNullOrWhiteSpace(tag.OriginalContents))
            {
                return null;
            }

            // The generated image replaces the content-control text in Word. Store the source in its tag.
            var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(tag.OriginalContents));
            var separator = tag.Parameters.Any() ? ", " : string.Empty;
            return tagDefinition.Insert(tagDefinition.LastIndexOf(')'), $"{separator}payload={payload}");
        }
    }
}
