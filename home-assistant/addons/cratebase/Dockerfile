FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG TARGETARCH
ARG BUILD_ARCH
WORKDIR /src
COPY source/ .
RUN arch="${TARGETARCH:-$BUILD_ARCH}"; case "$arch" in aarch64|arm64) arch=arm64;; amd64|x64) arch=x64;; *) echo "Unsupported architecture"; exit 1;; esac; dotnet publish src/Cratebase.HomeServer/Cratebase.HomeServer.csproj -c Release -a $arch --self-contained false -p:DebugSymbols=false -p:DebugType=None -o /out
FROM mcr.microsoft.com/dotnet/aspnet:10.0
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg ca-certificates && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ .
ENV CRATEBASE_DATA=/data CRATEBASE_OPTIONS=/data/options.json ASPNETCORE_HTTP_PORTS=5874
EXPOSE 5874
ENTRYPOINT ["dotnet", "/app/Cratebase.HomeServer.dll"]
