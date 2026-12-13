using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Reflection;

namespace RoboClerk.ContentCreators
{
    /// <summary>Registers the built-in creators used by the CLI and each server project.</summary>
    public static class ContentCreatorRegistration
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        // Registration and name-based lookup must agree, including for internal creators.
        internal static IReadOnlyList<Type> CreatorTypes { get; } = DiscoverCreators();

        public static IServiceCollection AddContentCreators(this IServiceCollection services)
        {
            ArgumentNullException.ThrowIfNull(services);

            services.TryAddSingleton<IContentCreatorFactory, ContentCreatorFactory>();
            services.TryAddTransient<IWebResources, WebResources>();
            foreach (var type in CreatorTypes)
                services.TryAddTransient(type);

            return services;
        }

        private static Type[] DiscoverCreators()
        {
            var assembly = typeof(IContentCreator).Assembly;
            IEnumerable<Type> types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                logger.Warn(ex, "Some content creators could not be loaded from {Assembly}", assembly.FullName);
                types = ex.Types.OfType<Type>();
            }

            var creators = types.Where(type => type.IsClass && !type.IsAbstract && !type.IsGenericType &&
                                               typeof(IContentCreator).IsAssignableFrom(type)).ToArray();
            logger.Debug("Discovered {Count} content creator types", creators.Length);
            return creators;
        }
    }
}
