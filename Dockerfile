FROM node:24-alpine AS frontend
WORKDIR /src/Eklee.HomeMaintenance.UI
COPY Eklee.HomeMaintenance.UI/package*.json Eklee.HomeMaintenance.UI/.npmrc ./
RUN npm ci --include=dev --ignore-scripts --engine-strict --no-audit --no-fund
COPY Eklee.HomeMaintenance.UI/ ./
ENV VITE_RUNTIME_CONFIG=true
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS backend
WORKDIR /src
COPY Directory.Packages.props global.json ./
COPY Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj Eklee.HomeMaintenance/
RUN dotnet restore Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj
COPY Eklee.HomeMaintenance/ Eklee.HomeMaintenance/
RUN dotnet publish Eklee.HomeMaintenance/Eklee.HomeMaintenance.csproj -c Release --no-restore -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
RUN apk add --no-cache nginx jq sqlite util-linux bash
WORKDIR /app
COPY --from=backend /out/ ./
COPY --from=frontend /src/Eklee.HomeMaintenance.UI/dist/ /srv/www/
COPY Deployment/nginx.conf /etc/nginx/nginx.conf
COPY Deployment/container-entrypoint.sh /app/container-entrypoint.sh
RUN chmod +x /app/container-entrypoint.sh && chown -R app:app /srv/www
ENV ASPNETCORE_URLS=http://127.0.0.1:8081 ASPNETCORE_ENVIRONMENT=Production
USER app
EXPOSE 8080
ENTRYPOINT ["/app/container-entrypoint.sh"]