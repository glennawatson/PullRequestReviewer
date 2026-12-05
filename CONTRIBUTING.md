# Contributing to PullRequestReviewer

## Where to find things

- [README](README.md): overview of the library, ReactiveUI Blazor Server studio, Admin Mode and tunnel providers.
- [NuGet package](https://www.nuget.org/packages/PullRequestReviewer): `PullRequestReviewer` core library.
- [Releases](https://github.com/glennawatson/PullRequestReviewer/releases): release notes and self-contained archives.

## Report a bug or request a feature

Include the package or commit version, your operating system, the coding CLI or tunnel provider involved, and minimal reproduction steps. [Open an issue](https://github.com/glennawatson/PullRequestReviewer/issues/new/choose).

Report suspected security vulnerabilities privately per [SECURITY.md](SECURITY.md).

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
