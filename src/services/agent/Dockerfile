# Local-only AI agent: the opencode server, which answers the subscriber AI Analysis chat with the
# Azure Foundry model and the local elasticsearch-mcp. See README.md.
FROM ghcr.io/anomalyco/opencode:2.3.2@sha256:be07cc4afd6d668d91b77accf1bc4338c87b39fbacc0a61666eb003781015f5a

USER root
RUN addgroup -g 10001 opencode \
  && adduser -D -u 10001 -G opencode -h /home/opencode -s /sbin/nologin opencode \
  && mkdir -p /etc/opencode /workspace \
  && chmod 0555 /workspace

# System-level config: it takes precedence over user and project config, so its policies win.
COPY --chmod=0444 opencode.json /etc/opencode/opencode.json

ENV HOME=/home/opencode \
  OPENCODE_DISABLE_AUTOUPDATE=1 \
  OPENCODE_DISABLE_MODELS_FETCH=1

USER 10001:10001
WORKDIR /workspace
EXPOSE 4096

ENTRYPOINT ["opencode"]
CMD ["serve", "--hostname", "0.0.0.0", "--port", "4096"]
