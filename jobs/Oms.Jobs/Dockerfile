# Build from the repository root:  docker build -f jobs/Oms.Jobs/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY api/Oms.Core/Oms.Core.csproj api/Oms.Core/
COPY jobs/Oms.Jobs/Oms.Jobs.csproj jobs/Oms.Jobs/
RUN dotnet restore jobs/Oms.Jobs/Oms.Jobs.csproj
COPY api/Oms.Core/ api/Oms.Core/
COPY jobs/Oms.Jobs/ jobs/Oms.Jobs/
RUN dotnet publish jobs/Oms.Jobs/Oms.Jobs.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
USER app
# The ECS task definition passes the job name as the command (anb-cash-deposit | anb-withdrawals | apx-sync).
ENTRYPOINT ["dotnet", "Oms.Jobs.dll"]
