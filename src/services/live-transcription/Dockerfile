FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

ENV DOTNET_CLI_HOME=/tmp
ENV PATH="$PATH:/tmp/.dotnet/tools"
ENV ASPNETCORE_ENVIRONMENT=Production

# Switch to root for package installs
USER 0

WORKDIR /src
COPY src/services/live-transcription services/live-transcription
COPY src/libs libs

RUN fix_permissions() { while [ $# -gt 0 ] ; do chgrp -R 0 "$1" && chmod -R g=u "$1"; shift; done } && \
    fix_permissions "/tmp"

WORKDIR /src/services/live-transcription
RUN dotnet build -c $ASPNETCORE_ENVIRONMENT -o /build

# The offline Vosk speech model, used when Service__Recognizer=Vosk (local development without an Azure Speech key).
FROM debian:bookworm-slim AS vosk
ARG VOSK_MODEL=vosk-model-small-en-us-0.15
RUN apt-get update && apt-get -y install --no-install-recommends ca-certificates curl unzip \
    && curl -fsSL -o /tmp/model.zip "https://alphacephei.com/vosk/models/${VOSK_MODEL}.zip" \
    && unzip -q /tmp/model.zip -d /tmp \
    && mv "/tmp/${VOSK_MODEL}" /model

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS deploy

WORKDIR /app
COPY --from=build /build .
COPY --from=vosk /model /vosk/model

# /data/live holds Live Events audio when S3 is not configured (local development); it must be writable by user 1001.
RUN mkdir -p /data/live && chgrp -R 0 /data && chmod -R g=u /data && chown -R 1001 /data
VOLUME /data

RUN apt-get update --fix-missing && apt-get -y upgrade \
    && export DEBIAN_FRONTEND=noninteractive \
    && apt-get -y install --no-install-recommends procps curl ffmpeg libatomic1 \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p /tmp/live-transcription && chgrp -R 0 /tmp/live-transcription && chmod -R g=u /tmp/live-transcription

# Run container by default as user with id 1001 (default)
USER 1001

ENTRYPOINT ["dotnet", "TNO.Services.LiveTranscription.dll"]
