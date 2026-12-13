using RoboClerk.ContentCreators;
using RoboClerk.Server.Models;
using RoboClerk.Server.Services.Projects;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services
{
    public class ProjectManager(IConfiguration baseConfiguration, IProjectServiceProviderFactory providerFactory)
        : IProjectManager, IDisposable
    {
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

        public Task<Dictionary<string, string>> GetConfigurationValuesAsync(string projectId) =>
            sessions.ExecuteAsync(projectId, project => project.Configuration.GetValues());

        public Task<ConfigurationUpdateResult> UpdateConfigurationValuesAsync(string projectId, Dictionary<string, string> values) =>
            sessions.ExecuteAsync(projectId, project => project.Configuration.UpdateValuesAsync(values));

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
            return refresh.Success ? saved : saved with
            {
                Success = false,
                Error = $"Configuration saved, but project reload failed: {refresh.Error}"
            };
        }

        public Task<TagContentResult> GetTagContentWithContentControlAsync(string projectId, RoboClerkContentControlTagRequest tagRequest) =>
            sessions.ExecuteAsync(projectId, project => project.Word.Render(tagRequest));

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
