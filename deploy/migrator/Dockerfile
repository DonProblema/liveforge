# Image for the database migrations job (see docs/deployment.md). It holds only the self-contained EF Core
# migrations bundle, built beforehand into this folder:
#   dotnet ef migrations bundle --project src/Liveforge.Infrastructure --startup-project src/Liveforge.Infrastructure \
#     --self-contained -r linux-x64 -o deploy/migrator/efbundle
# The bundle reads the connection string from ConnectionStrings__liveforge, like the API.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled

# The chiseled base has no ICU; the bundle needs no culture data.
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true

WORKDIR /app
COPY --chmod=755 efbundle .
USER $APP_UID
ENTRYPOINT ["/app/efbundle"]
