FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY NuGet.config ./
COPY src/Shared/Shared.csproj src/Shared/
COPY src/PaymentApi/PaymentApi.csproj src/PaymentApi/
RUN dotnet restore src/PaymentApi/PaymentApi.csproj
COPY src/Shared/ src/Shared/
COPY src/PaymentApi/ src/PaymentApi/
RUN dotnet publish src/PaymentApi/PaymentApi.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app ./
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaymentApi.dll"]
