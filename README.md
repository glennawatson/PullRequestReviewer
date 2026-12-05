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

A verified AI pull request review library, Native AOT web host and C# Blazor WebAssembly studio for .NET 10 and .NET 11 on Linux, Windows and macOS. Index your GitHub organisations and personal repositories, stage dependency updates inside an isolated scratch workspace, check every claim against the pull request diff, and publish reviews under your signed-in `gh` identity. The library supports trimming and Native AOT.

The core `PullRequestReviewer` package ships the repository catalog, dependency change detector, scratch workspace manager, CLI agent runner, tunnel providers and typed Refit clients. `PullRequestReviewer.Web` and `PullRequestReviewer.Client` provide a self-hosted review studio with local Admin Mode and optional guest sharing.

## Install

```sh
dotnet add package PullRequestReviewer
```

To run the standalone review studio without building from source, download the Native AOT bundle for your platform from [GitHub releases](https://github.com/glennawatson/PullRequestReviewer/releases):

| System | Archive |
| --- | --- |
| Linux (x64 and ARM64) | `pull-request-reviewer-linux-x64.tar.gz`, `pull-request-reviewer-linux-arm64.tar.gz` |
| Windows (x64 and ARM64) | `pull-request-reviewer-win-x64.zip`, `pull-request-reviewer-win-arm64.zip` |
| macOS (Apple silicon) | `pull-request-reviewer-osx-arm64.tar.gz` |

Make sure the GitHub CLI (`gh auth login`) and at least one supported coding CLI (`claude`, `codex` or `agy`) are signed in on the host machine. Run the studio from source with:

```sh
dotnet run --project src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj -c Release -f net11.0
```

On startup, the host binds to `127.0.0.1` on two separate ports and prints a one-click owner URL (`http://127.0.0.1:5179/#owner=...`).

## Index repositories and build a typeahead stream

Configure your allowed GitHub organisations, personal accounts and local checkout folders, sync repositories with `Refit` Link-header paging and `HttpRetryHandler`, and expose a debounced `ReactiveUI.Primitives` search stream:

```csharp
using PullRequestReviewer.Catalog;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Http;
using ReactiveUI.Primitives.Signals;

var cancellationToken = CancellationToken.None;
var options = new ReviewerOptions
{
    AllowedOrganisations = ["reactiveui"],
    AllowedPersonalOwners = ["glennawatson"],
    LocalRepositoryLocations =
    [
        new("glennawatson", "/home/you/source/glennawatson"),
    ],
};

var policy = new AllowedSourcePolicy(options);
using var retryHandler = ReviewerRefitFactory.CreateGitHubRetryHandler(
    new SocketsHttpHandler(),
    maxRetries: 3,
    TimeProvider.System);
using var httpClient = new HttpClient(retryHandler)
{
    BaseAddress = ReviewerRefitFactory.GitHubApiBaseAddress,
};

var gitHubApi = ReviewerRefitFactory.CreateGitHubApi(httpClient);
using var catalog = new RepositoryCatalog(gitHubApi, policy);
catalog.UpdateConfiguration(options, policy);
await catalog.SyncAsync(hasAuthenticationToken: false, cancellationToken);

using var queries = new Signal<RepositorySearchQuery>();
using var subscription = catalog
    .CreateTypeaheadStream(queries, TimeSpan.FromMilliseconds(120))
    .Subscribe(matches =>
    {
        foreach (var repo in matches)
        {
            Console.WriteLine($"{repo.FullName} ({repo.LocalCheckoutPath ?? "remote"})");
        }
    });

queries.OnNext(new("hpl"));
```

How matching behaves:

- **Prefix and substring scoring.** Exact and prefix matches rank ahead of substring matches, and mapped local checkouts get a boost.
- **CamelCase initials.** Typing `hpl` matches `HyperPDFLibrary` and `prr` matches `PullRequestReviewer`.
- **Direct pull request jump.** `AllowedSourcePolicy.TryParseInput` accepts `owner/repo#42` shorthand and full `https://github.com/owner/repo/pull/42` URLs.

## Detect dependency updates and verify reviews

When a pull request touches dependency files (`Directory.Packages.props`, `.csproj`, `#:package` directives, `global.json`, `package.json`, GitHub Actions workflows, or Renovate and Dependabot metadata), `DependencyChangeDetector` records the changed files and `ScratchWorkspaceManager` creates a `0700` scratch workspace on disk.

```csharp
using PullRequestReviewer.Dependencies;
using PullRequestReviewer.GitHub;

var pullRequest = new GitHubPullRequestDetail
{
    Number = 42,
    Title = "build(deps): bump Refit to 17.1.0",
    Labels = [new GitHubLabel { Name = "dependencies" }],
};

GitHubPullRequestFile[] files =
[
    new()
    {
        FileName = "src/Directory.Packages.props",
        Status = "modified",
        Patch = """
            @@ -10,1 +10,1 @@
            -    <PackageVersion Include="Refit" Version="17.0.0" />
            +    <PackageVersion Include="Refit" Version="17.1.0" />
            """,
    },
];

var summary = DependencyChangeDetector.Analyze(pullRequest, files);
Console.WriteLine($"Dependency update: {summary.IsDependencyUpdate}");
foreach (var change in summary.Changes)
{
    Console.WriteLine($"  {change.Ecosystem}: {change.Name} {change.PreviousVersion} -> {change.NewVersion}");
}
```

Each review job runs five stages in `ReviewCoordinator`:

1. **Fetch pull request metadata and diff.** Loads changed files and commit SHAs via `IGitHubApi` and `gh pr diff`.
2. **Stage a scratch workspace.** Creates an isolated `0700` scratch folder with `diff/`, `dependencies/`, `notes/` and `output/` directories so the local checkout stays clean.
3. **Run the coding CLI.** Invokes `claude`, `codex`, `agy` or a custom command with workspace-scoped sandbox flags while passing `GH_TOKEN`, `GH_CONFIG_DIR` and your Git author identity so `gh` commands never stall on desktop keyring prompts.
4. **Verify claims against the diff and scratch folder.** Runs a second verification pass that checks every cited file path and line number against `gh pr diff` and confirms that updated packages were unpacked and inspected in `dependencies/`.
5. **Publish and confirm on GitHub.** Submits the verified review with `gh pr review` (`--comment`, `--approve` or `--request-changes`) and confirms publication with `gh pr view --json reviews`.

## Call a running host from another agent or CLI

External coding agents, CI jobs and command-line scripts can trigger verified reviews without opening a browser. Mint a scoped `prr_...` token in Admin Mode and call `IPullRequestReviewerApi`:

```csharp
using PullRequestReviewer.Http;
using PullRequestReviewer.Review;

var cancellationToken = CancellationToken.None;
using var httpClient = new HttpClient { BaseAddress = new Uri("https://your-name.ngrok-free.dev") };
var client = ReviewerRefitFactory.CreateReviewerApi(httpClient, bearerToken: "prr_...");

var manifest = await client.GetAgentManifestAsync(cancellationToken);
Console.WriteLine($"Connected as {manifest.CallerRole} ({manifest.CallerLabel})");

var summary = await client.RunReviewToCompletionAsync(
    new TriggerReviewRequest("glennawatson", "HyperPDFLibrary", PullNumber: 42),
    cancellationToken);

Console.WriteLine($"Stage: {summary.Stage}, Verified: {summary.VerificationPassed}");
Console.WriteLine($"Published review: {summary.PublishedReviewUrl}");
```

You can also invoke the synchronous endpoint from `curl`:

```sh
curl -sS -X POST "http://127.0.0.1:5180/api/agent/reviews/run" \
  -H "Authorization: Bearer prr_..." \
  -H "Content-Type: application/json" \
  -d '{"owner":"glennawatson","repository":"HyperPDFLibrary","pullNumber":42}'
```

## Host the Review Studio and Admin Mode

`PullRequestReviewer.Web` separates local administration from external guest traffic:

| Interface | Default binding | Purpose |
| --- | --- | --- |
| Owner Studio and Admin Mode | `127.0.0.1:5179` | Full review studio, tunnel controls, token settings, allowed repository list, local checkout mappings and security audit log. Never passed to a tunnel. |
| Guest Tunnel Target | `127.0.0.1:5180` | Scoped review studio and headless agent API exposed when you start a tunnel. Blocks `/api/admin/*` routes. |

How the host protects local administration:

- **Proxy header rejection.** `RequestOriginClassifier` checks socket endpoints, `Host` headers and reverse-proxy headers (`Cf-Connecting-Ip`, `X-Forwarded-*`, `Forwarded`, `Tailscale-User-Login`, `X-Tunnel-Authorization`). Tunneled requests cannot unlock Owner or Admin routes even when a tunnel client connects over `127.0.0.1`.
- **URL fragment credential scrubbing.** Startup owner links (`#owner=pro_...`) and guest invite links (`#invite=prr_...`) carry tokens in the URL hash so browsers do not send raw secrets in initial HTTP request lines or proxy logs. `FragmentCredentialExtractor` scrubs the address bar and redeems the token via `POST` for an `HttpOnly; SameSite=Strict` session cookie (`prs_...`).
- **Encrypted-permission local settings.** Admin Mode saves settings to `~/.config/pull-request-reviewer/owner-settings.json` with `0600` file permissions on Linux and macOS and hot-reloads changes without restarting the server.

## Share with external reviewers over a tunnel

Tunnelling is optional and off by default. Point your own external tunnel at `127.0.0.1:5180`, or start and stop a managed provider directly from **Admin Mode**:

| Provider (`TunnelProviderKind`) | Free tier | Persistent URL | Progress stream | Notes |
| --- | --- | --- | --- | --- |
| `External` | Depends on tool | Yes | SSE + `/feed` | Point any external tunnel or reverse proxy at `127.0.0.1:5180` and set `ConfiguredPublicUrl`. |
| `Cloudflared` | Yes | Named: Yes; Quick: No | Named: SSE + `/feed`; Quick: `/feed` | Zero-account Quick Tunnels (including `--allowed-mail`) and Named Tunnels. |
| `Ngrok` | Yes | Yes (free static domain) | SSE + `/feed` | Supports `--url`, `--oauth` (`github`, `microsoft`, `google`) and `--traffic-policy-file`. |
| `DevTunnel` | Yes | Yes | SSE + `/feed` | Cross-platform `devtunnel host` supporting anonymous app-auth, `--org` OAuth or private owner OAuth. |
| `TailscaleServe` / `TailscaleFunnel` | Yes | Yes | SSE + `/feed` | Private tailnet HTTPS or public Funnel HTTPS. |
| `Frp` | Self-hosted | Yes | SSE + `/feed` | Runs `frpc -c frpc.toml` for a self-hosted VPS or Pangolin setup. |
| `ReverseSsh` | Built-in OpenSSH | Yes | SSE + `/feed` | Uses `ssh -N -R` on Windows, Linux and macOS with no extra client install. |
| `ManagedRelay` | Self-hosted | Yes | `/feed` | Pure .NET `ClientWebSocket` outbound relay requiring no external tunnel binary. |

Guest authentication supports single-use SHA-256 hashed invite tokens (`GuestAuthMode.InviteToken`), PKCE S256 GitHub OAuth restricted to an allow-list of GitHub usernames (`GuestAuthMode.GitHubOAuth`), either method (`InviteOrGitHubOAuth`), or both together (`InviteAndGitHubOAuth`). Clicking **Emergency Lockdown** in Admin Mode stops any active tunnel and revokes every guest invite and session immediately.

## Run in a container

Build and run the Native AOT web host and Blazor WebAssembly studio with Docker or Podman:

```sh
docker compose up --build
```

`compose.yaml` binds ports `5179` and `5180` strictly to `127.0.0.1` on the host and mounts a dedicated scratch volume.

## Build and test

Use the .NET 11 SDK and .NET 10 runtime to build and test both target frameworks:

```sh
cd src
dotnet build PullRequestReviewer.slnx -c Release
dotnet test --project tests/PullRequestReviewer.Tests/PullRequestReviewer.Tests.csproj -c Release
dotnet test --project tests/PullRequestReviewer.Web.Tests/PullRequestReviewer.Web.Tests.csproj -c Release
```

To build a self-contained Native AOT and WebAssembly release archive in `artifacts/archives/`:

```sh
dotnet run --file src/tools/Publish.cs -- linux-x64
```

To report a bug, request a feature or submit a pull request, see the [contributor guide](CONTRIBUTING.md).

## Licence

PullRequestReviewer is [MIT licensed](https://github.com/glennawatson/PullRequestReviewer/blob/main/LICENSE). Third-party package notices are listed in [LICENSE_THIRDPARTY](LICENSE_THIRDPARTY), which ships with the NuGet package and portable studio archives.

See [GitHub releases](https://github.com/glennawatson/PullRequestReviewer/releases) for version notes, source commits, NuGet packages and portable Native AOT downloads.
