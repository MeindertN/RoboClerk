using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

// Preserve the public filter's original global type name.
public class BasePathFilter(string basePath) : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        swaggerDoc.Servers = [new OpenApiServer { Url = basePath }];
    }
}
