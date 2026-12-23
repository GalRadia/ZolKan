# One image for both jobs: it serves the site by default, and `dotnet importer/SalZol.Importer.dll` runs the import.
FROM node:22-slim AS web
WORKDIR /web
RUN npm install -g pnpm@11.5.1
COPY web/package.json web/pnpm-lock.yaml ./
RUN pnpm install --frozen-lockfile
COPY web/ ./
RUN pnpm build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/ src/
RUN dotnet publish src/SalZol.Api -c Release -o /out && dotnet publish src/SalZol.Importer -c Release -o /out/importer

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out ./
COPY --from=web /web/dist ./wwwroot
USER $APP_UID
ENTRYPOINT ["dotnet"]
CMD ["SalZol.Api.dll"]
