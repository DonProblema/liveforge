var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres")
    .WithDataVolume()
    .WithLifetime(ContainerLifetime.Persistent);

var database = postgres.AddDatabase("liveforge");

var redis = builder.AddRedis("redis")
    .WithLifetime(ContainerLifetime.Persistent);

builder.AddDotnetProject("api", "../Liveforge.Api/Liveforge.Api.csproj")
    .WithReference(database)
    .WithReference(redis)
    .WaitFor(database)
    .WaitFor(redis)
    .WithExternalHttpEndpoints();

builder.Build().Run();
