# Build from the repository root:  docker build -f db/Oms.DbDeploy/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY api/Oms.Core/Oms.Core.csproj api/Oms.Core/
COPY db/Oms.DbDeploy/Oms.DbDeploy.csproj db/Oms.DbDeploy/
RUN dotnet restore db/Oms.DbDeploy/Oms.DbDeploy.csproj
COPY api/Oms.Core/ api/Oms.Core/
COPY db/Oms.DbDeploy/ db/Oms.DbDeploy/
COPY db/sql/ db/sql/   # the SQL database projects: built into DACPACs by the publish (see Oms.DbDeploy.csproj)
RUN dotnet publish db/Oms.DbDeploy/Oms.DbDeploy.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["dotnet", "Oms.DbDeploy.dll"]
