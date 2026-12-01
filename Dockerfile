FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GeoCapture.Api/GeoCapture.Api.csproj GeoCapture.Api/
RUN dotnet restore GeoCapture.Api/GeoCapture.Api.csproj
COPY GeoCapture.Api/ GeoCapture.Api/
RUN dotnet publish GeoCapture.Api/GeoCapture.Api.csproj -c Release --no-restore -o /published /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /published/ ./
COPY --from=build /src/GeoCapture.Api/Data/Romania/romania_places.json ./Data/Romania/romania_places.json
COPY deploy/start.sh ./start.sh
RUN sed -i 's/\r$//' /app/start.sh
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_HTTP_PORTS=10000
USER $APP_UID
EXPOSE 10000
ENTRYPOINT ["/bin/sh", "/app/start.sh"]