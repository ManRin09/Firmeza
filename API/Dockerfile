# Etapa 1: Compilación y publicación con SDK de .NET 10
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copiar archivos de proyecto para aprovechar caché de capas al restaurar dependencias
COPY src/Firmeza.Domain/Firmeza.Domain.csproj src/Firmeza.Domain/
COPY src/Firmeza.Application/Firmeza.Application.csproj src/Firmeza.Application/
COPY src/Firmeza.Infrastructure/Firmeza.Infrastructure.csproj src/Firmeza.Infrastructure/
COPY src/Firmeza.Api/Firmeza.Api.csproj src/Firmeza.Api/
COPY src/Firmeza.web/Firmeza.web.csproj src/Firmeza.web/

RUN dotnet restore src/Firmeza.web/Firmeza.web.csproj

# Copiar el código fuente y publicar en modo Release
COPY src/ src/
RUN dotnet publish src/Firmeza.web/Firmeza.web.csproj -c Release -o /app/publish /p:UseAppHost=false

# Etapa 2: Imagen de ejecución optimizada ASP.NET Core 10 (Render / Docker Compose)
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

EXPOSE 5235
ENV PORT=5235
ENV ASPNETCORE_ENVIRONMENT=Production

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Firmeza.web.dll"]
