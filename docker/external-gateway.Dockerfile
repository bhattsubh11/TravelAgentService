FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source
COPY global.json Directory.Build.props ./
COPY libraries/ libraries/
COPY src/ src/
RUN dotnet restore src/CoupleTravel.ExternalGateway/CoupleTravel.ExternalGateway.csproj
RUN dotnet publish src/CoupleTravel.ExternalGateway/CoupleTravel.ExternalGateway.csproj -c Release --no-restore -o /out /p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/aspnet:10.0
USER root
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
HEALTHCHECK --interval=10s --timeout=3s --start-period=30s --retries=5 CMD curl --fail --silent http://localhost:8080/health || exit 1
USER $APP_UID
ENTRYPOINT ["dotnet", "CoupleTravel.ExternalGateway.dll"]

