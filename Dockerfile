FROM node:22-alpine AS frontend-build

WORKDIR /src/frontend
COPY frontend/package*.json ./
RUN npm ci
COPY frontend/ ./
ARG VITE_AZURE_AD_CLIENT_ID
ARG VITE_AZURE_AD_AUTHORITY
ARG VITE_AZURE_AD_API_SCOPE
ARG VITE_AZURE_AD_REDIRECT_URI
ENV VITE_AZURE_AD_CLIENT_ID=$VITE_AZURE_AD_CLIENT_ID
ENV VITE_AZURE_AD_AUTHORITY=$VITE_AZURE_AD_AUTHORITY
ENV VITE_AZURE_AD_API_SCOPE=$VITE_AZURE_AD_API_SCOPE
ENV VITE_AZURE_AD_REDIRECT_URI=$VITE_AZURE_AD_REDIRECT_URI
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build

WORKDIR /src
COPY HomeMaintenance.Api/HomeMaintenance.Api.csproj HomeMaintenance.Api/
RUN dotnet restore HomeMaintenance.Api/HomeMaintenance.Api.csproj
COPY HomeMaintenance.Api/ HomeMaintenance.Api/
COPY --from=frontend-build /src/frontend/dist HomeMaintenance.Api/wwwroot
RUN dotnet publish HomeMaintenance.Api/HomeMaintenance.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=api-build /app/publish .
ENTRYPOINT ["dotnet", "HomeMaintenance.Api.dll"]
