FROM mcr.microsoft.com/dotnet/sdk:11.0-preview@sha256:b7e3c0268942d9e80656c5ff9d0514c96741e940cf3acae9f9a8cc1fcc6991be AS build
WORKDIR /repo

RUN apt-get update \
    && apt-get install --yes --no-install-recommends clang zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*

COPY .editorconfig LICENSE LICENSE_THIRDPARTY README.md ./
COPY icons/ ./icons/
COPY src/ ./src/

RUN dotnet publish src/PullRequestReviewer.Client/PullRequestReviewer.Client.csproj \
    -c Release \
    -f net11.0 \
    -o /tmp/client-publish \
    && dotnet publish src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj \
    -c Release \
    -f net11.0 \
    -o /app/publish \
    && mkdir -p /app/publish/wwwroot \
    && cp -R /tmp/client-publish/wwwroot/. /app/publish/wwwroot/

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0-preview@sha256:2c3f2af0d6d52afeb1702644874a2a714d41486e75b5123e6ca05c38e5cb28f8 AS final
WORKDIR /app

RUN apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates curl git gpg unzip tar \
    && mkdir -p -m 755 /etc/apt/keyrings \
    && curl -fsSL https://cli.github.com/packages/githubcli-archive-keyring.gpg -o /etc/apt/keyrings/githubcli-archive-keyring.gpg \
    && chmod go+r /etc/apt/keyrings/githubcli-archive-keyring.gpg \
    && echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/githubcli-archive-keyring.gpg] https://cli.github.com/packages stable main" > /etc/apt/sources.list.d/github-cli.list \
    && apt-get update \
    && apt-get install --yes --no-install-recommends gh \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p /scratch /home/app/.config/pull-request-reviewer \
    && chown -R "$APP_UID":"$APP_UID" /scratch /home/app

COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS="http://0.0.0.0:5179;http://0.0.0.0:5180" \
    Reviewer__ScratchRootDirectory="/scratch"

EXPOSE 5179 5180
USER $APP_UID
ENTRYPOINT ["./PullRequestReviewer.Web"]
