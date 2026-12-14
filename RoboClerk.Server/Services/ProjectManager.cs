using RoboClerk.ContentCreators;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Projects;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services
{
    public class ProjectManager(IConfiguration baseConfiguration, IProjectServiceProviderFactory providerFactory)
        : IProjectManager, IDisposable
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private readonly ProjectSessionStore sessions = new();
        private readonly ProjectLoader loader = new(baseConfiguration, providerFactory);

        public Task<ProjectLoadResult> LoadProjectAsync(LoadProjectRequest request) =>
            loader.LoadAsync(sessions, request);

        public Task UnloadProjectAsync(string projectId)
        {
            sessions.Unload(projectId);
            return Task.CompletedTask;
        }

        public void Dispose() => sessions.Dispose();

        // Only a SharePoint project with a working file provider and loaded templates is published.
        public bool ValidateProjectForWordAddInAsync(string projectId, LoadProjectRequest request) =>
            sessions.IsLoaded(projectId);

        public Task<List<ContentCreatorMetadata>> GetContentCreatorMetadataAsync(string projectId, bool refresh = false) =>
            sessions.ExecuteAsync(projectId, project => project.GetContentCreatorMetadata(refresh));

        public Task<byte[]> GetTemplateFileContentAsync(string projectId, string fileName) =>
            sessions.ExecuteAsync(projectId, project => project.Templates.GetTemplateFileContentAsync(fileName));

        public async Task<byte[]> GetTemplateFileContentAsync(string projectId, string fileName, string projectRevision,
            CancellationToken cancellationToken)
        {
            using var lease = await sessions.AcquireAsync(projectId, cancellationToken: cancellationToken);
            lease.Project.Revision.Require(projectRevision);
            var content = await lease.Project.Templates.GetTemplateFileContentAsync(fileName, projectRevision, cancellationToken);
            if (!lease.IsActive)
                throw new RenderConflictException("Project unloaded during download.", projectRevision);
            return content;
        }

        public async Task<DocumentRenderResult> RenderDocumentAsync(string projectId, DocumentRenderRequest request,
            CancellationToken cancellationToken)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            using var lease = await sessions.AcquireAsync(projectId, cancellationToken: cancellationToken);
            var queued = timer.ElapsedMilliseconds;
            var result = await lease.Project.Renderer.RenderAsync(request, cancellationToken);
            logger.Debug("Word {Mode} for {ProjectId}/{DocumentId}, {Controls} controls, queued {Queued} ms, total {Total} ms, complete {Complete}",
                request.Mode, projectId, result.RoboClerkId, request.Controls.Count, queued, timer.ElapsedMilliseconds, result.Complete);
            if (!lease.IsActive)
                throw new RenderConflictException("The project was unloaded during calculation.", result.ProjectRevision);
            return result;
        }

        public Task<Dictionary<string, string>> GetConfigurationValuesAsync(string projectId) =>
            sessions.ExecuteAsync(projectId, project => project.Configuration.GetValues());

        public Task<ConfigurationUpdateResult> UpdateConfigurationValuesAsync(string projectId, Dictionary<string, string> values) =>
            sessions.ExecuteAsync(projectId, async project =>
            {
                var result = await project.Configuration.UpdateValuesAsync(values);
                if (result.Success)
                {
                    project.Revision.ValuesChanged();
                    project.Renderer.Invalidate();
                }
                return result with { ProjectRevision = project.Revision.Current };
            });

        public Task<string> GetProjectConfigurationContentAsync(string projectId) =>
            sessions.ExecuteAsync(projectId, project => project.Configuration.GetContent());

        public Task<ConfigurationValidationResult> ValidateConfigurationUpdatesAsync(string projectId, string configurationContent) =>
            sessions.ExecuteAsync(projectId, project => project.Configuration.Validate(configurationContent));

        public async Task<ConfigurationUpdateResult> UpdateProjectConfigurationAsync(string projectId, string configurationContent)
        {
            using var lease = await sessions.AcquireAsync(projectId);
            var saved = await lease.Project.Configuration.SaveAsync(configurationContent);
            if (!saved.Success)
                return saved;

            var refresh = loader.Refresh(lease, processTags: true);
            if (!refresh.Success)
                lease.Project.Revision.OutOfSync = true;
            return refresh.Success ? saved with { ProjectRevision = refresh.ProjectRevision } : saved with
            {
                Success = false,
                Error = $"Configuration saved, but project reload failed: {refresh.Error}"
            };
        }

        public Task<TagContentResult> GetTagContentWithContentControlAsync(string projectId, RoboClerkContentControlTagRequest tagRequest) =>
            sessions.ExecuteAsync(projectId, project => project.Word.RenderAsync(tagRequest));

        public Task<AvailableTemplateFilesResult> GetAvailableTemplateFilesAsync(string projectId, bool includeConfiguredTemplates = false) =>
            sessions.ExecuteAsync(projectId, project => project.Templates.GetAvailableTemplateFiles(includeConfiguredTemplates));

        public Task<RefreshResult> RefreshProjectDataSourcesAsync(string projectId) =>
            sessions.ExecuteAsync(projectId, project => project.RefreshDataSources());

        public async Task<RefreshResult> RefreshProjectDocumentsAsync(string projectId, bool processTags)
        {
            using var lease = await sessions.AcquireAsync(projectId);
            return loader.Refresh(lease, processTags);
        }

        public Task<RefreshResult> RefreshDocumentAsync(string projectId, string documentId) =>
            sessions.ExecuteAsync(projectId, project => project.RefreshDocument(documentId));

        public Task<Dictionary<string, int>> GetVirtualTagStatisticsAsync(string projectId) =>
            sessions.ExecuteAsync(projectId, project => project.Word.GetVirtualTagStatistics());
    }
}
