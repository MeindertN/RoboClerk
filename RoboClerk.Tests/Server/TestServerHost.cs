using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using NUnit.Framework;
using RoboClerk.Server.Configuration;
using RoboClerk.Server.Hosting;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace RoboClerk.Tests.Server
{
    [TestFixture]
    internal class TestServerHost : ServerStartupTestBase
    {
        [UnitTestAttribute(
            Identifier = "842b8f13-95cd-4d65-ae28-5f5678388404",
            Purpose = "Start and stop the configured web host with an in-memory substitute for Kestrel",
            PostCondition = "The host logs startup, shutdown and completion once each in lifecycle order")]
        [Test]
        public async Task ServerLifetime_LogsStartupAndShutdownInOrder()
        {
            var logger = Substitute.For<NLog.ILogger>();
            var host = new ServerHost(new ServerConfiguration(), logger);
            var builder = host.CreateBuilder();
            var server = Substitute.For<IServer>();
            var features = new FeatureCollection();
            features.Set<IServerAddressesFeature>(new ServerAddressesFeature());
            server.Features.Returns(features);
            builder.Services.AddSingleton(server);

            await using var app = builder.Build();
            host.Configure(app);
            logger.DidNotReceive().Info("RoboClerk Server has started successfully");

            await app.StartAsync();
            try
            {
                logger.Received(1).Info("RoboClerk Server has started successfully");
                logger.DidNotReceive().Info("RoboClerk Server is shutting down...");
                logger.DidNotReceive().Info("RoboClerk Server has stopped");
            }
            finally
            {
                await app.StopAsync();
            }

            Received.InOrder(() =>
            {
                logger.Info("RoboClerk Server has started successfully");
                logger.Info("RoboClerk Server is shutting down...");
                logger.Info("RoboClerk Server has stopped");
            });
        }

        [UnitTestAttribute(
            Identifier = "3cc0621c-f582-4fa4-b5a5-354022c97832",
            Purpose = "Apply the configured environment, listening addresses and API limits to the web host",
            PostCondition = "The host exposes both configured URLs and Kestrel enforces the specified size and timeout settings")]
        [Test]
        public void BuildServer_AppliesHostAndKestrelSettings()
        {
            var app = BuildServer("""
                [Server]
                Environment = "Staging"
                HostAddress = "api.example.test"
                HttpPort = 8080
                HttpsPort = 8443
                UseHttpsRedirection = true
                [API]
                MaxRequestBodySize = 1048576
                RequestTimeoutSeconds = 25
                """);

            var limits = app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;
            Assert.That(app.Environment.EnvironmentName, Is.EqualTo("Staging"));
            Assert.That(app.Urls, Is.EquivalentTo(new[] { "http://api.example.test:8080", "https://api.example.test:8443" }));
            Assert.That(limits.MaxRequestBodySize, Is.EqualTo(1048576));
            Assert.That(limits.RequestHeadersTimeout, Is.EqualTo(TimeSpan.FromSeconds(25)));
        }

        [UnitTestAttribute(
            Identifier = "97d4f523-4892-43e6-912b-3736bc8ac33e",
            Purpose = "Build the web host with HTTPS redirection disabled",
            PostCondition = "The host advertises only its HTTP address")]
        [Test]
        public void BuildServer_HttpsDisabled_ExposesOnlyHttp()
        {
            var app = BuildServer("""
                [Server]
                UseHttpsRedirection = false
                HttpPort = 8081
                """);

            Assert.That(app.Urls, Is.EqualTo(new[] { "http://localhost:8081" }));
        }

        [UnitTestAttribute(
            Identifier = "890d09e5-24d4-4480-9483-fb0a3222d829",
            Purpose = "Send an HTTP request through the server with HTTPS redirection enabled",
            PostCondition = "The redirect preserves the request path and targets the configured HTTPS port")]
        [Test]
        public async Task HttpsEnabled_RedirectsHttpToConfiguredPort()
        {
            var app = BuildServer("""
                [Server]
                HttpsPort = 8443
                UseHttpsRedirection = true
                """);
            var response = await SendRequest(app, "/Health/live", scheme: "http");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status307TemporaryRedirect));
            Assert.That(response.Headers.Location.ToString(), Is.EqualTo("https://localhost:8443/Health/live"));
        }

        [UnitTestAttribute(
            Identifier = "3dd5d612-f252-4adb-a115-9e8578090d48",
            Purpose = "Set the ASP.NET Core HTTPS redirect port independently of the server listening port",
            PostCondition = "The redirect uses the environment port while the HTTPS listener keeps the TOML port")]
        [Test]
        public async Task HttpsPortEnvironmentOverride_ChangesOnlyTheRedirect()
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_HTTPS_PORT", "9443");
            var app = BuildServer("[Server]\nHttpsPort = 8443");

            var response = await SendRequest(app, "/Health/live", scheme: "http");

            Assert.That(app.Urls, Does.Contain("https://localhost:8443"));
            Assert.That(response.Headers.Location.ToString(), Is.EqualTo("https://localhost:9443/Health/live"));
        }

        [UnitTestAttribute(
            Identifier = "2c963cea-58d6-4718-b08a-0d254ef850f3",
            Purpose = "Check that startup maps controllers for both server health and the Word add-in",
            PostCondition = "The liveness and project load routes are available")]
        [Test]
        public void BuildServer_MapsHealthAndWordAddInControllers()
        {
            var app = BuildServer("");
            var routes = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints)
                .OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText).ToArray();

            Assert.That(routes, Does.Contain("Health/live"));
            Assert.That(routes, Does.Contain("api/word-addin/project/load"));
        }

        [UnitTestAttribute(
            Identifier = "dc546701-b954-44c9-ae08-06dddc719b06",
            Purpose = "Send a Word add-in preflight request through the default CORS middleware",
            PostCondition = "The wildcard policy accepts the requested origin, method and header without allowing credentials")]
        [Test]
        public async Task Cors_Defaults_AllowAnyOriginMethodAndHeader()
        {
            var app = BuildServer("");
            var response = await SendRequest(app, "/api/word-addin/project/load", "https://word.example.test");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status204NoContent));
            Assert.That(response.Headers.AccessControlAllowOrigin.ToString(), Is.EqualTo("*"));
            Assert.That(response.Headers.AccessControlAllowMethods.ToString(), Is.EqualTo("POST"));
            Assert.That(response.Headers.AccessControlAllowHeaders.ToString(), Is.EqualTo("X-Project"));
            Assert.That(response.Headers.AccessControlAllowCredentials, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "e85c09b8-38ac-4dd8-b522-d45a9b6fe587",
            Purpose = "Send a Word add-in preflight request over HTTP with HTTPS redirection and CORS enabled",
            PostCondition = "The server redirects to HTTPS before granting cross-origin permission")]
        [Test]
        public async Task HttpPreflight_RedirectsBeforeCors()
        {
            var app = BuildServer("[Server]\nHttpsPort = 8443");

            var response = await SendRequest(app, "/api/word-addin/project/load", "https://word.example.test", scheme: "http");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status307TemporaryRedirect));
            Assert.That(response.Headers.Location.ToString(), Is.EqualTo("https://localhost:8443/api/word-addin/project/load"));
            Assert.That(response.Headers.AccessControlAllowOrigin, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "55ceded2-e454-471b-af0f-8bd1b5c9a1a8",
            Purpose = "Apply comma-separated CORS lists and credentials to Word add-in preflight requests",
            PostCondition = "The second origin is accepted and the allowed methods and headers are trimmed")]
        [Test]
        public async Task Cors_ExplicitLists_AllowCredentialsForConfiguredOrigins()
        {
            var app = BuildServer("""
                [CORS]
                AllowedOrigins = "https://one.example.test, https://word.example.test"
                AllowedMethods = "GET, POST"
                AllowedHeaders = "Content-Type, X-Project"
                AllowCredentials = true
                """);
            var response = await SendRequest(app, "/api/word-addin/project/load", "https://word.example.test");

            Assert.That(response.Headers.AccessControlAllowOrigin.ToString(), Is.EqualTo("https://word.example.test"));
            Assert.That(response.Headers.AccessControlAllowMethods.ToString(), Is.EqualTo("GET,POST"));
            Assert.That(response.Headers.AccessControlAllowHeaders.ToString(), Is.EqualTo("Content-Type,X-Project"));
            Assert.That(response.Headers.AccessControlAllowCredentials.ToString(), Is.EqualTo("true"));
        }

        [UnitTestAttribute(
            Identifier = "796a2411-39d9-4410-835c-cfe2d4f1b042",
            Purpose = "Send a preflight request from an origin outside the Word add-in allowlist",
            PostCondition = "The response grants neither cross-origin access nor credential permission")]
        [Test]
        public async Task Cors_UnlistedOrigin_ReceivesNoPermission()
        {
            var app = BuildServer("""
                [CORS]
                AllowedOrigins = "https://word.example.test"
                AllowCredentials = true
                """);

            var response = await SendRequest(app, "/api/word-addin/project/load", "https://other.example.test");

            Assert.That(response.Headers.AccessControlAllowOrigin, Is.Empty);
            Assert.That(response.Headers.AccessControlAllowCredentials, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "015c4ada-13b4-4f70-a917-6c082729b4bf",
            Purpose = "Disable CORS for the Word add-in",
            PostCondition = "A preflight request receives no cross-origin permission")]
        [Test]
        public async Task Cors_Disabled_OmitsPreflightPermission()
        {
            var app = BuildServer("""
                [CORS]
                EnableCORS = false
                """);
            var response = await SendRequest(app, "/api/word-addin/project/load", "https://word.example.test");

            Assert.That(response.Headers.AccessControlAllowOrigin, Is.Empty);
        }

        [UnitTestAttribute(
            Identifier = "f77dba77-f168-4d48-9119-1ec50b0ba79f",
            Purpose = "Serve the Swagger UI under the configured route prefix during development",
            PostCondition = "The UI responds and refers to the versioned server API document")]
        [Test]
        public async Task Swagger_Development_UsesConfiguredUiPrefix()
        {
            var app = BuildServer("""
                [API]
                SwaggerRoutePrefix = "docs"
                """);
            var response = await SendRequest(app, "/docs/index.js");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(response.Body, Does.Contain("/swagger/v1/swagger.json"));
        }

        [UnitTestAttribute(
            Identifier = "7b6b6f7a-eeb7-41de-817f-38c6b6991cea",
            Purpose = "Request the development Swagger document over HTTP with HTTPS redirection enabled",
            PostCondition = "Swagger serves the document before redirection and advertises the original Word add-in route")]
        [Test]
        public async Task Swagger_Development_ServesDocumentBeforeHttpsRedirection()
        {
            var app = BuildServer("");

            var response = await SendRequest(app, "/swagger/v1/swagger.json", scheme: "http");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status200OK));
            using var document = JsonDocument.Parse(response.Body);
            Assert.That(document.RootElement.GetProperty("paths").TryGetProperty("/api/word-addin/project/load", out _), Is.True);
        }

        [UnitTestAttribute(
            Identifier = "c65865b0-b139-4e58-b667-043c9f1ee0fc",
            Purpose = "Check production startup without explicit Swagger permission",
            PostCondition = "The Swagger document is unavailable")]
        [Test]
        public async Task Swagger_Production_IsDisabledByDefault()
        {
            var app = BuildServer("""
                [Server]
                Environment = "Production"
                """);
            var response = await SendRequest(app, "/swagger/v1/swagger.json");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        [UnitTestAttribute(
            Identifier = "076d5658-a6be-4214-b717-f940e295c61b",
            Purpose = "Enable Swagger in production behind a configured base path",
            PostCondition = "The API document advertises the configured server URL")]
        [Test]
        public async Task Swagger_ProductionEnabled_AdvertisesBasePath()
        {
            var app = BuildServer("""
                [Server]
                Environment = "Production"
                [API]
                EnableSwaggerInProduction = true
                BasePath = "/roboclerk"
                """);
            var response = await SendRequest(app, "/swagger/v1/swagger.json");

            Assert.That(response.Status, Is.EqualTo(StatusCodes.Status200OK));
            using var document = JsonDocument.Parse(response.Body);
            Assert.That(document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString(), Is.EqualTo("/roboclerk"));
        }

        // Exercise the middleware directly without starting Kestrel or binding a port.
        private static async Task<(int Status, IHeaderDictionary Headers, string Body)> SendRequest(
            WebApplication app, string path, string preflightOrigin = null, string scheme = "https")
        {
            using var scope = app.Services.CreateScope();
            using var body = new MemoryStream();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            context.Request.Scheme = scheme;
            context.Request.Host = new HostString("localhost");
            context.Request.Path = path;
            context.Request.Method = HttpMethods.Get;
            if (preflightOrigin != null)
            {
                context.Request.Method = HttpMethods.Options;
                context.Request.Headers.Origin = preflightOrigin;
                context.Request.Headers.AccessControlRequestMethod = "POST";
                context.Request.Headers.AccessControlRequestHeaders = "X-Project";
            }

            context.Response.Body = body;
            await ((IApplicationBuilder)app).Build()(context);
            return (context.Response.StatusCode, context.Response.Headers, Encoding.UTF8.GetString(body.ToArray()));
        }
    }
}
