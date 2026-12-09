using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace Liveforge.Api.Common;

/// <summary>Declares JWT bearer auth in the OpenAPI document so Scalar/clients know how to authenticate.</summary>
internal sealed class BearerSecuritySchemeTransformer : IOpenApiDocumentTransformer
{
    public const string SchemeName = "Bearer";

    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "Access token from /api/v1/auth/login, /register or /refresh.",
        };

        return Task.CompletedTask;
    }
}
