# Builds PullRequestReviewer.Web on .NET 11 and runs it with git, GitHub CLI, Claude Code and Codex installed,
# so reviews run entirely inside the container.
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

# The full (not chiseled) image is needed because the coding CLIs run on Node.js and the reviews shell out to git and gh.
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute@sha256:529e320c926237e4e65460db697c580d8f83c0c573bb340e6846a7e8d46cb8bf AS runtime
ARG CLAUDE_CODE_VERSION=latest
ARG CODEX_VERSION=latest

# Container CLI used when each review's agent runs in its own sibling container (see docs/setup.md).
# podman-remote talks to a Podman socket; use --build-arg CONTAINER_CLI=docker.io for a Docker host.
ARG CONTAINER_CLI=podman-remote

RUN export DEBIAN_FRONTEND=noninteractive \
    && apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates git gh nodejs npm ${CONTAINER_CLI} \
    && npm install --global --no-fund --no-audit "@anthropic-ai/claude-code@${CLAUDE_CODE_VERSION}" "@openai/codex@${CODEX_VERSION}" \
    && npm cache clean --force \
    && rm -rf /var/lib/apt/lists/*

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
