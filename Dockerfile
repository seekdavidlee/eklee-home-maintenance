FROM node:24-alpine AS frontend-source
WORKDIR /src/Eklee.HomeMaintenance.UI
COPY Eklee.HomeMaintenance.UI/package*.json Eklee.HomeMaintenance.UI/.npmrc ./
RUN npm ci --include=dev --ignore-scripts --engine-strict --no-audit --no-fund
COPY Eklee.HomeMaintenance.UI/ ./
ENV VITE_RUNTIME_CONFIG=true

FROM frontend-source AS frontend
RUN npm run build

FROM frontend-source AS frontend-e2e
ENV VITE_RUNNER_E2E=true
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS backend-source
WORKDIR /src
COPY Directory.Packages.props global.json ./
COPY Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj Eklee.HomeMaintenance/
RUN dotnet restore Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj
COPY Eklee.HomeMaintenance/ Eklee.HomeMaintenance/
COPY Eklee.HomeMaintenance.UI/package.json Eklee.HomeMaintenance.UI/

FROM backend-source AS backend
RUN dotnet publish Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj -c Release --no-restore -o /out

FROM backend-source AS backend-e2e
RUN dotnet publish Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj -c Release --no-restore -p:DefineConstants=RUNNER_E2E -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime-base
RUN apk add --no-cache nginx jq sqlite util-linux bash curl tzdata
WORKDIR /app
COPY Deployment/nginx.conf /etc/nginx/nginx.conf
COPY Deployment/container-entrypoint.sh /app/container-entrypoint.sh
COPY Deployment/invoke-scheduled-jobs.sh /app/invoke-scheduled-jobs.sh
RUN chmod +x /app/container-entrypoint.sh && mkdir /srv/www && chown app:app /srv/www
ENV ASPNETCORE_URLS=http://127.0.0.1:8081 ASPNETCORE_ENVIRONMENT=Production
USER app
EXPOSE 8080
ENTRYPOINT ["/app/container-entrypoint.sh"]

FROM runtime-base AS runner-e2e
USER root
RUN mkdir /data && chown app:app /data
USER app
COPY --from=backend-e2e /out/ ./
COPY --from=frontend-e2e --chown=app:app /src/Eklee.HomeMaintenance.UI/dist/ /srv/www/

FROM runtime-base AS runtime
ARG INFRA_REVISION
ARG APP_VERSION
LABEL io.eklee.home-maintenance.minimum-infra-revision="$INFRA_REVISION" \
	org.opencontainers.image.version="$APP_VERSION"
COPY --from=backend /out/ ./
COPY --from=frontend --chown=app:app /src/Eklee.HomeMaintenance.UI/dist/ /srv/www/