# Builds PullRequestReviewer.Web on .NET 11 RC2 and runs it on a rootless chiseled Ubuntu image.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112 AS build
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

FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled@sha256:d65614f569196c51b093c6ca79cd15c05ca048ab3b7308add972d04b225500c8 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
COPY --from=build --chown=$APP_UID /data/config /home/app/.config/pull-request-reviewer

ENV ASPNETCORE_URLS=http://0.0.0.0:5180
VOLUME /home/app/.config/pull-request-reviewer
EXPOSE 5180
USER $APP_UID

ENTRYPOINT ["dotnet", "/app/PullRequestReviewer.Web.dll"]
