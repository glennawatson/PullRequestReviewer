# Builds PullRequestReviewer.Web on .NET 11 and runs it with git, GitHub CLI, Claude Code and Codex installed,
# so reviews run entirely inside the container.
#
# The runtime is Wolfi, whose packages are rebuilt quickly when a fix is published, so the image carries far fewer
# known issues than a general-purpose distribution. Renovate moves the pinned Wolfi digest, which picks up those fixes.

# renovate: datasource=github-releases depName=containers/podman
ARG PODMAN_VERSION=6.2.1

# Installs the agent CLIs. Claude Code's install script fetches its native binary, so it is allowed to run.
FROM cgr.dev/chainguard/wolfi-base:latest@sha256:3a97cc2ccbb589a53d256882949da5ec51d043b5c832c8ceeea7e48c732a00ee AS agent-tools
ARG CLAUDE_CODE_VERSION=latest
ARG CODEX_VERSION=latest
RUN apk add --no-cache nodejs-24 npm \
    && npm install --global --prefix /opt/agent-tools --no-fund --no-audit --allow-scripts=@anthropic-ai/claude-code \
        "@anthropic-ai/claude-code@${CLAUDE_CODE_VERSION}" \
        "@openai/codex@${CODEX_VERSION}" \
    && npm cache clean --force

# Downloads the Podman client from Podman's own release, which is newer than the distribution build, and checks it
# against the checksum file published with the same release. Renovate bumps the version.
FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS cli-tools
ARG TARGETARCH
ARG PODMAN_VERSION
WORKDIR /downloads
RUN PODMAN_ASSET="podman-remote-static-linux_${TARGETARCH}.tar.gz" \
    && PODMAN_RELEASE="https://github.com/containers/podman/releases/download/v${PODMAN_VERSION}" \
    && curl --fail --silent --show-error --location --remote-name "${PODMAN_RELEASE}/${PODMAN_ASSET}" \
    && curl --fail --silent --show-error --location --output podman.sha256 "${PODMAN_RELEASE}/shasums" \
    && grep " ${PODMAN_ASSET}$" podman.sha256 | sha256sum --check --strict \
    && tar --extract --gzip --file "${PODMAN_ASSET}" --directory /downloads \
    && mkdir -p /opt/cli-tools/bin \
    && install -m 0755 "$(find /downloads -type f -name "podman-remote-static-linux_${TARGETARCH}")" /opt/cli-tools/bin/podman-remote

FROM mcr.microsoft.com/dotnet/sdk:11.0-resolute@sha256:6a14ece77c00a311b43289dd63ba7ae5aec70242374648fb9c32e629a1434f7d AS build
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

FROM cgr.dev/chainguard/wolfi-base:latest@sha256:3a97cc2ccbb589a53d256882949da5ec51d043b5c832c8ceeea7e48c732a00ee AS runtime

# Container CLI used when each review's agent runs in its own sibling container (see docs/setup.md). The default,
# podman-remote, talks to a Podman socket and comes from the cli-tools stage. Use --build-arg CONTAINER_CLI=docker-cli
# for a Docker host.
ARG CONTAINER_CLI=

# The same user ID as the official .NET images, so existing volumes and the documented run commands keep working.
ENV APP_UID=1654 \
    DOTNET_RUNNING_IN_CONTAINER=true

RUN apk add --no-cache aspnet-11-runtime ca-certificates-bundle git gh nodejs-24 ${CONTAINER_CLI} \
    && adduser -D -u "${APP_UID}" -h /home/app app

COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
COPY --from=cli-tools /opt/cli-tools/bin/ /usr/local/bin/
ENV PATH=/opt/agent-tools/bin:$PATH

WORKDIR /app
COPY --from=build /app/publish ./

# Settings, invites and each CLI's sign-in live under /home/app so they can be kept in volumes while the root file
# system stays read-only.
RUN mkdir -p /home/app/.config/pull-request-reviewer /home/app/.claude /home/app/.codex /home/app/.config/gh \
    && chown -R $APP_UID /home/app

ENV CLAUDE_CONFIG_DIR=/home/app/.claude \
    CODEX_HOME=/home/app/.codex \
    XDG_CACHE_HOME=/tmp/.cache

VOLUME ["/home/app/.config/pull-request-reviewer", "/home/app/.claude", "/home/app/.codex", "/home/app/.config/gh"]

# 5180 is the owner page. 5181 is the collaborator port a tunnel points at.
EXPOSE 5180 5181
USER $APP_UID

ENTRYPOINT ["dotnet", "/app/PullRequestReviewer.Web.dll"]
