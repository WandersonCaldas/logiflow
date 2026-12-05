# API LogiFlow: build no SDK .NET 10, runtime ASP.NET Core non-root.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/LogiFlow.Api/LogiFlow.Api.csproj src/LogiFlow.Api/
RUN dotnet restore src/LogiFlow.Api
COPY src/LogiFlow.Api/ src/LogiFlow.Api/
RUN dotnet publish src/LogiFlow.Api -c Release -o /out --no-restore /p:TreatWarningsAsErrors=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out ./
RUN mkdir -p /var/lib/logiflow/keys && chown app:app /var/lib/logiflow/keys
ENV ASPNETCORE_HTTP_PORTS=8080 DOTNET_gcServer=0 DOTNET_GCHeapHardLimitPercent=0x4B
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "LogiFlow.Api.dll"]
