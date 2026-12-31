FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /source
COPY . .
RUN dotnet restore Building8.ReferenceData.slnx --locked-mode
RUN dotnet publish src/Tools/Building8.ReferenceData.Cli -c Release --no-restore -o /out/cli \
    && dotnet publish src/Hosting/Building8.ReferenceData.Host -c Release --no-restore -o /out/host

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:482bca7e7729e4a3231f67968b91a9ae167943e8d9f1c9b3e8f4ec0216c3afeb AS runtime
WORKDIR /app
COPY DISCLAIMER.md ./
USER app
ENV DOTNET_EnableDiagnostics=0

FROM runtime AS cli
COPY --from=build /out/cli .
COPY deploy/azure/operator.sh /app/operator.sh
COPY --from=build /source/tests/Fixtures tests/Fixtures
COPY --chown=app:app deploy/docker/volume/ /data/
ENTRYPOINT ["dotnet","Building8.ReferenceData.Cli.dll"]

FROM runtime AS host
COPY --from=build /out/host .
EXPOSE 8080
ENTRYPOINT ["dotnet","Building8.ReferenceData.Host.dll"]
