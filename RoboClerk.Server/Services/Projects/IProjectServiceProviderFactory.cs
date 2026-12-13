using RoboClerk.Server.Models;
using IConfiguration = RoboClerk.Core.Configuration.IConfiguration;

namespace RoboClerk.Server.Services.Projects
{
    public interface IProjectServiceProviderFactory
    {
        /// <summary>
        /// Initializes SharePoint access before configuration is available.
        /// The session owns the returned plugin across all refreshes.
        /// </summary>
        IFileProviderPlugin? CreateSharePointFileProvider(LoadProjectRequest request);

        /// <summary>
        /// Builds services for one configuration version. The caller disposes them when that version
        /// is discarded or replaced. The supplied file provider remains owned by the session.
        /// </summary>
        IServiceProvider Create(IFileProviderPlugin fileProvider, IConfiguration configuration, string projectPath);
    }
}
