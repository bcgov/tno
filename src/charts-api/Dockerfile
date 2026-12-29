FROM node:26-bookworm AS build

WORKDIR /usr/app

# Build packages for canvas, used when npm cannot download its prebuilt binary.
RUN apt-get update \
  && apt-get install -y --no-install-recommends build-essential libcairo2-dev libpango1.0-dev libjpeg-dev libgif-dev librsvg2-dev \
  && rm -rf /var/lib/apt/lists/*

COPY package.json package-lock.json .npmrc ./
RUN npm ci --no-audit --no-fund

COPY . .
# The server reads its static files from public/ beside dist/; copy them there explicitly.
RUN npm run build \
  && mkdir -p build/public \
  && cp -R public/. build/public/ \
  && npm prune --omit=dev --no-audit --no-fund

FROM node:26-bookworm AS final

# Runtime libraries for canvas. The full (not slim) image keeps the system fonts that chart text uses.
RUN apt-get update \
  && apt-get install -y --no-install-recommends libcairo2 libpango-1.0-0 libpangocairo-1.0-0 libjpeg62-turbo libgif7 librsvg2-2 \
  && rm -rf /var/lib/apt/lists/*

WORKDIR /usr/app
COPY --from=build /usr/app/node_modules ./node_modules
# The build writes the compiled server to build/dist and the static files to build/public.
COPY --from=build /usr/app/build/ .

EXPOSE 8080

CMD ["node", "dist/server.js"]
