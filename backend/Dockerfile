# Build stage (context is repo root ".")
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY backend/EaTool.sln backend/EaTool.sln
COPY backend/src/EaTool.Api/EaTool.Api.csproj backend/src/EaTool.Api/EaTool.Api.csproj
COPY schemas/ea-model-v1.schema.json schemas/ea-model-v1.schema.json

RUN dotnet restore backend/src/EaTool.Api/EaTool.Api.csproj

COPY backend/src/EaTool.Api/ backend/src/EaTool.Api/

RUN dotnet publish backend/src/EaTool.Api/EaTool.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

COPY --from=build /app/publish ./
COPY schemas/ea-model-v1.schema.json ./schemas/ea-model-v1.schema.json

ENTRYPOINT ["dotnet", "EaTool.Api.dll"]
