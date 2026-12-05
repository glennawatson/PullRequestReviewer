# Images for running PullRequestReviewer's coding agents in their own containers.
#
# Each target is an official language toolchain image plus git, Node.js, Claude Code and Codex, running as a
# non-root user. Build the one that matches the code you review, for example:
#
#   docker build -f docker/agent.Dockerfile --target dotnet -t pull-request-reviewer-agent:dotnet .
#   podman build -f docker/agent.Dockerfile --target python -t pull-request-reviewer-agent:python .
#
# Targets: dotnet, node, python, go, rust, java. See docs/setup.md.

ARG NODE_VERSION=24
ARG DOTNET_SDK_VERSION=11.0@sha256:df45bb838cf806ad4436aac1bf2246187824dd6b87c7c6d08b35238a33a57112
ARG PYTHON_VERSION=3.14
ARG JAVA_VERSION=25

# Installs the agent CLIs once, into a self-contained folder that every language target copies.
FROM docker.io/library/node:${NODE_VERSION}-bookworm-slim AS agent-tools
ARG CLAUDE_CODE_VERSION=latest
ARG CODEX_VERSION=latest
RUN npm install --global --prefix /opt/agent-tools --no-fund --no-audit \
        "@anthropic-ai/claude-code@${CLAUDE_CODE_VERSION}" \
        "@openai/codex@${CODEX_VERSION}" \
    && cp /usr/local/bin/node /opt/agent-tools/bin/node \
    && npm cache clean --force

# .NET 11 SDK, which also builds .NET 10 projects when the matching targeting packs restore.
FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_SDK_VERSION} AS dotnet
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN export DEBIAN_FRONTEND=noninteractive \
    && apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates git \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    DOTNET_NOLOGO=1 \
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
    NUGET_PACKAGES=/tmp/nuget-packages
USER 10001
WORKDIR /workspace

# Node.js and TypeScript.
FROM docker.io/library/node:${NODE_VERSION}-bookworm AS node
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    NPM_CONFIG_CACHE=/tmp/npm-cache
USER 10001
WORKDIR /workspace

# Python.
FROM docker.io/library/python:${PYTHON_VERSION}-slim AS python
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN export DEBIAN_FRONTEND=noninteractive \
    && apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates git \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    PIP_CACHE_DIR=/tmp/pip-cache \
    PYTHONDONTWRITEBYTECODE=1
USER 10001
WORKDIR /workspace

# Go.
FROM docker.io/library/golang:1@sha256:6c84d962396dfb090cedb41e7ec9e9f979888641bb159a317a2bcb11c4f99bd5 AS go
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    GOPATH=/tmp/go \
    GOCACHE=/tmp/go-build \
    GOFLAGS=-mod=readonly
USER 10001
WORKDIR /workspace

# Rust.
FROM docker.io/library/rust:1@sha256:81a87d0b3d296888fc77f27fa8cd09a17b211a77f029254cbd6e67d148ec4539 AS rust
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    CARGO_HOME=/tmp/cargo \
    CARGO_TARGET_DIR=/tmp/cargo-target
USER 10001
WORKDIR /workspace

# Java (Eclipse Temurin LTS).
FROM docker.io/library/eclipse-temurin:${JAVA_VERSION}-jdk AS java
COPY --from=agent-tools /opt/agent-tools /opt/agent-tools
RUN export DEBIAN_FRONTEND=noninteractive \
    && apt-get update \
    && apt-get install --yes --no-install-recommends ca-certificates git \
    && rm -rf /var/lib/apt/lists/* \
    && useradd --uid 10001 --user-group --create-home --home-dir /agent-home --shell /usr/sbin/nologin agent
ENV PATH=/opt/agent-tools/bin:$PATH \
    HOME=/agent-home \
    MAVEN_OPTS=-Dmaven.repo.local=/tmp/m2 \
    GRADLE_USER_HOME=/tmp/gradle
USER 10001
WORKDIR /workspace
