FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY Directory.Packages.props ./
COPY src/Directory.Build.props src/
COPY src/Shared.Config/ src/Shared.Config/
COPY src/SimCore.Contracts/ src/SimCore.Contracts/
COPY src/TelemetryPersistence/ src/TelemetryPersistence/
RUN dotnet publish src/TelemetryPersistence/TelemetryPersistence.csproj -c Release -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /publish/ ./
USER $APP_UID
ENTRYPOINT ["dotnet", "TelemetryPersistence.dll"]
