FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY NuGet.config ./
COPY src/Shared/Shared.csproj src/Shared/
COPY src/FraudService/FraudService.csproj src/FraudService/
RUN dotnet restore src/FraudService/FraudService.csproj
COPY src/Shared/ src/Shared/
COPY src/FraudService/ src/FraudService/
RUN dotnet publish src/FraudService/FraudService.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
ENV Kestrel__EndpointDefaults__Protocols=Http2
EXPOSE 8080
ENTRYPOINT ["dotnet", "FraudService.dll"]
