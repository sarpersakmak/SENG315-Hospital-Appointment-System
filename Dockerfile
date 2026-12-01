# Production image for the SOAP backend (Render / Railway / any container host).
# The host injects PORT; Program.cs binds Kestrel to http://0.0.0.0:$PORT.
# Required runtime environment: DATABASE_URL (Neon.tech) and REDIS_URL (Upstash).

# ---------- build ----------
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first (cached layer as long as project files do not change).
COPY global.json ./
COPY src/Hospital.Data/Hospital.Data.csproj src/Hospital.Data/
COPY src/Hospital.Messaging/Hospital.Messaging.csproj src/Hospital.Messaging/
COPY src/Hospital.Api/Hospital.Api.csproj src/Hospital.Api/
RUN dotnet restore src/Hospital.Api/Hospital.Api.csproj

COPY src/ src/
RUN dotnet publish src/Hospital.Api/Hospital.Api.csproj -c Release -o /app/publish --no-restore /p:UseAppHost=false

# ---------- runtime ----------
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_RUNNING_IN_CONTAINER=true \
    PORT=8080
COPY --from=build /app/publish .
EXPOSE 8080
# Non-root user shipped with the official .NET 8 images.
USER app
ENTRYPOINT ["dotnet", "Hospital.Api.dll"]
