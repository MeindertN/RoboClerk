using RoboClerk.Core.Configuration;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Configuration;
using RoboClerk.Server.Services.Documents;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;
using ProjectConfiguration = RoboClerk.Configuration.Configuration;

namespace RoboClerk.Server.Services.Projects
{
    /// <summary>Builds and publishes complete project versions under an exclusive session lease.</summary>
    internal sealed class ProjectLoader(IConfiguration baseConfiguration, IProjectServiceProviderFactory providerFactory)
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public async Task<ProjectLoadResult> LoadAsync(ProjectSessionStore sessions, LoadProjectRequest request)
        {
            try
            {
                var configPath = ProjectPaths.GetInitialConfigurationPath(request.ProjectPath);
                var projectId = request.ProjectIdentifier ?? ProjectPaths.GenerateProjectIdentifier(request.SPDriveId, configPath);
                using var lease = await sessions.AcquireForLoadAsync(projectId, request.SPDriveId, request.ProjectPath,
                    request.ProjectIdentifier != null);
                return Load(lease, request, configPath);
            }
            catch (DataSourceInitializationException ex)
            {
                return new ProjectLoadResult { Error = ex.Message };
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to load SharePoint project {Path}", request.ProjectPath);
                return new ProjectLoadResult { Error = $"Failed to load SharePoint project: {ex.Message}" };
            }
        }

        private ProjectLoadResult Load(ProjectSessionStore.Lease lease, LoadProjectRequest request, string configPath)
        {
            if (lease.IsLoaded)
            {
                var project = lease.Project;
                return new ProjectLoadResult
                {
                    Success = true,
                    ProjectId = lease.ProjectId,
                    Capabilities = ["documentRenderV1", "tagIssuesV1"],
                    ProjectRevision = project.Revision.Current,
                    ProjectName = project.Settings.ProjectName,
                    LastUpdated = project.LastUpdated,
                    Documents = TemplateService.GetDocxDocuments(project.Settings).Select(ToDocumentInfo).ToList()
                };
            }

            if (!ProjectPaths.IsSharePointPath(request.ProjectPath))
                return new ProjectLoadResult { Error = "Only SharePoint project paths are supported for Word add-in use" };

            var sharePoint = providerFactory.CreateSharePointFileProvider(request);
            if (sharePoint == null)
                return new ProjectLoadResult { Error = "Failed to initialize SharePoint file provider" };

            lease.OwnSharePointProvider(sharePoint);
            ProjectConfiguration configuration;
            try
            {
                configuration = ProjectConfigurationService.Load(baseConfiguration, sharePoint, configPath, request, lease.ProjectId);
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to load project configuration from {Path}", configPath);
                return new ProjectLoadResult { Error = $"Failed to load project configuration: {ex.Message}" };
            }

            var documents = TemplateService.GetDocxDocuments(configuration).ToList();
            if (documents.Count == 0)
                return new ProjectLoadResult { Error = "No DOCX documents found in SharePoint project" };

            if (!TryPublish(lease, request.ProjectPath, sharePoint, configuration, service => service.LoadInitial(documents)))
                return new ProjectLoadResult { Error = "The project was unloaded during loading." };

            logger.Info("Loaded project {ProjectId} with {Count} DOCX documents", lease.ProjectId, documents.Count);
            return new ProjectLoadResult
            {
                Success = true,
                ProjectId = lease.ProjectId,
                Capabilities = ["documentRenderV1", "tagIssuesV1"],
                ProjectRevision = lease.Project.Revision.Current,
                ProjectName = configuration.ProjectName,
                Documents = documents.Select(ToDocumentInfo).ToList()
            };
        }

        private static DocumentInfo ToDocumentInfo(DocumentConfig document) =>
            new(document.RoboClerkID, document.DocumentTitle, document.DocumentTemplate);

        public RefreshResult Refresh(ProjectSessionStore.Lease lease, bool processTags)
        {
            // A pending SharePoint save may have outlived its session.
            if (!lease.IsActive)
                return new RefreshResult { Error = "The project was unloaded or replaced while saving." };

            try
            {
                var project = lease.Project;
                var configuration = project.Configuration.Reload();
                if (!TemplateService.GetDocxDocuments(configuration).Any())
                    throw new InvalidOperationException("No DOCX documents found in SharePoint project");
                if (!TryPublish(lease, project.ProjectPath, project.Files, configuration,
                    service => service.LoadForRefresh(processTags, requireComplete: true)))
                    return new RefreshResult { Error = "The project changed during reload." };

                logger.Info("Refreshed documents for SharePoint project {ProjectId}", lease.ProjectId);
                return new RefreshResult { Success = true, ProjectRevision = lease.Project.Revision.Current };
            }
            catch (Exception ex)
            {
                // The saved project or template set may already have changed. Old previews remain
                // available with their old revision, but cannot certify the new saved project.
                lease.Project.Revision.OutOfSync = true;
                logger.Error(ex, "Failed to refresh documents for SharePoint project {ProjectId}", lease.ProjectId);
                return new RefreshResult { Error = $"Failed to refresh documents: {ex.Message}" };
            }
        }

        private bool TryPublish(ProjectSessionStore.Lease lease, string path, IFileProviderPlugin files,
            ProjectConfiguration configuration, Action<DocumentProcessingService> load)
        {
            var next = providerFactory.CreateProject(files, configuration, path);
            var published = false;
            try
            {
                next.Catalog.Capture(lease.IsLoaded ? lease.Project.Catalog.UsedStems : null);
                load(next.Documents);
                published = lease.TryPublish(next);
                return published;
            }
            finally
            {
                if (!published)
                    next.Dispose();
            }
        }
    }
}
