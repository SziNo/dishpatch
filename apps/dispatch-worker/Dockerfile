# syntax=docker/dockerfile:1.25@sha256:0adf442eae370b6087e08edc7c50b552d80ddf261576f4ebd6421006b2461f12
# Build it with apps/ as the context, because the shared library is there:
#   docker build -f dispatch-worker/Dockerfile -t dishpatch-dispatch-worker:local .

# An empty stand-in for the NuGet cache. CI replaces it with the real one:
#   --build-context nuget-cache=$HOME/.nuget/packages
FROM scratch AS nuget-cache
WORKDIR /empty

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble@sha256:20ea3ff66cb468380b277c332b64cf816a385e44179a11f43fbd9385de4b0f60 AS build
WORKDIR /src
# CI=true restores in locked mode: a package that is not in packages.lock.json stops the build.
# NuGetAudit is off: the same packages are audited by the normal build, and with it off a full
# cache needs no network.
ENV CI=true NuGetAudit=false DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 NUGET_FALLBACK_PACKAGES=/nuget-cache

# Only what the restore needs, so a change in the code keeps this layer.
COPY global.json nuget.config Directory.Build.props Directory.Packages.props .editorconfig ./
COPY shared/src/Dishpatch.Shared/*.csproj shared/src/Dishpatch.Shared/packages.lock.json shared/src/Dishpatch.Shared/
COPY shared/src/Dishpatch.Data/*.csproj shared/src/Dishpatch.Data/packages.lock.json shared/src/Dishpatch.Data/
COPY shared/src/Dishpatch.Messaging/*.csproj shared/src/Dishpatch.Messaging/packages.lock.json shared/src/Dishpatch.Messaging/
COPY dispatch-worker/src/Dishpatch.DispatchWorker/*.csproj dispatch-worker/src/Dishpatch.DispatchWorker/packages.lock.json dispatch-worker/src/Dishpatch.DispatchWorker/
RUN --mount=type=bind,from=nuget-cache,target=/nuget-cache \
    dotnet restore dispatch-worker/src/Dishpatch.DispatchWorker

COPY shared/src shared/src
COPY dispatch-worker/src dispatch-worker/src
ARG GIT_COMMIT=unknown
ARG READY_TO_RUN=true
RUN --mount=type=bind,from=nuget-cache,target=/nuget-cache \
    dotnet publish dispatch-worker/src/Dishpatch.DispatchWorker --no-restore --configuration Release \
      --runtime linux-x64 --no-self-contained --output /out \
      -p:PublishReadyToRun="$READY_TO_RUN" -p:SourceRevisionId="$GIT_COMMIT" \
      -p:UseAppHost=false -p:DebugType=embedded

# Chiseled: no shell, no package manager.
FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble-chiseled@sha256:b0d2fb5222beaf8dd6501192a8cafbef42a04fcfcc72602ecd4c4e756aacc2fb
WORKDIR /app
COPY --from=build /out .
# The base image sets 8080 here, but the ports come from DISHPATCH_*: empty, so nothing overlaps.
ENV ASPNETCORE_HTTP_PORTS=
# The "app" user of the base image, as a number: Kubernetes' runAsNonRoot needs one.
USER 1654
EXPOSE 8081
ENTRYPOINT ["dotnet", "Dishpatch.DispatchWorker.dll"]
