// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.RegularExpressions;
using PullRequestReviewer.GitHub;

namespace PullRequestReviewer.Dependencies;

/// <summary>Detects NuGet, npm, .NET SDK and GitHub Actions version updates from pull request metadata and unified diffs.</summary>
public static partial class DependencyChangeDetector
{
    /// <summary>Minimum unified diff line length containing a prefix and payload.</summary>
    private const int MinDiffLineLength = 2;

    /// <summary>Suffix identifying MSBuild version properties in Central Package Management.</summary>
    private const string VersionPropertySuffix = "Version";

    /// <summary>MSBuild variable interpolation prefix.</summary>
    private const string MsBuildVariablePrefix = "$(";

    /// <summary>Parses a single manifest diff line into a package identifier and version string.</summary>
    /// <param name="line">Diff line text without prefix.</param>
    /// <param name="packageId">Extracted package identifier.</param>
    /// <param name="versionValue">Extracted version text.</param>
    /// <returns><see langword="true"/> when matched; otherwise, <see langword="false"/>.</returns>
    private delegate bool TryParseManifestLine(string line, out string packageId, out string versionValue);

    /// <summary>Analyzes pull request metadata and file diffs to extract concrete dependency transitions.</summary>
    /// <param name="pullRequest">The pull request metadata.</param>
    /// <param name="files">The changed file entries and unified diff patches.</param>
    /// <returns>The structured dependency detection summary.</returns>
    public static DependencyDetectionSummary Analyze(
        GitHubPullRequestDetail pullRequest,
        IReadOnlyList<GitHubPullRequestFile> files)
    {
        ArgumentNullException.ThrowIfNull(pullRequest);
        ArgumentNullException.ThrowIfNull(files);

        var changes = CollectUniquePatchChanges(files);
        var metadataReason = MatchAutomationMetadata(pullRequest, files);

        if (changes.Count > 0)
        {
            var reason = metadataReason is not null
                ? $"{metadataReason}; extracted {changes.Count} dependency update(s) from diff."
                : $"Extracted {changes.Count} dependency update(s) from manifest diffs.";
            return new(true, reason, changes);
        }

        return metadataReason is not null
            ? new(true, metadataReason, [])
            : new(false, "No dependency manifest changes or dependency bot metadata detected.", []);
    }

    /// <summary>Extracts deduplicated dependency changes from every modified file patch.</summary>
    /// <param name="files">Input files value.</param>
    /// <returns>Computed result value.</returns>
    private static List<DependencyChange> CollectUniquePatchChanges(IReadOnlyList<GitHubPullRequestFile> files)
    {
        var changes = new List<DependencyChange>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            if (string.IsNullOrWhiteSpace(file.Patch))
            {
                continue;
            }

            foreach (var item in ExtractFromFilePatch(file.FileName, file.Patch))
            {
                var key = $"{item.Ecosystem}|{item.Name}|{item.PreviousVersion}|{item.NewVersion}|{item.SourceFile}";
                if (seen.Add(key))
                {
                    changes.Add(item);
                }
            }
        }

