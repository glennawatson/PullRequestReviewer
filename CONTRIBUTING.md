# Contributing to PullRequestReviewer

## Where to find things

- [README](README.md): what the app does and how to use it.
- [Setup guide](docs/setup.md): container layouts, agent sign-in and network allow lists.
- [SECURITY.md](SECURITY.md): how to report a vulnerability privately.
- [Releases](https://github.com/glennawatson/PullRequestReviewer/releases): release notes and self-contained archives.

## Report a bug or request a feature

Include the release or commit version, your operating system, the coding CLI or tunnel provider involved, and minimal reproduction steps. [Open an issue](https://github.com/glennawatson/PullRequestReviewer/issues/new/choose).

Report suspected security vulnerabilities privately per [SECURITY.md](SECURITY.md).

## How it fits together

- `src/PullRequestReviewer`: the review pipeline (`PullRequestReviewDispatcher`), coding agents (`ICodingAgent`), tunnel providers (`ITunnelProvider`), invites (`InviteGate`) and the audit log (`SecurityAuditLog`).
- `src/PullRequestReviewer.Web`: the ReactiveUI Blazor Server studio. It listens on two loopback ports: the owner port (`ListenPort`, default 5180) and the collaborator port (`GuestListenPort`, default 5181). Tunnels only ever point at the collaborator port. `CallerAccessMiddleware` decides the caller's role from the local port, never from headers.
- Audit entries go through `Microsoft.Extensions.Logging` under the category `PullRequestReviewer.Audit` (JSON console, Debug and EventSource providers).

Run from source with:

```sh
dotnet run --project src/PullRequestReviewer.Web/PullRequestReviewer.Web.csproj -c Release -f net11.0
```

## Build and test

Install the .NET 11 SDK and .NET 10 runtime to build and test both target frameworks:

```sh
cd src
dotnet build PullRequestReviewer.slnx -c Release
dotnet test --project tests/PullRequestReviewer.Tests/PullRequestReviewer.Tests.csproj -c Release
```

To verify the self-contained publish archive from the repository root:

```sh
dotnet run --file src/tools/Publish.cs -- linux-x64
```

## Submit a pull request

1. Fork the repository and create a branch from `main`.
2. Keep changes focused, add TUnit tests in [PullRequestReviewer.Tests](src/tests/PullRequestReviewer.Tests), and follow [.editorconfig](.editorconfig) without weakening any analyzer rule.
3. Open a pull request against `main` describing what changed and listing the checks you ran.
