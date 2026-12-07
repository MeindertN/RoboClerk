# Working on RoboClerk

For changes anywhere in this repository, read and follow the [Copilot instructions](.github/copilot-instructions.md). They define the project's coding standards, plugin conventions, and test requirements.

## Project layout

- `RoboClerk/` contains the CLI and document templates. `RoboClerk.Core/` contains the content creators, item templates, traceability logic, and plugin contracts shared by the CLI and server.
- `RoboClerk.Server/` exposes the API used by the Word add-in. Individual plugins live in their own `RoboClerk.*` projects with their TOML settings under `Configuration/`.
- `RoboClerk.Tests/` contains the NUnit suite. `Demo/DataSourceData.json` provides sample data for checking generated documents.

## Implementation conventions

- Use constructor injection for dependencies and `IPluginLoader` for plugin loading. Use `System.IO.Abstractions.IFileSystem` for local file operations and support Windows and Linux paths.
- Follow the relevant plugin base class when implementing `InitializePlugin`. Parse plugin settings with Tomlyn, support command-line overrides, and use NLog for initialization and errors.

## Tests and traceability

RoboClerk uses test annotations to generate documentation. Each NUnit unit test must have `[Test]` and `[UnitTestAttribute]` with a unique `Identifier`, a `Purpose` describing the behavior under test, and a `PostCondition` stating the expected result.

Preserve the identifier when renaming or revising an existing test. For a new test, generate its GUID with PowerShell `New-Guid` and put the resulting value in the attribute. Use NSubstitute for collaborators, `MockFileSystem` for filesystem tests, and `TestingHelpers.ConvertFilePath(...)` for Windows-style paths in cross-platform test fixtures.

## Build and test

Run these commands from the repository root with the .NET 11 SDK. Building the solution stages the plugin assemblies, templates, and configuration files.

```sh
dotnet restore RoboClerk.sln
dotnet build RoboClerk.sln --configuration Release --no-restore
dotnet test RoboClerk.Tests/RoboClerk.Tests.csproj --configuration Release --no-build
```

To run a single fixture after building, append a filter such as `--filter FullyQualifiedName~TestRoboClerkDocxTag` to the test command.
