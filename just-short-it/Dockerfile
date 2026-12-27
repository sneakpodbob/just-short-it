#See https://aka.ms/customizecontainer to learn how to customize your debug container and how Visual Studio uses this Dockerfile to build your images for faster debugging.

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS base
WORKDIR /app
EXPOSE 8081

FROM node:26 AS node

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY --from=node /usr/local/bin/node /usr/local/bin/node
COPY --from=node /usr/local/lib/node_modules /usr/local/lib/node_modules
RUN ln -s /usr/local/lib/node_modules/npm/bin/npm-cli.js /usr/local/bin/npm \
	&& ln -s /usr/local/lib/node_modules/npm/bin/npx-cli.js /usr/local/bin/npx
COPY ["JustShortIt.csproj", "."]
COPY ["package.json", "package-lock.json", "./"]
RUN npm ci
RUN dotnet restore "./JustShortIt.csproj"
COPY . .
WORKDIR "/src/."
RUN dotnet build "JustShortIt.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "JustShortIt.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
RUN apt-get update \
	&& apt-get install -y --no-install-recommends curl \
	&& rm -rf /var/lib/apt/lists/*
COPY --from=publish /app/publish .
RUN mkdir -p /app/data
ENV JSI_Sqlite__Path=/app/data/justshortit.db
ENV ASPNETCORE_URLS="http://+:8081;http://127.0.0.1:8082"
VOLUME ["/app/data"]
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD ["curl", "-fsS", "http://127.0.0.1:8082/health/ready"]
ENTRYPOINT ["dotnet", "JustShortIt.dll"]
