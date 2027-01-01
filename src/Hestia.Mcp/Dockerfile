# The tool server for a chat model (docs/assistant.md). Build it from the root of the repository.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY ["Directory.Build.props", "Directory.Packages.props", "./"]
COPY ["src/Hestia.Mcp/Hestia.Mcp.csproj", "src/Hestia.Mcp/"]
RUN dotnet restore "src/Hestia.Mcp/Hestia.Mcp.csproj"

COPY src/Hestia.Mcp/ src/Hestia.Mcp/
RUN dotnet publish "src/Hestia.Mcp/Hestia.Mcp.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Hestia.Mcp.dll"]
