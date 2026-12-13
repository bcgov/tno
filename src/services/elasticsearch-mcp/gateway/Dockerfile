FROM nginx:1.29-alpine

# The nginx image renders /etc/nginx/templates/*.template into /etc/nginx/conf.d/ at startup,
# substituting environment variables (MCP_UPSTREAM, MCP_API_KEY).
RUN rm -f /etc/nginx/conf.d/default.conf
COPY default.conf.template /etc/nginx/templates/default.conf.template

ENV MCP_UPSTREAM=localhost:8080
ENV MCP_API_KEY=

EXPOSE 8081
