using System.Text.Json.Serialization;
using Liveforge.Api.Authentication;
using Liveforge.Api.Common;
using Liveforge.Api.Endpoints;
using Liveforge.Api.Realtime;
using Liveforge.Application;
using Liveforge.Infrastructure;
using Liveforge.Infrastructure.Persistence;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddInfrastructure();
builder.Services.AddApplication();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services.AddLiveforgeForwardedHeaders();
builder.Services.AddLiveforgeCors(builder.Configuration);
builder.Services.AddJwtAuthentication();
builder.Services.AddLiveforgeRateLimiting();
builder.Services.AddPlayerRateLimiting();
builder.Services.AddOutputCache();
builder.Services.AddLiveforgeRealtime(builder.Configuration);
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

var app = builder.Build();

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    await app.Services.MigrateDatabaseAsync();
}

app.UseLiveforgeForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseLiveforgeCors();

app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseOutputCache();

app.MapOpenApi();
app.MapScalarApiReference(options => options
    .WithTitle("Liveforge API")
    .AddPreferredSecuritySchemes(BearerSecuritySchemeTransformer.SchemeName));

app.MapDefaultEndpoints();
app.MapJwksEndpoint();
app.MapAuthEndpoints();
app.MapPlayerEndpoints();
app.MapLeaderboardEndpoints();
app.MapMatchEndpoints();
app.MapMatchmakingEndpoints();
app.MapEconomyEndpoints();
app.MapRewardEndpoints();
app.MapPresenceEndpoints();
app.MapLiveforgeHubs();

await app.RunAsync();

/// <summary>Entry point marker so integration tests can use <c>WebApplicationFactory&lt;Program&gt;</c>.</summary>
public partial class Program;
