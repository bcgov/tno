# Simulates the Mac Mini capture station for local development: FFmpeg streams an audio file
# (looped, in real time) to the API exactly as the Mac's microphone stream would be sent.
FROM debian:bookworm-slim
RUN apt-get update && apt-get -y install --no-install-recommends ffmpeg espeak-ng ca-certificates curl \
    && rm -rf /var/lib/apt/lists/*
COPY simulator/simulate.sh /usr/local/bin/simulate.sh
COPY simulator/sample.txt /sample/sample.txt
COPY live-ingest.sh /usr/local/bin/live-ingest.sh
RUN chmod +x /usr/local/bin/simulate.sh /usr/local/bin/live-ingest.sh
ENTRYPOINT ["/usr/local/bin/simulate.sh"]
