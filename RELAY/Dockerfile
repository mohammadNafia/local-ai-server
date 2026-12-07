# Miles cloud: landing page + device app + dashboard + docs + API gateway + the Windows app download. Build context: the repository root.
FROM node:22-alpine AS web
WORKDIR /src/DASHBOARD
COPY DASHBOARD/package.json DASHBOARD/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY DASHBOARD/ ./
RUN npx vite build --outDir /out/web --emptyOutDir

# The Windows app (Miles-Setup.exe), built from the same source on every deploy so the download never lags behind the cloud.
# One self-contained file: the owner downloads it, double-clicks it and it installs itself (LOCAL-HUB/src/Hub/SelfInstall.cs).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS win
WORKDIR /src
COPY Directory.Build.props ./
COPY BACKEND/ BACKEND/
COPY LOCAL-HUB/ LOCAL-HUB/
COPY --from=web /out/web BACKEND/src/Api/wwwroot/
RUN dotnet publish LOCAL-HUB/src/Hub -c Release -r win-x64 --self-contained true -p:EnableWindowsTargeting=true       -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o /out/win  && mv /out/win/LocalAIServer.exe /out/win/Miles-Setup.exe

FROM node:22-alpine
ENV NODE_ENV=production
WORKDIR /app
COPY RELAY/package.json RELAY/package-lock.json ./
RUN npm ci --omit=dev --no-audit --no-fund
COPY RELAY/server.js RELAY/accounts.js ./
COPY RELAY/seed/ ./seed/
COPY --from=web /out/web ./public/web
COPY --from=win /out/win/Miles-Setup.exe ./public/download/Miles-Setup.exe
COPY LANDING-PAGE/ ./public/landing/
COPY DOCS/ ./public/docs/DOCS/
COPY README.md ./public/docs/README.md
USER node
EXPOSE 8080
CMD ["node", "server.js"]
