FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/Ecom.Domain/Ecom.Domain.csproj src/Ecom.Domain/
COPY src/Ecom.Infrastructure/Ecom.Infrastructure.csproj src/Ecom.Infrastructure/
COPY src/Ecom.Api/Ecom.Api.csproj src/Ecom.Api/
RUN dotnet restore src/Ecom.Api/Ecom.Api.csproj
COPY src/ src/
RUN dotnet publish src/Ecom.Api/Ecom.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
# Product photos and business documents live here: mount a volume on /data/storage (see deploy/vps/docker-compose.yml).
RUN mkdir -p /data/storage && chown -R app:app /data
USER app
# Runs the API only. Schema/RLS/seed is a separate one-shot step: `dotnet Ecom.Api.dll setup` (needs the owner connection string).
ENTRYPOINT ["dotnet", "Ecom.Api.dll"]
