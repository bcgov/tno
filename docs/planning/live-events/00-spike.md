# Phase 0 — Spike: prove the ingest path

Prove the transport every later phase builds on before writing production code. Nothing from this
phase is merged except its findings, which are written back into [README.md](README.md).

## Questions to answer

1. Does FFmpeg's HLS muxer PUT segments with a custom header through the DEV route → nginx reverse
   proxy → `api-N` for several hours without errors?
2. What happens on FFmpeg restart, network loss and API pod restart (sequence continuity with
   `-hls_start_number_source epoch`, number of segments lost)?
3. Does hls.js play audio-only MPEG-TS segments served by the API with a bearer header?
4. S3 put/get latency per 2 s segment from an API pod and a service pod.
5. CPU and memory of one `ffmpeg` decode child plus one Azure `SpeechRecognizer` (sets the new
   service's resource limits).
6. Minimum FFmpeg version needed on the Mac.

## Candidate Mac command

```
ffmpeg -hide_banner -loglevel warning -f avfoundation -i ":<audio-device-index>" \
  -ac 1 -ar 48000 -c:a aac -b:a 64k \
  -f hls -hls_time 2 -hls_list_size 5 -hls_segment_type mpegts \
  -hls_start_number_source epoch -method PUT -http_persistent 1 -ignore_io_errors 1 \
  -headers "X-Live-Ingest-Key: <key>" \
  -hls_segment_filename "https://<host>/api/live/ingest/segments/%d.ts" \
  "https://<host>/api/live/ingest/playlist.m3u8"
```

Simulate the Mac on Linux by replacing the input with `-re -stream_loop -1 -i sample.mp3`.

## Tasks

| Task | Rating |
| --- | --- |
| Throwaway endpoint that accepts PUT segments (header check, write to S3, log sequence + timing) | simple |
| Run the simulated stream through DEV for several hours; induce restarts; record results | complex |
| Minimal hls.js page playing the stored segments with a bearer header | simple |
| Measure decode + recognizer resource use | standard |

## Output

Confirmed command and minimum FFmpeg version, resource numbers, segment length recommendation, and any
nginx or route changes required. Update [README.md](README.md) if any decision changes.
