FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy solution and project files first for layer-cached restore
COPY server/CaterpillarMHE.sln server/
COPY server/CaterpillarMHE.Domain/CaterpillarMHE.Domain.csproj server/CaterpillarMHE.Domain/
COPY server/CaterpillarMHE.Application/CaterpillarMHE.Application.csproj server/CaterpillarMHE.Application/
COPY server/CaterpillarMHE.Infrastructure/CaterpillarMHE.Infrastructure.csproj server/CaterpillarMHE.Infrastructure/
COPY server/CaterpillarMHE.Api/CaterpillarMHE.Api.csproj server/CaterpillarMHE.Api/

RUN dotnet restore server/CaterpillarMHE.Api/CaterpillarMHE.Api.csproj

# Copy backend source and publish Release build
COPY server/ server/
RUN dotnet publish server/CaterpillarMHE.Api/CaterpillarMHE.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish ./

ENV ASPNETCORE_ENVIRONMENT=Production
ENV PORT=8080
EXPOSE 8080

USER app

ENTRYPOINT ["dotnet", "CaterpillarMHE.Api.dll"]
