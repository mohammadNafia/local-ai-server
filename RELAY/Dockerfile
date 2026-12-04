# Local AI Server cloud: landing page + device app + dashboard + docs + API gateway. Build context: the repository root.
FROM node:22-alpine AS web
WORKDIR /src/DASHBOARD
COPY DASHBOARD/package.json DASHBOARD/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY DASHBOARD/ ./
RUN npx vite build --outDir /out/web --emptyOutDir

FROM node:22-alpine
ENV NODE_ENV=production
WORKDIR /app
COPY RELAY/package.json RELAY/package-lock.json ./
RUN npm ci --omit=dev --no-audit --no-fund
COPY RELAY/server.js ./
COPY --from=web /out/web ./public/web
COPY LANDING-PAGE/ ./public/landing/
COPY DOCS/ ./public/docs/DOCS/
COPY README.md ./public/docs/README.md
USER node
EXPOSE 8080
CMD ["node", "server.js"]
