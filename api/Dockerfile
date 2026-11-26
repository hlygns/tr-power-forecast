# ---- build stage: SDK image compiles and publishes the WebApi
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# restore first (cached as long as project files don't change)
COPY PowerForecast.slnx ./
COPY src/PowerForecast.Domain/PowerForecast.Domain.csproj src/PowerForecast.Domain/
COPY src/PowerForecast.Application/PowerForecast.Application.csproj src/PowerForecast.Application/
COPY src/PowerForecast.Infrastructure/PowerForecast.Infrastructure.csproj src/PowerForecast.Infrastructure/
COPY src/PowerForecast.WebApi/PowerForecast.WebApi.csproj src/PowerForecast.WebApi/
RUN dotnet restore src/PowerForecast.WebApi/PowerForecast.WebApi.csproj

COPY src/ src/
RUN dotnet publish src/PowerForecast.WebApi/PowerForecast.WebApi.csproj -c Release -o /app --no-restore

# ---- runtime stage: small ASP.NET image with only the published output
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .

# tzdata provides "Europe/Istanbul" for Türkiye time conversions; curl for the healthcheck
USER root
RUN apt-get update && apt-get install -y --no-install-recommends tzdata curl && rm -rf /var/lib/apt/lists/*
USER app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=3 \
    CMD curl -fs http://localhost:8080/health || exit 1

ENTRYPOINT ["dotnet", "PowerForecast.WebApi.dll"]
