using RoboClerk.Core;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.DocxSupport;
using RoboClerk.Server.Models;
using System.Collections.Concurrent;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Documents
{
    internal delegate void PrepareDocument(DocxDocument document, DocumentConfig config);

    /// <summary>Owns the DOCX templates loaded for one version of a project's configuration.</summary>
    internal sealed class DocumentProcessingService(
        IConfiguration configuration, TemplateService templates, DocumentContentControlManager controls,
        PrepareDocument prepare) : IDisposable
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private readonly ConcurrentDictionary<string, DocxDocument> documents = new();

        public void LoadInitial(IEnumerable<DocumentConfig> configured)
        {
            try
            {
                foreach (var document in configured)
                    LoadAndCache(document, processTags: true);
            }
            catch
            {
                Clear();
                throw;
            }
        }

        public void LoadForRefresh(bool processTags, bool requireComplete = false)
        {
            // A best-effort refresh of an existing cache can retry individual files.
            // Publishing a replacement project requires every configured file.
            foreach (var document in TemplateService.GetDocxDocuments(configuration))
            {
                try
                {
                    LoadAndCache(document, processTags);
                }
                catch (Exception ex) when (!requireComplete && ex is not DataSourceInitializationException)
                {
                    logger.Warn(ex, "Could not refresh document {DocumentId}", document.RoboClerkID);
                }
            }
        }

        public bool RefreshDocument(string documentId)
        {
            var document = TemplateService.GetDocxDocuments(configuration)
                .FirstOrDefault(candidate => candidate.RoboClerkID == documentId);
            if (document == null)
                return false;

            LoadAndCache(document, processTags: true);
            controls.ClearVirtualTagsForDocument(documentId);
            return true;
        }

        private void LoadAndCache(DocumentConfig config, bool processTags)
        {
            var id = config.RoboClerkID;
            var replacement = Load(config, processTags);
            // Keep the current document available until its replacement is ready.
            while (!documents.TryAdd(id, replacement))
            {
                if (documents.TryGetValue(id, out var previous) && documents.TryUpdate(id, replacement, previous))
                {
                    previous.Dispose();
                    return;
                }
            }
        }

        public DocxDocument GetOrLoad(DocumentConfig config)
        {
            if (documents.TryGetValue(config.RoboClerkID, out var cached))
                return cached;

            // A Word request only renders the requested control.
            var loaded = Load(config, processTags: false);
            var document = documents.GetOrAdd(config.RoboClerkID, loaded);
            if (document != loaded)
                loaded.Dispose();
            return document;
        }

        public void Dispose() => Clear();

        public void Clear()
        {
            foreach (var id in documents.Keys)
            {
                if (documents.TryRemove(id, out var document))
                    document.Dispose();
            }
        }

        private DocxDocument Load(DocumentConfig config, bool processTags)
        {
            logger.Info("Reading document template {DocumentId}", config.RoboClerkID);
            using var template = new MemoryStream(templates.ReadConfiguredTemplate(config));
            var document = new DocxDocument(config.DocumentTitle, config.DocumentTemplate, configuration);
            try
            {
                document.FromStream(template);
                if (processTags)
                    prepare(document, config.ForCalculation());

                return document;
            }
            catch
            {
                document.Dispose();
                throw;
            }
        }
    }
}
