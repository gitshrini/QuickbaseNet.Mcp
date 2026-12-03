# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG VERSION=0.0.0
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/QuickbaseNet.Mcp/QuickbaseNet.Mcp.csproj src/QuickbaseNet.Mcp/
COPY src/QuickbaseNet.Mcp.Http/QuickbaseNet.Mcp.Http.csproj src/QuickbaseNet.Mcp.Http/
RUN dotnet restore src/QuickbaseNet.Mcp.Http

COPY src/ src/
# The build context has no .git folder, so the version comes from the build arg and SourceLink is off.
RUN dotnet publish src/QuickbaseNet.Mcp.Http \
    --configuration Release \
    --no-restore \
    --output /app \
    -p:MinVerVersionOverride=${VERSION} \
    -p:EnableSourceLink=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "QuickbaseNet.Mcp.Http.dll"]
