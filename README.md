[![CI Build](https://github.com/glennawatson/PullRequestReviewer/actions/workflows/ci.yml/badge.svg)](https://github.com/glennawatson/PullRequestReviewer/actions/workflows/ci.yml)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=coverage)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Reliability Rating](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=reliability_rating)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Duplicated Lines (%)](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=duplicated_lines_density)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Vulnerabilities](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=vulnerabilities)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![Security Rating](https://sonarcloud.io/api/project_badges/measure?project=glennawatson_PullRequestReviewer&metric=security_rating)](https://sonarcloud.io/summary/new_code?id=glennawatson_PullRequestReviewer)
[![NuGet](https://img.shields.io/nuget/v/PullRequestReviewer.svg?logo=nuget&label=PullRequestReviewer)](https://www.nuget.org/packages/PullRequestReviewer/)
[![Downloads](https://img.shields.io/nuget/dt/PullRequestReviewer.svg?logo=nuget&label=downloads)](https://www.nuget.org/packages/PullRequestReviewer/)
[![GitHub stars](https://img.shields.io/github/stars/glennawatson/PullRequestReviewer?style=social)](https://github.com/glennawatson/PullRequestReviewer/stargazers)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)

<br>
<a href="https://github.com/glennawatson/PullRequestReviewer">
  <img width="160" height="160" src="icons/PullRequestReviewerIcon.png" alt="PullRequestReviewer">
</a>
<br>

# PullRequestReviewer

On-demand AI pull request reviewer library and ReactiveUI Blazor Server studio for .NET 10 and .NET 11 on Linux, Windows and macOS. Pick a repository or paste `owner/repo#42`, check out the pull request into an isolated temporary folder, dispatch your local coding CLI (`claude`, `codex` or `agy`) with full access to your local dev tools, let the agent submit its GitHub review via `gh pr review`, and delete the temporary folder when it finishes.

## Install

```sh
dotnet add package PullRequestReviewer
```

Prebuilt self-contained web archives are published on [GitHub releases](https://github.com/glennawatson/PullRequestReviewer/releases):

| System | Archive |
| --- | --- |
| Linux (x64 and ARM64) | `PullRequestReviewer-linux-x64.tar.gz`, `PullRequestReviewer-linux-arm64.tar.gz` |
| Windows (x64 and ARM64) | `PullRequestReviewer-win-x64.zip`, `PullRequestReviewer-win-arm64.zip` |
| macOS (Apple silicon) | `PullRequestReviewer-osx-arm64.tar.gz` |

Sign in to GitHub CLI (`gh auth login`) and at least one coding CLI (`claude`, `codex` or `agy`) on the host machine, then run the web studio from source:

```sh
dotnet run --project src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj -c Release -f net11.0
```

By default the studio listens on `http://127.0.0.1:5180`.

## How a review run works

`PullRequestReviewDispatcher` keeps the workflow direct:

1. **Clone into a temporary folder.** Uses `git clone` from a mapped local directory when configured in `ReviewerSettings.LocalLocations`, or `gh repo clone` otherwise, followed by `gh pr checkout <number>`.
2. **Dispatch the selected `ICodingAgent`.** Launches `ClaudeCodeAgent` (`claude`), `CodexAgent` (`codex`) or `AntigravityAgent` (`agy`) in that temporary folder so the agent can run `dotnet`, `npm`, `git`, `gh` or any other local tool it needs.
3. **Post the GitHub review directly.** The agent approves good changes with `gh pr review --approve` or leaves feedback with `gh pr review --comment` (or `--request-changes`).
4. **Clean up.** Deletes the temporary checkout folder as soon as the agent exits while streaming live output lines over `IObservable<string>`.

## Library usage with ReactiveUI.Primitives and Refit

```csharp
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;

var runner = new SystemProcessRunner();
using var settingsStore = new ReviewerSettingsStore(
    ReviewerSettings.Default with
    {
        AllowedOwners = ["reactiveui", "glennawatson"],
        LocalLocations = [new("glennawatson", "/home/you/source/glennawatson")],
        Agent = AgentSettings.Default with { Kind = AgentKind.ClaudeCode },
    },
    filePath: null);

var (gitHubApi, httpClient) = GitHubClientHelpers.CreateClient(
    new SocketsHttpHandler(),
    ct => GitHubClientHelpers.ResolveTokenAsync(settingsStore.Current, runner, ct));
using var ownedClient = httpClient;
using var index = new RepositoryIndex(gitHubApi, settingsStore, runner);
using var dispatcher = new PullRequestReviewDispatcher(settingsStore, runner);

await index.SyncAsync(CancellationToken.None);

var run = dispatcher.Dispatch(new PullRequestTarget("reactiveui", "ReactiveUI", 412));
using var subscription = run.OutputLines.Subscribe(Console.WriteLine);
await run.Completion;
```

## ReactiveUI Blazor Studio and Admin Mode

`PullRequestReviewer.Web` is built on `ReactiveUI`, `ReactiveUI.Blazor`, `ReactiveUI.Primitives`, `ReactiveUI.SourceGenerators` and `ReactiveUI.Binding`:

- **Review Studio (`/`).** Debounced repository typeahead (`CreateTypeaheadStream` with prefix, substring and camelCase initials such as `hpl` for `HyperPDFLibrary`), open pull request list, direct `owner/repo#42` or GitHub PR URL input, `ReactiveCommand` actions, and live streaming terminal output.
- **Admin Mode (`/admin`, localhost owner only).** Manage allowed GitHub organisations and personal usernames, map local checkout folders, choose the coding CLI and model, authorize tunnel CLIs, start or stop external sharing, and mint or revoke reusable collaborator invite links.
- **Tunnel providers (`ITunnelProvider`).** Built-in providers cover Cloudflare Quick and Named Tunnels (`cloudflared`), Ngrok persistent free domains and OAuth (`ngrok`), Microsoft Dev Tunnels (`devtunnel`), Tailscale Serve and Funnel (`tailscale`), and manual external reverse proxies.
- **Localhost vs tunnel isolation.** Direct loopback connections get full Review Studio and Admin Mode access. Tunneled requests carrying forwarding headers (`Cf-Connecting-Ip`, `X-Forwarded-*`, `Forwarded`, `X-Tunnel-Authorization`) sign in once via a reusable SHA-256 hashed collaborator link (`/invite/prr_...`) to store a long-lived HTTP-only session cookie (`prr_session`) or pass `Authorization: Bearer prr_...`, and can never open `/admin` or `/api/admin/*`.

## Run in a container

```sh
docker compose up --build
```

`compose.yaml` binds `127.0.0.1:5180:5180` on the host and persists settings in a named volume.

## Build and test

Install the .NET 11 SDK and .NET 10 runtime to build and test both target frameworks:

```sh
cd src
dotnet build PullRequestReviewer.slnx -c Release
dotnet test --project tests/PullRequestReviewer.Tests/PullRequestReviewer.Tests.csproj -c Release
```

To package a self-contained release archive in `artifacts/archives/`:

```sh
dotnet run --file src/tools/Publish.cs -- linux-x64
```

See [CONTRIBUTING.md](CONTRIBUTING.md) for bug reports and pull request guidelines.

## Licence

PullRequestReviewer is [MIT licensed](LICENSE). Third-party notices are listed in [LICENSE_THIRDPARTY](LICENSE_THIRDPARTY).
