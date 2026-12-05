# Builds PullRequestReviewer.Web on .NET 11 RC2 and runs it on a rootless chiseled Ubuntu image.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute AS build
ARG TARGETARCH
WORKDIR /repo

COPY .editorconfig ./
COPY icons ./icons
COPY src/global.json src/Directory.Build.props src/Directory.Packages.props src/PullRequestReviewer.slnx ./src/
COPY src/PullRequestReviewer/PullRequestReviewer.csproj ./src/PullRequestReviewer/
COPY src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj ./src/PullRequestReviewer.Web/

RUN dotnet restore src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj --arch $TARGETARCH

COPY src/PullRequestReviewer ./src/PullRequestReviewer
COPY src/PullRequestReviewer.Web ./src/PullRequestReviewer.Web

RUN dotnet publish src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj \
    --configuration Release \
    --framework net11.0 \
    --arch $TARGETARCH \
    --no-restore \
    --output /app/publish \
    -p:MinVerSkip=true

RUN mkdir -p /data/config

FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
COPY --from=build --chown=$APP_UID /data/config /home/app/.config/pull-request-reviewer

ENV ASPNETCORE_URLS=http://0.0.0.0:5180
VOLUME /home/app/.config/pull-request-reviewer
EXPOSE 5180
USER $APP_UID

ENTRYPOINT ["dotnet", "/app/PullRequestReviewer.Web.dll"]
