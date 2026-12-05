# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:11.0-preview AS build
WORKDIR /repo

COPY .editorconfig ./
COPY icons ./icons
COPY src/global.json src/Directory.Build.props src/Directory.Packages.props src/PullRequestReviewer.slnx ./src/
COPY src/PullRequestReviewer/PullRequestReviewer.csproj ./src/PullRequestReviewer/
COPY src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj ./src/PullRequestReviewer.Web/

RUN dotnet restore src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj

COPY src/PullRequestReviewer ./src/PullRequestReviewer
COPY src/PullRequestReviewer.Web ./src/PullRequestReviewer.Web

RUN dotnet publish src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj \
    -c Release \
    -f net11.0 \
    --no-restore \
    -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:11.0-preview AS runtime
RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates curl git \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://0.0.0.0:5180
EXPOSE 5180

ENTRYPOINT ["dotnet", "PullRequestReviewer.Web.dll"]
