FROM node:24-alpine AS frontend-build
WORKDIR /workspace/client
COPY client/package.json client/package-lock.json ./
RUN npm ci
COPY client/ ./
ARG VITE_ENTRA_TENANT_ID
ARG VITE_ENTRA_CLIENT_ID
ARG VITE_ENTRA_API_SCOPE
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS publish
WORKDIR /src
COPY src/OfficeSonos.Api/OfficeSonos.Api.csproj ./OfficeSonos.Api/
RUN dotnet restore ./OfficeSonos.Api/OfficeSonos.Api.csproj
COPY src/OfficeSonos.Api/ ./OfficeSonos.Api/
COPY --from=frontend-build /workspace/client/dist/ ./OfficeSonos.Api/wwwroot/
RUN dotnet publish ./OfficeSonos.Api/OfficeSonos.Api.csproj --configuration Release --output /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=publish /app/publish/ ./
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "OfficeSonos.Api.dll"]
