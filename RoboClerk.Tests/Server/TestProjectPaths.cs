using NUnit.Framework;
using RoboClerk.Server.Services.Projects;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    public class TestProjectPaths
    {
        [UnitTestAttribute(
            Identifier = "C4D986A8-D544-4BE8-953D-9F0E8908FFC9",
            Purpose = "NormalizePath returns empty string for null input",
            PostCondition = "Empty string is returned")]
        [Test]
        public void NormalizePath_NullInput_ReturnsEmpty()
        {
            Assert.That(ProjectPaths.NormalizePath(null), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "65214E21-3EC6-4920-B0B5-310BA016E0D1",
            Purpose = "NormalizePath returns empty string for empty input",
            PostCondition = "Empty string is returned")]
        [Test]
        public void NormalizePath_EmptyInput_ReturnsEmpty()
        {
            Assert.That(ProjectPaths.NormalizePath(""), Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "0C01B58A-F6E0-4FE3-86C0-E3DD519CEF07",
            Purpose = "NormalizePath converts backslashes to forward slashes",
            PostCondition = "All backslashes are converted")]
        [Test]
        public void NormalizePath_Backslashes_ConvertedToForwardSlashes()
        {
            Assert.That(ProjectPaths.NormalizePath(@"path\to\file"), Is.EqualTo("path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "76C8CDE7-1A2A-4AFF-989F-9CE7982849C7",
            Purpose = "NormalizePath removes duplicate slashes",
            PostCondition = "Duplicate slashes are removed")]
        [Test]
        public void NormalizePath_DuplicateSlashes_Removed()
        {
            Assert.That(ProjectPaths.NormalizePath("path//to///file"), Is.EqualTo("path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "1D42175D-4C0F-4E67-B23D-8F02F896B5D9",
            Purpose = "NormalizePath trims trailing slashes",
            PostCondition = "Trailing slashes are removed")]
        [Test]
        public void NormalizePath_TrailingSlashes_Trimmed()
        {
            Assert.That(ProjectPaths.NormalizePath("path/to/dir/"), Is.EqualTo("path/to/dir"));
        }

        [UnitTestAttribute(
            Identifier = "04FDE03F-D664-4E98-8586-42A06A118B04",
            Purpose = "NormalizePath preserves sp:// protocol prefix",
            PostCondition = "Protocol prefix is preserved with exactly two slashes")]
        [Test]
        public void NormalizePath_SpProtocol_PreservedCorrectly()
        {
            Assert.That(ProjectPaths.NormalizePath("sp://path/to/file"), Is.EqualTo("sp://path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "189CF812-0A23-4F51-A79A-2219FAB768EB",
            Purpose = "NormalizePath normalizes sp:/// to sp://",
            PostCondition = "Triple slashes in protocol are normalized to double")]
        [Test]
        public void NormalizePath_SpProtocolTripleSlash_NormalizedToDouble()
        {
            Assert.That(ProjectPaths.NormalizePath("sp:///path/to/file"), Is.EqualTo("sp://path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "FFBF13C6-D4F9-4D3D-8109-2C38C1A61A11",
            Purpose = "NormalizePath handles mixed backslashes and protocol",
            PostCondition = "Path is fully normalized")]
        [Test]
        public void NormalizePath_MixedBackslashesWithProtocol_Normalized()
        {
            Assert.That(ProjectPaths.NormalizePath(@"sp://path\to\file"), Is.EqualTo("sp://path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "38C73FDF-783E-4258-9938-C24FE51B06EA",
            Purpose = "NormalizePath handles https:// protocol",
            PostCondition = "HTTPS protocol is preserved")]
        [Test]
        public void NormalizePath_HttpsProtocol_PreservedCorrectly()
        {
            Assert.That(ProjectPaths.NormalizePath("https://sharepoint.com/path/to/file"), Is.EqualTo("https://sharepoint.com/path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "9B3B97B6-CA17-4C77-9D6C-768A04BAC4E8",
            Purpose = "NormalizePath removes duplicate slashes after protocol",
            PostCondition = "Duplicate slashes in path portion are removed")]
        [Test]
        public void NormalizePath_DuplicateSlashesAfterProtocol_Removed()
        {
            Assert.That(ProjectPaths.NormalizePath("sp://path//to///file"), Is.EqualTo("sp://path/to/file"));
        }

        [UnitTestAttribute(
            Identifier = "A15655AD-B838-427A-BD1C-471FBE504F60",
            Purpose = "NormalizePath trims trailing slashes after protocol path",
            PostCondition = "Trailing slashes after protocol are removed")]
        [Test]
        public void NormalizePath_TrailingSlashesWithProtocol_Trimmed()
        {
            Assert.That(ProjectPaths.NormalizePath("sp://path/to/dir/"), Is.EqualTo("sp://path/to/dir"));
        }

        [UnitTestAttribute(
            Identifier = "CF10AD00-0F32-442D-8D64-B181C8D94142",
            Purpose = "GenerateProjectIdentifier creates deterministic ID",
            PostCondition = "Same inputs produce same ID")]
        [Test]
        public void GenerateProjectIdentifier_SameInputs_SameOutput()
        {
            const string driveId = "drive123";
            const string configPath = "project/RoboClerkConfig/projectConfig.toml";

            var id1 = ProjectPaths.GenerateProjectIdentifier(driveId, configPath);
            var id2 = ProjectPaths.GenerateProjectIdentifier(driveId, configPath);

            Assert.That(id1, Is.EqualTo(id2));
        }

        [UnitTestAttribute(
            Identifier = "8E6FFBA9-2485-4863-975F-C34F79223A8F",
            Purpose = "GenerateProjectIdentifier creates different IDs for different drives",
            PostCondition = "Different drive IDs produce different project IDs")]
        [Test]
        public void GenerateProjectIdentifier_DifferentDrives_DifferentOutput()
        {
            const string configPath = "project/RoboClerkConfig/projectConfig.toml";

            var id1 = ProjectPaths.GenerateProjectIdentifier("drive123", configPath);
            var id2 = ProjectPaths.GenerateProjectIdentifier("drive456", configPath);

            Assert.That(id1, Is.Not.EqualTo(id2));
        }

        [UnitTestAttribute(
            Identifier = "9FF3EF35-2E02-45EB-A19A-D602F2B0AFAB",
            Purpose = "GenerateProjectIdentifier creates different IDs for different paths",
            PostCondition = "Different paths produce different project IDs")]
        [Test]
        public void GenerateProjectIdentifier_DifferentPaths_DifferentOutput()
        {
            const string driveId = "drive123";

            var id1 = ProjectPaths.GenerateProjectIdentifier(driveId, "project1/config.toml");
            var id2 = ProjectPaths.GenerateProjectIdentifier(driveId, "project2/config.toml");

            Assert.That(id1, Is.Not.EqualTo(id2));
        }

        [UnitTestAttribute(
            Identifier = "034D4689-28E7-4B8D-A4E1-561852A06EAF",
            Purpose = "GenerateProjectIdentifier starts with sp- prefix",
            PostCondition = "ID starts with sp- prefix")]
        [Test]
        public void GenerateProjectIdentifier_StartsWithSpPrefix()
        {
            const string driveId = "drive123";
            const string configPath = "project/config.toml";

            var id = ProjectPaths.GenerateProjectIdentifier(driveId, configPath);

            Assert.That(id, Does.StartWith("sp-"));
        }

        [UnitTestAttribute(
            Identifier = "7015C6BA-087F-4488-9103-34ED611EF641",
            Purpose = "GenerateProjectIdentifier normalizes path slashes",
            PostCondition = "Backslashes and forward slashes produce same ID")]
        [Test]
        public void GenerateProjectIdentifier_PathSlashNormalization()
        {
            const string driveId = "drive123";

            var id1 = ProjectPaths.GenerateProjectIdentifier(driveId, "project/config.toml");
            var id2 = ProjectPaths.GenerateProjectIdentifier(driveId, @"project\config.toml");

            Assert.That(id1, Is.EqualTo(id2));
        }

        [UnitTestAttribute(
            Identifier = "8633777B-0BDD-4D1A-A8C3-7DC6B07458D4",
            Purpose = "GenerateProjectIdentifier trims leading slashes",
            PostCondition = "Leading slashes don't affect ID")]
        [Test]
        public void GenerateProjectIdentifier_LeadingSlashTrimmed()
        {
            const string driveId = "drive123";

            var id1 = ProjectPaths.GenerateProjectIdentifier(driveId, "project/config.toml");
            var id2 = ProjectPaths.GenerateProjectIdentifier(driveId, "/project/config.toml");

            Assert.That(id1, Is.EqualTo(id2));
        }

        [UnitTestAttribute(
            Identifier = "31cfc1e9-6639-47fb-a01e-16b48f142dc5",
            Purpose = "Keep the existing project identifier when a SharePoint project path ends with a slash",
            PostCondition = "The identifier matches the established hash including the repeated path separator")]
        [Test]
        public void GenerateProjectIdentifier_TrailingProjectSlash_PreservesExistingIdentifier()
        {
            var configPath = ProjectPaths.GetInitialConfigurationPath("sp://testsite/project/");

            var id = ProjectPaths.GenerateProjectIdentifier("drive123", configPath);

            Assert.That(id, Is.EqualTo("sp-e76f3406fc802407"));
        }

        [UnitTestAttribute(
            Identifier = "97334E4F-CA6B-4EE0-9823-DA11FE3AA33D",
            Purpose = "IsSharePointPath returns true for sp:// paths",
            PostCondition = "True is returned for sp:// prefix")]
        [Test]
        public void IsSharePointPath_SpPrefix_ReturnsTrue()
        {
            Assert.That(ProjectPaths.IsSharePointPath("sp://project/path"), Is.True);
        }

        [UnitTestAttribute(
            Identifier = "7E1E2F17-F54D-4992-8F8F-E06DA52E497A",
            Purpose = "IsSharePointPath returns true for SP:// (uppercase)",
            PostCondition = "Case-insensitive matching")]
        [Test]
        public void IsSharePointPath_UppercasePrefix_ReturnsTrue()
        {
            Assert.That(ProjectPaths.IsSharePointPath("SP://project/path"), Is.True);
        }

        [UnitTestAttribute(
            Identifier = "D475EB76-7E11-42DC-A33A-9BD271C71E8E",
            Purpose = "IsSharePointPath returns false for local paths",
            PostCondition = "False is returned for local paths")]
        [Test]
        public void IsSharePointPath_LocalPath_ReturnsFalse()
        {
            Assert.That(ProjectPaths.IsSharePointPath(TestingHelpers.ConvertFilePath(@"C:\local\path")), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "6D275436-3CE0-4463-BD83-D96ED7B0F9CF",
            Purpose = "IsSharePointPath returns false for null path",
            PostCondition = "False is returned for null")]
        [Test]
        public void IsSharePointPath_NullPath_ReturnsFalse()
        {
            Assert.That(ProjectPaths.IsSharePointPath(null), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "AA7C91D9-34E1-438C-8592-EFF3C4222676",
            Purpose = "IsSharePointPath returns false for empty path",
            PostCondition = "False is returned for empty string")]
        [Test]
        public void IsSharePointPath_EmptyPath_ReturnsFalse()
        {
            Assert.That(ProjectPaths.IsSharePointPath(""), Is.False);
        }

        [UnitTestAttribute(
            Identifier = "615F2ACA-FBEC-423D-B2A2-D4532758C9AA",
            Purpose = "IsSharePointPath returns false for https:// paths",
            PostCondition = "False is returned for https:// paths")]
        [Test]
        public void IsSharePointPath_HttpsPath_ReturnsFalse()
        {
            Assert.That(ProjectPaths.IsSharePointPath("https://sharepoint.com/path"), Is.False);
        }
    }
}
