# Luma API container (used by Railway; works with any Docker host).
# Build context: backend/
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Luma.slnx ./
COPY src/ src/
RUN dotnet publish src/Luma.Api/Luma.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
COPY data/food-datasets /app/data/food-datasets
# Non-secret defaults. Secrets (Auth__SigningKey, Anthropic__ApiKey, Usda__ApiKey) and the connection string are set
# on the host, never baked into the image.
ENV ASPNETCORE_ENVIRONMENT=Staging \
    FoodDatasets__Path=/app/data/food-datasets \
    DataProtection__KeysPath=/data/dp-keys \
    Database__MigrateOnStartup=true \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
# Railway gives the port in $PORT; elsewhere 8080.
ENTRYPOINT ["sh", "-c", "ASPNETCORE_HTTP_PORTS=${PORT:-8080} exec dotnet Luma.Api.dll"]
