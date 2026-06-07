FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY NuGet.config ./
COPY src/Shared/Shared.csproj src/Shared/
COPY src/SettlementConsumer/SettlementConsumer.csproj src/SettlementConsumer/
RUN dotnet restore src/SettlementConsumer/SettlementConsumer.csproj
COPY src/Shared/ src/Shared/
COPY src/SettlementConsumer/ src/SettlementConsumer/
RUN dotnet publish src/SettlementConsumer/SettlementConsumer.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/runtime:9.0
WORKDIR /app
COPY --from=build /app ./
ENTRYPOINT ["dotnet", "SettlementConsumer.dll"]
