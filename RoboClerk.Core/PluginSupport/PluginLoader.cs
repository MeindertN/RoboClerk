#nullable enable
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace RoboClerk
{
    public class PluginLoadContext : AssemblyLoadContext
    {
        private static readonly HashSet<string> _sharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
        {
            "RoboClerk.Core",
            "Microsoft.Extensions.DependencyInjection.Abstractions",
            "Microsoft.Extensions.DependencyInjection"
        };

        private readonly AssemblyDependencyResolver _resolver;

        public PluginLoadContext(string pluginPath)
        {
            _resolver = new AssemblyDependencyResolver(pluginPath);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name != null && _sharedAssemblies.Contains(assemblyName.Name))
            {
                // Use the already loaded version from the default context
                return null;
            }

            string? assemblyPath = _resolver.ResolveAssemblyToPath(assemblyName);
            if (assemblyPath != null)
            {
                return LoadFromAssemblyPath(assemblyPath);
            }

            return null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            string? libraryPath = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            if (libraryPath != null)
            {
                return LoadUnmanagedDllFromPath(libraryPath);
            }

            return IntPtr.Zero;
        }
    }

    public interface IPluginAssemblyLoader
    {
        IEnumerable<Assembly> LoadFromDirectory(string pluginDir);
    }

    public class PluginLoader : IPluginLoader
    {
        private readonly IFileSystem _fileSystem;
        private readonly IFileProviderPlugin _pluginFileProvider;
        private readonly IPluginAssemblyLoader _assemblyLoader;

        public PluginLoader(IFileSystem fileSystem, IFileProviderPlugin pluginFileProvider, IPluginAssemblyLoader? assemblyLoader = null)
        {
            _fileSystem = fileSystem;
            _pluginFileProvider = pluginFileProvider;
            _assemblyLoader = assemblyLoader ?? new PluginAssemblyLoader(_fileSystem);
        }

        public IServiceProvider LoadAll<TPluginInterface>(string pluginDir,
            Action<IServiceCollection>? configureGlobals = null) where TPluginInterface : class, IPlugin
        {
            var (services, _) = BuildContainer<TPluginInterface>(pluginDir, configureGlobals);
            return services.BuildServiceProvider();
        }

        public TPluginInterface? LoadByName<TPluginInterface>(string pluginDir, string typeName,
            Action<IServiceCollection>? configureGlobals = null) where TPluginInterface : class, IPlugin
        {
            var (services, match) = BuildContainer<TPluginInterface>(pluginDir, configureGlobals, typeName);
            return match == null ? null : services.BuildServiceProvider().GetService(match) as TPluginInterface;
        }

        private (IServiceCollection Services, Type? Match) BuildContainer<TPluginInterface>(string pluginDir,
            Action<IServiceCollection>? configureGlobals, string? typeName = null) where TPluginInterface : class, IPlugin
        {
            if (!_fileSystem.Directory.Exists(pluginDir))
                throw new DirectoryNotFoundException($"Plugin directory not found: {pluginDir}");

            var services = new ServiceCollection();
            configureGlobals?.Invoke(services);
            if (!services.Any(s => s.ServiceType == typeof(IFileProviderPlugin)))
            {
                services.AddSingleton(_pluginFileProvider);
            }

            using var globals = services.BuildServiceProvider();
            var files = globals.GetRequiredService<IFileProviderPlugin>();
            foreach (var assembly in _assemblyLoader.LoadFromDirectory(pluginDir))
            {
                foreach (var type in assembly.GetTypes())
                {
                    // A named lookup must not construct or register unrelated plugins.
                    if ((typeName != null && type.Name != typeName) || type.IsAbstract || !typeof(TPluginInterface).IsAssignableFrom(type))
                    {
                        continue;
                    }
                    var constructor = type.GetConstructor([typeof(IFileProviderPlugin)]);
                    if (constructor == null)
                    {
                        continue;
                    }
                    var metadata = (TPluginInterface)constructor.Invoke([files]);
                    metadata.ConfigureServices(services);
                    if (typeName != null)
                    {
                        return (services, type);
                    }
                }
            }
            return (services, null);
        }
    }

    public class PluginAssemblyLoader : IPluginAssemblyLoader
    {
        private readonly IFileSystem _fs;

        public PluginAssemblyLoader(IFileSystem fs) => _fs = fs;

        public IEnumerable<Assembly> LoadFromDirectory(string pluginDir)
        {
            var dlls = _fs.Directory.GetFiles(pluginDir, "RoboClerk.*.dll");
            foreach (var dll in dlls)
            {
                var ctx = new PluginLoadContext(dll);
                var asmName = new AssemblyName(_fs.Path.GetFileNameWithoutExtension(dll));
                Assembly? asm = null;
                try
                {
                    asm = ctx.LoadFromAssemblyName(asmName);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"Skipping plugin {dll}: {ex.Message}");
                }
                if (asm != null)
                    yield return asm;
            }
        }
    }
}
