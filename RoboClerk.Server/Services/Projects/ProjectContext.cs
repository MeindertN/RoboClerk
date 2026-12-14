using RoboClerk.ContentCreators;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Configuration;
using RoboClerk.Server.Services.Documents;
using ProjectConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Services.Projects
{
    /// <summary>The services and documents for a single version of a loaded project.</summary>
    internal sealed class ProjectContext(
        string projectPath, ProjectConfiguration settings, IDisposable? lifetime,
        DocumentProcessingService documents, TemplateService templates, WordContentControlService word,
        ProjectConfigurationService configuration, IFileProviderPlugin files, Func<IDataSources> getDataSources,
        ProjectRevision revision, DocumentRenderService renderer, ProjectItemTemplateCatalog catalog) : IDisposable
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        public string ProjectPath { get; } = projectPath;
        public ProjectConfiguration Settings { get; } = settings;
        public IFileProviderPlugin Files { get; } = files;
        public ProjectConfigurationService Configuration { get; } = configuration;
        public DocumentProcessingService Documents { get; } = documents;
        public TemplateService Templates { get; } = templates;
        public WordContentControlService Word { get; } = word;
        public DateTime LastUpdated { get; set; }
        public ProjectRevision Revision { get; } = revision;
        public DocumentRenderService Renderer { get; } = renderer;
        public ProjectItemTemplateCatalog Catalog { get; } = catalog;

        public List<ContentCreatorMetadata> GetContentCreatorMetadata(bool refresh)
        {
            if (refresh)
                ContentCreatorMetadataRegistry.Refresh();

            return WordTagMetadata.ForProject(Settings, Files);
        }

        public RefreshResult RefreshDataSources()
        {
            try
            {
                bool loaded = Revision.DataRefreshedAt.HasValue;
                var sources = getDataSources();
                if (loaded)
                    sources.RefreshDataSources();
                Revision.DataChanged();
                Renderer.Invalidate();
                logger.Info("Refreshed data sources for SharePoint project {ProjectId}", Settings.ProjectID);
                return new RefreshResult { Success = true, ProjectRevision = Revision.Current };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to refresh data sources for SharePoint project {ProjectId}", Settings.ProjectID);
                return new RefreshResult { Error = $"Failed to refresh data sources: {ex.Message}" };
            }
        }

        public RefreshResult RefreshDocument(string documentId)
        {
            try
            {
                if (!Documents.RefreshDocument(documentId))
                    return new RefreshResult { Error = $"Document {documentId} not found in project configuration" };

                Renderer.Invalidate();
                LastUpdated = DateTime.UtcNow;
                logger.Info("Refreshed document {DocumentId} in SharePoint project {ProjectId}", documentId, Settings.ProjectID);
                return new RefreshResult { Success = true, ProjectRevision = Revision.Current };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to refresh document {DocumentId} in SharePoint project {ProjectId}", documentId, Settings.ProjectID);
                return new RefreshResult { Error = $"Failed to refresh document: {ex.Message}" };
            }
        }

        public void Dispose() => DisposeResource(lifetime);

        internal static void DisposeResource(object? resource)
        {
            try
            {
                (resource as IDisposable)?.Dispose();
            }
            catch (Exception ex)
            {
                // Cleanup must not hide a load failure or invalidate an already published replacement.
                logger.Warn(ex, "Failed to dispose project resource {Resource}", resource!.GetType().Name);
            }
        }
    }
}
