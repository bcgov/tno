# Local Live Events capture: streams an online audio source (an internet radio stream, an HLS
# playlist, any URL FFmpeg can read) to the Live Events ingest endpoint, the same way the Mac Mini
# capture station streams its audio input. Local development only.
FROM debian:bookworm-slim
RUN apt-get update && apt-get -y install --no-install-recommends ffmpeg ca-certificates curl \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin capture
# The Mac Mini's script, so the segment format, upload and key header are identical.
COPY --from=live-ingest live-ingest.sh /usr/local/bin/live-ingest.sh
COPY capture.sh /usr/local/bin/capture.sh
RUN chmod 0555 /usr/local/bin/live-ingest.sh /usr/local/bin/capture.sh
USER 10001
ENTRYPOINT ["/usr/local/bin/capture.sh"]
