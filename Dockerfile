# Build Stage
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

# Restore layer: only the files that decide package versions, so it stays cached
# until a .csproj or the central package/props files change.
COPY Directory.Build.props Directory.Packages.props nuget.config ./
COPY src/Domain/Domain.csproj src/Domain/
COPY src/Application/Application.csproj src/Application/
COPY src/Infrastructure/Infrastructure.csproj src/Infrastructure/
COPY src/Adapters/Facebook/Adapters.Facebook.csproj src/Adapters/Facebook/
COPY src/Adapters/Strava/Adapters.Strava.csproj src/Adapters/Strava/
COPY src/Api/Api.csproj src/Api/
RUN dotnet restore "src/Api/Api.csproj"

COPY src/ src/
RUN dotnet publish "src/Api/Api.csproj" -c Release -o /app/publish --no-restore

# Runtime Stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app
EXPOSE 8080

# Production defaults. Override via orchestration env vars (K8s, ECS, docker-compose).
ENV ASPNETCORE_ENVIRONMENT="Production"
ENV ConnectionStrings__PlanthorDbContext=""
ENV MediatR__LicenseKey=""
ENV Authentication__Keycloak__Authority=""
ENV Authentication__Keycloak__Audience="planthor-backend"
ENV Authentication__Keycloak__RequireHttpsMetadata="true"

COPY --from=build /app/publish .
HEALTHCHECK CMD wget -qO- http://localhost:8080/v1/healthz || exit 1
ENTRYPOINT ["dotnet", "Api.dll"]