        return changes;
    }

    /// <summary>Dispatches a single file patch to its matching manifest line parser.</summary>
    /// <param name="fileName">Input file name value.</param>
    /// <param name="patch">Input patch value.</param>
    /// <returns>Computed result value.</returns>
    private static List<DependencyChange> ExtractFromFilePatch(string fileName, string patch)
    {
        var normalizedPath = fileName.Replace('\\', '/');
        if (IsMsBuildPackageFile(normalizedPath))
        {
            return ParseChangedPairs(normalizedPath, patch, DependencyEcosystem.NuGet, TryMatchMsBuildPackageLine);
        }

        if (normalizedPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return ParseChangedPairs(normalizedPath, patch, DependencyEcosystem.NuGet, TryMatchFileBasedDirectiveLine);
        }

        if (normalizedPath.EndsWith("global.json", StringComparison.OrdinalIgnoreCase))
        {
            return ParseChangedPairs(normalizedPath, patch, DependencyEcosystem.DotNetSdk, TryMatchGlobalJsonSdkLine);
        }

        if (normalizedPath.EndsWith("package.json", StringComparison.OrdinalIgnoreCase))
        {
            return ParseChangedPairs(normalizedPath, patch, DependencyEcosystem.Npm, TryMatchNpmDependencyLine);
        }

        return IsWorkflowYaml(normalizedPath)
            ? ParseChangedPairs(normalizedPath, patch, DependencyEcosystem.GitHubActions, TryMatchGitHubActionUsesLine)
            : [];
    }

    /// <summary>Checks whether <paramref name="path"/> is a GitHub Actions workflow YAML file.</summary>
    /// <param name="path">Input path value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsWorkflowYaml(string path) =>
        path.StartsWith(".github/workflows/", StringComparison.OrdinalIgnoreCase)
        && (path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase));

    /// <summary>Pairs removed and added manifest lines within a unified diff into <see cref="DependencyChange"/> items.</summary>
    /// <param name="filePath">Input file path value.</param>
    /// <param name="patch">Input patch value.</param>
    /// <param name="ecosystem">Input ecosystem value.</param>
    /// <param name="parser">Input parser value.</param>
    /// <returns>Computed result value.</returns>
    private static List<DependencyChange> ParseChangedPairs(
        string filePath,
        string patch,
        DependencyEcosystem ecosystem,
        TryParseManifestLine parser)
    {
        var removed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var added = new List<(string Name, string Version)>();

        foreach (var rawLine in patch.AsSpan().EnumerateLines())
        {
            if (!TryClassifyDiffLine(rawLine, out var isAddition, out var content)
                || !parser(content, out var packageId, out var versionValue))
            {
                continue;
            }

            if (isAddition)
            {
                added.Add((packageId, versionValue));
            }
            else
            {
                removed[packageId] = versionValue;
            }
        }

        var results = new List<DependencyChange>();
        foreach (var (packageId, newVersion) in added)
        {
            _ = removed.TryGetValue(packageId, out var previousVersion);
            if (!string.Equals(previousVersion, newVersion, StringComparison.Ordinal))
            {
                results.Add(new(ecosystem, packageId, previousVersion, newVersion, filePath));
            }
        }

        return results;
    }

    /// <summary>Extracts the trimmed payload from a unified diff <c>+</c> or <c>-</c> content line.</summary>
    /// <param name="rawLine">Input raw line value.</param>
    /// <param name="isAddition"><see langword="true"/> to enable is addition; otherwise, <see langword="false"/>.</param>
    /// <param name="content">Input content value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryClassifyDiffLine(ReadOnlySpan<char> rawLine, out bool isAddition, out string content)
    {
        isAddition = false;
        content = string.Empty;

        if (rawLine.Length < MinDiffLineLength)
        {
            return false;
        }

        var prefix = rawLine[0];
        if (prefix is not ('+' or '-')
            || rawLine.StartsWith("+++", StringComparison.Ordinal)
            || rawLine.StartsWith("---", StringComparison.Ordinal))
        {
            return false;
        }

        isAddition = prefix == '+';
        content = rawLine[1..].Trim().ToString();
        return true;
    }

    /// <summary>Checks whether <paramref name="path"/> is an MSBuild project or package props file.</summary>
    /// <param name="path">Input path value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsMsBuildPackageFile(string path) =>
        path.EndsWith("Directory.Packages.props", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith("Directory.Build.props", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
        || path.EndsWith(".props", StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses a NuGet <c>PackageVersion</c>, <c>PackageReference</c> or shared version property line.</summary>
    /// <param name="line">Input line value.</param>
    /// <param name="packageId">Input package id value.</param>
    /// <param name="versionValue">Extracted version string.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchMsBuildPackageLine(string line, out string packageId, out string versionValue)
    {
        var match = MsBuildPackageElementRegex().Match(line);
        if (match.Success)
        {
            packageId = match.Groups["id"].Value.Trim();
            versionValue = match.Groups["ver"].Value.Trim();
            return !packageId.Contains(MsBuildVariablePrefix, StringComparison.Ordinal)
                && !versionValue.Contains(MsBuildVariablePrefix, StringComparison.Ordinal);
        }

        var propMatch = MsBuildVersionPropertyRegex().Match(line);
        if (propMatch.Success)
        {
            var propName = propMatch.Groups["prop"].Value;
            if (propName.EndsWith(VersionPropertySuffix, StringComparison.Ordinal)
                && propName.Length > VersionPropertySuffix.Length)
            {
                packageId = propName[..^VersionPropertySuffix.Length];
                versionValue = propMatch.Groups["ver"].Value.Trim();
                return !versionValue.Contains(MsBuildVariablePrefix, StringComparison.Ordinal);
            }
        }

        packageId = string.Empty;
        versionValue = string.Empty;
        return false;
    }

    /// <summary>Parses a file-based C# app <c>#:package</c> or <c>#:sdk</c> directive line.</summary>
    /// <param name="line">Input line value.</param>
    /// <param name="packageId">Input package id value.</param>
    /// <param name="versionValue">Extracted version string.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchFileBasedDirectiveLine(string line, out string packageId, out string versionValue)
    {
        var match = FileBasedDirectiveRegex().Match(line);
        if (match.Success)
        {
            packageId = match.Groups["id"].Value.Trim();
            versionValue = match.Groups["ver"].Value.Trim();
            return true;
        }

        packageId = string.Empty;
        versionValue = string.Empty;
        return false;
    }

    /// <summary>Parses a <c>global.json</c> SDK version property line.</summary>
    /// <param name="line">Input line value.</param>
    /// <param name="packageId">Input package id value.</param>
    /// <param name="versionValue">Extracted version string.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchGlobalJsonSdkLine(string line, out string packageId, out string versionValue)
    {
        var match = GlobalJsonVersionRegex().Match(line);
        if (match.Success)
        {
            packageId = "dotnet-sdk";
            versionValue = match.Groups["ver"].Value.Trim();
            return true;
        }

        packageId = string.Empty;
        versionValue = string.Empty;
        return false;
    }

    /// <summary>Parses a <c>package.json</c> dependency entry line.</summary>
    /// <param name="line">Input line value.</param>
    /// <param name="packageId">Input package id value.</param>
    /// <param name="versionValue">Extracted version string.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchNpmDependencyLine(string line, out string packageId, out string versionValue)
    {
        var match = NpmDependencyLineRegex().Match(line);
        if (match.Success)
        {
            var candidateName = match.Groups["name"].Value.Trim();
            var candidateVersion = match.Groups["ver"].Value.Trim();
            if (!IsNonDependencyPackageJsonField(candidateName) && LooksLikeNpmVersionSpec(candidateVersion))
            {
                packageId = candidateName;
                versionValue = candidateVersion;
                return true;
            }
        }

        packageId = string.Empty;
        versionValue = string.Empty;
        return false;
    }

    /// <summary>Checks whether a <c>package.json</c> key is top-level metadata rather than a package name.</summary>
    /// <param name="fieldName">Input field name value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool IsNonDependencyPackageJsonField(string fieldName) =>
        fieldName is "name" or "version" or "license" or "main" or "module" or "types" or "type" or "packageManager";

    /// <summary>Checks whether <paramref name="spec"/> resembles an npm semver specifier.</summary>
    /// <param name="spec">Input spec value.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool LooksLikeNpmVersionSpec(string spec)
    {
        if (string.IsNullOrWhiteSpace(spec) || spec.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        var trimmed = spec.AsSpan().TrimStart('^').TrimStart('~').TrimStart('=').TrimStart('v');
        return !trimmed.IsEmpty && char.IsAsciiDigit(trimmed[0]);
    }

    /// <summary>Parses a GitHub Actions <c>uses: owner/repo@ref</c> workflow line.</summary>
    /// <param name="line">Input line value.</param>
    /// <param name="packageId">Input package id value.</param>
    /// <param name="versionValue">Extracted version string.</param>
    /// <returns><see langword="true"/> when the check succeeds; otherwise, <see langword="false"/>.</returns>
    private static bool TryMatchGitHubActionUsesLine(string line, out string packageId, out string versionValue)
    {
        var match = GitHubActionUsesRegex().Match(line);
        if (match.Success)
        {
            var target = match.Groups["action"].Value.Trim();
            if (!target.StartsWith("./", StringComparison.Ordinal))
            {
                packageId = target;
                versionValue = match.Groups["ref"].Value.Trim();
                return true;
            }
        }

        packageId = string.Empty;
        versionValue = string.Empty;
        return false;
    }

    /// <summary>Checks labels, branch names, bot authors, titles and lock files for dependency update markers.</summary>
    /// <param name="pullRequest">Input pull request value.</param>
    /// <param name="files">Input files value.</param>
    /// <returns>Computed result value.</returns>
    private static string? MatchAutomationMetadata(
        GitHubPullRequestDetail pullRequest,
        IReadOnlyList<GitHubPullRequestFile> files)
    {
        foreach (var label in pullRequest.Labels)
        {
            if (string.Equals(label.Name, "dependencies", StringComparison.OrdinalIgnoreCase))
            {
                return "Pull request carries the 'dependencies' label";
            }
        }

        if (pullRequest.User.Login.Contains("renovate", StringComparison.OrdinalIgnoreCase)
            || pullRequest.User.Login.Contains("dependabot", StringComparison.OrdinalIgnoreCase))
        {
            return $"Pull request author is '{pullRequest.User.Login}'";
        }

        if (pullRequest.Head.Ref.StartsWith("renovate/", StringComparison.OrdinalIgnoreCase)
            || pullRequest.Head.Ref.StartsWith("dependabot/", StringComparison.OrdinalIgnoreCase))
        {
            return $"Head branch is '{pullRequest.Head.Ref}'";
        }

        var isConventionalDeps = pullRequest.Title.StartsWith("build(deps)", StringComparison.OrdinalIgnoreCase)
            || pullRequest.Title.StartsWith("chore(deps)", StringComparison.OrdinalIgnoreCase);
        return isConventionalDeps
            ? $"Pull request title matches conventional dependency commit ('{pullRequest.Title}')"
            : FindChangedLockFileReason(files);
    }

    /// <summary>Checks whether any modified file in the pull request is a package lock file.</summary>
    /// <param name="files">Input files value.</param>
    /// <returns>Computed result value.</returns>
    private static string? FindChangedLockFileReason(IReadOnlyList<GitHubPullRequestFile> files)
    {
        foreach (var file in files)
        {
            var normalized = file.FileName.Replace('\\', '/');
            if (normalized.EndsWith("packages.lock.json", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("package-lock.json", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("pnpm-lock.yaml", StringComparison.OrdinalIgnoreCase))
            {
                return $"Pull request modifies lock file '{normalized}'";
            }
        }

        return null;
    }

    /// <summary>Matches MSBuild <c>PackageVersion</c> or <c>PackageReference</c> elements.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(
        @"<(?:PackageVersion|PackageReference|GlobalPackageReference)\b[^>]*\bInclude\s*=\s*""(?<id>[^""]+)""[^>]*\bVersion(?:Override)?\s*=\s*""(?<ver>[^""]+)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex MsBuildPackageElementRegex();

    /// <summary>Matches MSBuild <c>&lt;FooVersion&gt;1.2.3&lt;/FooVersion&gt;</c> elements.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(
        @"<(?<prop>[A-Za-z0-9_]+Version)>\s*(?<ver>[0-9][A-Za-z0-9.\-+]*)\s*</\k<prop>>",
        RegexOptions.CultureInvariant)]
    private static partial Regex MsBuildVersionPropertyRegex();

    /// <summary>Matches C# file-based app <c>#:package</c> and <c>#:sdk</c> directives.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(@"^#:(?:package|sdk)\s+(?<id>[^@\s]+)@(?<ver>\S+)", RegexOptions.CultureInvariant)]
    private static partial Regex FileBasedDirectiveRegex();

    /// <summary>Matches <c>global.json</c> SDK version fields.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(
        @"""version""\s*:\s*""(?<ver>[0-9]+\.[0-9]+\.[0-9A-Za-z.\-+]*)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex GlobalJsonVersionRegex();

    /// <summary>Matches <c>package.json</c> dependency version lines.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(
        @"^""(?<name>@[a-z0-9\-._]+/[a-z0-9\-._]+|[a-z0-9\-._]+)""\s*:\s*""(?<ver>[^""]+)""",
        RegexOptions.CultureInvariant)]
    private static partial Regex NpmDependencyLineRegex();

    /// <summary>Matches GitHub Actions <c>uses: owner/repo@ref</c> lines.</summary>
    /// <returns>Computed result value.</returns>
    [GeneratedRegex(
        @"\buses:\s*['""]?(?<action>[A-Za-z0-9_.\-]+/[A-Za-z0-9_.\-/]+)@(?<ref>[A-Za-z0-9_.\-]+)['""]?",
        RegexOptions.CultureInvariant)]
    private static partial Regex GitHubActionUsesRegex();
}
