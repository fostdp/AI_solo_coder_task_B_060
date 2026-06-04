FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY PumpedStorageMonitoring/PumpedStorageMonitoring.csproj PumpedStorageMonitoring/
RUN dotnet restore "PumpedStorageMonitoring/PumpedStorageMonitoring.csproj"

COPY PumpedStorageMonitoring/ PumpedStorageMonitoring/
RUN dotnet publish "PumpedStorageMonitoring/PumpedStorageMonitoring.csproj" \
    -c Release -o /app/publish \
    --no-restore \
    /p:PublishTrimmed=true \
    /p:PublishSingleFile=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS runtime
RUN addgroup -S appgroup && adduser -S appuser -G appgroup

WORKDIR /app
COPY --from=build /app/publish .

RUN chown -R appuser:appgroup /app
USER appuser

EXPOSE 8080

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

ENTRYPOINT ["dotnet", "PumpedStorageMonitoring.dll"]
