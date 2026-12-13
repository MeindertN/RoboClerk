using System;
using System.IO.Abstractions.TestingHelpers;
using System.Linq;
using System.Reflection;
using NSubstitute;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using RoboClerk.AnnotatedUnitTests;
using RoboClerk.Core.Configuration;
using RoboClerk.Core.FileProviders;
using Tomlyn;
using Tomlyn.Model;

namespace RoboClerk.Tests
{
    [TestFixture]
    internal class TestUnitTestDocumentation
    {
        [UnitTestAttribute(
            Identifier = "59574755-e00d-4492-95ed-5d251aaf3020",
            Purpose = "Run both documentation plugins against the sources of the compiled NUnit suite",
            PostCondition = "Each test method has one record with a purpose and postcondition, and each annotation retains its unique GUID")]
        [Test]
        public void BothPlugins_DocumentEveryNUnitMethodExactlyOnce()
        {
            var files = new MockFileSystem();
            var root = TestingHelpers.ConvertFilePath(@"C:\repo\");
            var assembly = typeof(TestUnitTestDocumentation).Assembly;
            foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith("RoboClerk.Tests/", StringComparison.Ordinal)))
            {
                var path = files.Path.Combine(root, resource.Replace('\\', '/'));
                files.AddFileFromEmbeddedResource(path, assembly, resource);
            }

            var config = Substitute.For<IConfiguration>();
            config.ProjectRoot.Returns(root);
            config.PluginConfigDir.Returns(root);
            config.ConfigOverrideOrDefault(Arg.Any<string>(), Arg.Any<string>()).Returns(call => call.ArgAt<string>(1));

            var provider = new LocalFileSystemPlugin(files);
            using var annotations = new AnnotatedUnitTestPlugin(provider);
            using var names = new UnitTestFNPlugin(provider);
            var annotated = Discover(annotations, files, config);
            var named = Discover(names, files, config);
            var all = annotated.Concat(named).ToArray();

            // Count parameterized methods once, even when they have multiple NUnit test cases.
            var methods = assembly.DefinedTypes.SelectMany(type => type.DeclaredMethods)
                .Where(method => method.CustomAttributes.Any(attribute =>
                    typeof(ISimpleTestBuilder).IsAssignableFrom(attribute.AttributeType) ||
                    typeof(ITestBuilder).IsAssignableFrom(attribute.AttributeType)))
                .Select(method => (method.Name, Annotation: method.GetCustomAttribute<UnitTestAttribute>()))
                .ToArray();

            // A method name can occur in several fixtures. Pair it with the declared ID when available.
            Assert.That(annotated.Select(test => (test.UnitTestFunctionName, test.ItemID)),
                Is.EquivalentTo(methods.Where(method => method.Annotation != null)
                    .Select(method => (method.Name, method.Annotation.Identifier))));
            Assert.That(named.Select(test => test.UnitTestFunctionName),
                Is.EquivalentTo(methods.Where(method => method.Annotation == null).Select(method => method.Name)));

            Assert.That(all.Select(test => (test.UnitTestFileName, test.UnitTestFunctionName)), Is.Unique);
            Assert.That(annotated.Where(test => !Guid.TryParse(test.ItemID, out _)).Select(test => test.UnitTestFunctionName),
                Is.Empty, "Annotated tests must have GUID identifiers");
            Assert.That(annotated.Select(test => Guid.Parse(test.ItemID)), Is.Unique);
            Assert.That(all.Where(test => string.IsNullOrWhiteSpace(test.UnitTestPurpose) ||
                                          string.IsNullOrWhiteSpace(test.UnitTestAcceptanceCriteria))
                .Select(test => $"{test.UnitTestFileName} / {test.UnitTestFunctionName}"),
                Is.Empty, "Every documented test needs a purpose and postcondition");
        }

        private static UnitTestItem[] Discover(IDataSourcePlugin plugin, MockFileSystem files, IConfiguration config)
        {
            // Keep the shipped discovery rules, but the in-memory source tree has no Git history.
            var resource = $"{plugin.Name}.toml";
            var path = files.Path.Combine(config.PluginConfigDir, resource);
            files.AddFileFromEmbeddedResource(path, typeof(TestUnitTestDocumentation).Assembly, resource);
            var settings = TomlSerializer.Deserialize<TomlTable>(files.File.ReadAllText(path))!;
            settings["UseGit"] = false;
            files.File.WriteAllText(path, TomlSerializer.Serialize(settings));

            plugin.InitializePlugin(config);
            plugin.RefreshItems();
            return plugin.GetUnitTests().ToArray();
        }
    }
}
