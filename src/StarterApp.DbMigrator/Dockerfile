# Build stage
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff AS build
WORKDIR /src

COPY ["Directory.Build.props", "Directory.Build.props"]
COPY ["Directory.Packages.props", "Directory.Packages.props"]
COPY [".editorconfig", ".editorconfig"]
COPY ["BannedSymbols.txt", "BannedSymbols.txt"]
COPY ["NuGet.config", "NuGet.config"]
COPY ["src/StarterApp.DbMigrator/StarterApp.DbMigrator.csproj", "src/StarterApp.DbMigrator/"]
COPY ["src/StarterApp.DbMigrator/packages.lock.json", "src/StarterApp.DbMigrator/"]

# --locked-mode: fail the build if the resolved graph diverges from packages.lock.json,
# matching CI, so the image ships exactly the audited dependency closure. Required here
# because the RestoreLockedMode MSBuild prop is gated on $(CI), unset inside docker build.
RUN dotnet restore "src/StarterApp.DbMigrator/StarterApp.DbMigrator.csproj" --locked-mode

COPY src/ src/

# Style analysis is skipped here for the same reason as the Api and Functions Dockerfiles: a
# CRLF working tree fails IDE0055 inside the image build, and the CI build already enforces it.
WORKDIR "/src/src/StarterApp.DbMigrator"
RUN dotnet publish "StarterApp.DbMigrator.csproj" -c Release -o /app/publish /p:UseAppHost=false -p:EnforceCodeStyleInBuild=false

# Runtime stage: console app, so the plain runtime (not aspnet), chiseled (no shell, no apt).
FROM mcr.microsoft.com/dotnet/runtime:10.0-noble-chiseled@sha256:fa972c172fff0a168b3b67282981acfc2e3470e72d9bd6690695810d2265f9bb AS final
WORKDIR /app
COPY --from=build /app/publish .

# The chiseled base already runs as UID 1654 ($APP_UID); kept explicit for the
# ShippingDockerfiles_MustRunTheFinalStageAsNonRoot convention test.
USER $APP_UID

ENTRYPOINT ["dotnet", "StarterApp.DbMigrator.dll"]
