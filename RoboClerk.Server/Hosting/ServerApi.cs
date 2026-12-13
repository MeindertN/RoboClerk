using Microsoft.AspNetCore.Cors.Infrastructure;
using RoboClerk.Server.Configuration;

namespace RoboClerk.Server.Hosting
{
    internal static class ServerApi
    {
        private const string WordAddInPolicy = "WordAddInPolicy";

        internal static void AddServerApi(this IServiceCollection services, ServerConfiguration configuration)
        {
            services.AddControllers();
            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new() { Title = "RoboClerk Server API", Version = "v1" });
                if (!string.IsNullOrEmpty(configuration.API.BasePath))
                    options.DocumentFilter<BasePathFilter>(configuration.API.BasePath);
            });

            if (configuration.CORS.EnableCORS)
                services.AddCors(options => options.AddPolicy(WordAddInPolicy, CreateCorsPolicy(configuration.CORS)));
        }

        internal static void UseServerApi(this WebApplication app, ServerConfiguration configuration)
        {
            if (app.Environment.IsDevelopment() || configuration.API.EnableSwaggerInProduction)
            {
                app.UseSwagger();
                app.UseSwaggerUI(options =>
                {
                    options.SwaggerEndpoint("/swagger/v1/swagger.json", "RoboClerk Server API V1");
                    options.RoutePrefix = configuration.API.SwaggerRoutePrefix;
                });
            }

            if (configuration.Server.UseHttpsRedirection)
                app.UseHttpsRedirection();

            if (configuration.CORS.EnableCORS)
                app.UseCors(WordAddInPolicy);

            app.UseAuthorization();
            app.MapControllers();
        }

        private static CorsPolicy CreateCorsPolicy(CorsSettings settings)
        {
            var policy = new CorsPolicyBuilder();
            if (settings.AllowedOrigins == "*")
                policy.AllowAnyOrigin();
            else
                policy.WithOrigins(SplitList(settings.AllowedOrigins));

            if (settings.AllowedMethods == "*")
                policy.AllowAnyMethod();
            else
                policy.WithMethods(SplitList(settings.AllowedMethods));

            if (settings.AllowedHeaders == "*")
                policy.AllowAnyHeader();
            else
                policy.WithHeaders(SplitList(settings.AllowedHeaders));

            if (settings.AllowCredentials)
                policy.AllowCredentials();

            return policy.Build();
        }

        private static string[] SplitList(string values) =>
            values.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(value => value.Trim()).ToArray();
    }
}
