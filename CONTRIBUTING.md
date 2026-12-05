# Contributing to PullRequestReviewer

## Where to find things

- [README](https://github.com/glennawatson/PullRequestReviewer#readme): what the library, web host and C# WebAssembly studio do, with usage examples.
- [NuGet package](https://www.nuget.org/packages/PullRequestReviewer): `PullRequestReviewer` reusable review, catalog, tunnel and Refit client library.
- [Releases](https://github.com/glennawatson/PullRequestReviewer/releases): version notes for each release.
- [Discussions](https://github.com/glennawatson/PullRequestReviewer/discussions): questions, ideas and help with configuring local agents and tunnels.

## Report a bug or request a feature

For a bug, include the package or commit version, your operating system, the CLI agent or tunnel provider involved, and the smallest reproduction steps. Describe what you expected and what happened. For a feature request, describe the workflow you want to support and give an example of the expected behaviour. [Open a bug report or feature request](https://github.com/glennawatson/PullRequestReviewer/issues/new/choose).

If you suspect a security vulnerability, report it privately. [Security policy](SECURITY.md).

## Build and test

Install the .NET 11 SDK and the .NET 10 runtime to build and test both target frameworks. Start in the root of your checkout.

```sh
cd src
dotnet build PullRequestReviewer.slnx -c Release
dotnet test --project tests/PullRequestReviewer.Tests/PullRequestReviewer.Tests.csproj -c Release
dotnet test --project tests/PullRequestReviewer.Web.Tests/PullRequestReviewer.Web.Tests.csproj -c Release
```

To verify the self-contained Native AOT host and Blazor WebAssembly bundle from the repository root:

```sh
dotnet run --file src/tools/Publish.cs -- linux-x64
```

Add automated tests for new functionality. For a bug fix, add or extend a test that reproduces the reported behaviour and passes with the fix. Keep library tests in [PullRequestReviewer.Tests](src/tests/PullRequestReviewer.Tests) and Minimal API or ViewModel tests in [PullRequestReviewer.Web.Tests](src/tests/PullRequestReviewer.Web.Tests).

## Submit a pull request

1. Fork the repository and create a branch from `main`.
2. Keep the change focused and follow the repository's [editor settings](.editorconfig) without weakening any analyzer rule. If the change affects a public API, update the relevant usage example in [README.md](README.md).
3. Open a pull request against `main`. Describe what changes for callers, link any related issue, and list the build and test checks you ran.
