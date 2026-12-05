// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Globalization;
using System.Net.Mail;
using PullRequestReviewer.Agents;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tunnels;

namespace PullRequestReviewer.Configuration;

/// <summary>Checks every value the owner can type into <see cref="ReviewerSettings"/> before it is saved or used.</summary>
public static class ReviewerSettingsValidator
{
    /// <summary>Longest path accepted for a folder or program.</summary>
    private const int MaxPathChars = 4096;

    /// <summary>Longest model name accepted.</summary>
    private const int MaxModelChars = 200;

    /// <summary>Most entries accepted in one list, such as owners or emails.</summary>
    private const int MaxListEntries = 500;

    /// <summary>Most extra agent options accepted.</summary>
    private const int MaxExtraArguments = 32;

    /// <summary>Longest single extra agent option accepted.</summary>
    private const int MaxExtraArgumentChars = 500;

    /// <summary>Longest review guidance accepted.</summary>
    private const int MaxInstructionChars = 4000;

    /// <summary>Longest time limit for one review, in minutes (one day).</summary>
    private const int MaxTimeoutMinutes = 1440;

    /// <summary>Largest spending limit for one review, in US dollars.</summary>
    private const decimal MaxBudgetUsd = 10_000M;

    /// <summary>Smallest spending limit for one review, in US dollars.</summary>
    private const decimal MinBudgetUsd = 0.01M;

    /// <summary>Highest TCP port.</summary>
    private const int MaxPort = 65_535;

    /// <summary>Longest access token accepted.</summary>
    private const int MaxTokenChars = 8192;

    /// <summary>Sign-in providers ngrok's <c>--oauth</c> option accepts.</summary>
    private static readonly string[] NgrokOAuthProviders = ["amazon", "facebook", "github", "gitlab", "google", "linkedin", "microsoft", "twitch"];

    /// <summary>Punctuation allowed in model names, such as <c>claude-sonnet-5-5[1m]</c> or <c>openai/gpt-oss:20b</c>.</summary>
    private static readonly SearchValues<char> ModelPunctuation = SearchValues.Create("._-:/@[]");

    /// <summary>Gets the sign-in providers ngrok accepts.</summary>
    public static IReadOnlyList<string> SupportedNgrokOAuthProviders => NgrokOAuthProviders;

    /// <summary>Throws when any value in <paramref name="settings"/> is unsafe or invalid.</summary>
    /// <param name="settings">Settings to check.</param>
    /// <exception cref="ArgumentException">Thrown with a plain description of the first problem found.</exception>
    public static void Validate(ReviewerSettings settings)
    {
        if (DescribeProblem(settings) is { } problem)
        {
            throw new ArgumentException(problem, nameof(settings));
        }
    }

    /// <summary>Describes the first unsafe or invalid value in <paramref name="settings"/>.</summary>
    /// <param name="settings">Settings to check.</param>
    /// <returns>A plain sentence describing the problem, or <see langword="null"/> when every value is valid.</returns>
    public static string? DescribeProblem(ReviewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return DescribeAccessProblem(settings)
            ?? DescribeLocalFolderProblem(settings.LocalLocations)
            ?? DescribeAgentProblem(settings.Agent)
            ?? DescribeTunnelProblem(settings.Tunnel);
    }

    /// <summary>Describes a problem with a local checkout folder, as typed into Admin.</summary>
    /// <param name="target">Owner or <c>owner/repo</c> the folder serves.</param>
    /// <param name="directoryPath">Folder path.</param>
    /// <returns>The problem, or <see langword="null"/> when the folder is valid.</returns>
    public static string? DescribeLocalFolderProblem(string? target, string? directoryPath)
    {
        if (!IsOwnerOrRepository(target))
        {
            return "Enter the owner or owner/repo that the local folder holds, for example reactiveui or reactiveui/ReactiveUI.";
        }

        if (DescribePathProblem(directoryPath, "The local folder") is { } problem)
        {
            return problem;
        }

        return Directory.Exists(directoryPath!.Trim()) ? null : $"The local folder {directoryPath.Trim()} does not exist.";
    }

    /// <summary>Describes a problem with an absolute local path: control characters, relative or drive-relative paths, network shares and device paths are refused.</summary>
    /// <param name="path">Path text.</param>
    /// <param name="label">What the path is, for the message.</param>
    /// <returns>The problem, or <see langword="null"/> when the path is a valid local absolute path.</returns>
    internal static string? DescribePathProblem(string? path, string label)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return $"{label} needs a full path.";
        }

        var trimmed = path.Trim();
        if (trimmed.Length > MaxPathChars || HasControlCharacter(trimmed) || trimmed.AsSpan().IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return $"{label} contains characters that are not allowed in a path.";
        }

        // Network shares (\\server\share) and device paths (\\?\, \\.\) could reach other machines or raw devices.
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return $"{label} must be on this computer, not a network share or device path.";
        }

        // IsPathFullyQualified refuses "C:folder", which Windows reads relative to the current folder on drive C.
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return $"{label} must be a full path, such as /home/me/src or C:\\src.";
        }

        return AgentContainerCommand.StripDrivePrefix(trimmed, OperatingSystem.IsWindows()).Contains(':', StringComparison.Ordinal)
            ? $"{label} can only use ':' after a drive letter."
            : null;
    }

    /// <summary>Checks whether <paramref name="text"/> holds a control character other than tab, carriage return or line feed.</summary>
    /// <param name="text">Text to check.</param>
    /// <param name="allowLineBreaks">Whether tabs and line breaks are allowed.</param>
    /// <returns><see langword="true"/> when a disallowed control character is present.</returns>
    internal static bool HasControlCharacter(string text, bool allowLineBreaks = false)
    {
        foreach (var ch in text)
        {
            if (char.IsControl(ch) && !(allowLineBreaks && ch is '\n' or '\r' or '\t'))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Describes a problem with the ports, owners, repositories and GitHub token.</summary>
    /// <param name="settings">Settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeAccessProblem(ReviewerSettings settings) =>
        DescribePortProblem(settings)
            ?? DescribeAllowListProblem(settings)
            ?? (settings.GitHubToken is { } token && !IsTokenText(token, allowBase64: false)
                ? "The GitHub token contains characters that a GitHub token never has."
                : null);

    /// <summary>Describes a problem with the owner and collaborator ports.</summary>
    /// <param name="settings">Settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribePortProblem(ReviewerSettings settings)
    {
        // The owner port stops one short of the top, because the collaborator port moves up by one when the two clash.
        if (settings.ListenPort is < 0 or >= MaxPort || settings.GuestListenPort is < 0 or > MaxPort)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Ports must be between 1 and {MaxPort - 1}, or 0 for the default.");
        }

        return settings.ListenPort > 0 && settings.ListenPort == settings.GuestListenPort
            ? "The owner port and the collaborator port must be different."
            : null;
    }

    /// <summary>Describes a problem with the allowed owners and repositories.</summary>
    /// <param name="settings">Settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeAllowListProblem(ReviewerSettings settings)
    {
        if (settings.AllowedOwners.Count > MaxListEntries || settings.RepositoryAllowList.Count > MaxListEntries)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Add at most {MaxListEntries} owners and {MaxListEntries} repositories.");
        }

        foreach (var owner in settings.AllowedOwners)
        {
            if (!PullRequestTarget.IsValidSegment(owner?.Trim()))
            {
                return $"'{owner}' is not a valid GitHub user or organisation name.";
            }
        }

        foreach (var repository in settings.RepositoryAllowList)
        {
            if (!RepositoryMatcher.TryParseRepositorySlug(repository, out _, out _))
            {
                return $"'{repository}' is not a valid owner/repo.";
            }
        }

        return null;
    }

    /// <summary>Describes a problem with any local checkout folder.</summary>
    /// <param name="locations">Local folders.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeLocalFolderProblem(IReadOnlyList<LocalRepoLocation> locations)
    {
        if (locations.Count > MaxListEntries)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Add at most {MaxListEntries} local folders.");
        }

        foreach (var location in locations)
        {
            if (DescribeLocalFolderProblem(location.Target, location.DirectoryPath) is { } problem)
            {
                return problem;
            }
        }

        return null;
    }

    /// <summary>Describes a problem with the coding agent settings.</summary>
    /// <param name="agent">Agent settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeAgentProblem(AgentSettings agent) =>
        DescribeAgentChoiceProblem(agent)
            ?? DescribeAgentLimitProblem(agent)
            ?? DescribeLocalModelProblem(agent.LocalModelProvider)
            ?? DescribeExtraArgumentProblem(agent.ExtraArguments)
            ?? DescribeExecutableProblem(agent.ExecutablePath, agent.RunsInContainer)
            ?? DescribeContainerProblem(agent.Container);

    /// <summary>Describes a problem with the agent, effort and model choices.</summary>
    /// <param name="agent">Agent settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeAgentChoiceProblem(AgentSettings agent)
    {
        if (!Enum.IsDefined(agent.Kind) || !Enum.IsDefined(agent.Effort))
        {
            return "Choose a coding agent and an effort level from the lists.";
        }

        return !IsModelName(agent.Model, allowList: false) || !IsModelName(agent.FallbackModel, allowList: true)
            ? "Model names can only use letters, digits and . _ - : / @ [ ], and cannot start with '-'."
            : null;
    }

    /// <summary>Describes a problem with the time limit, spending limit and review guidance.</summary>
    /// <param name="agent">Agent settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeAgentLimitProblem(AgentSettings agent)
    {
        if (agent.TimeoutMinutes is < 1 or > MaxTimeoutMinutes)
        {
            return string.Create(CultureInfo.InvariantCulture, $"The time limit must be between 1 and {MaxTimeoutMinutes} minutes.");
        }

        if (agent.MaxBudgetUsd is { } budget && budget is < MinBudgetUsd or > MaxBudgetUsd)
        {
            return string.Create(CultureInfo.InvariantCulture, $"The spending limit must be between {MinBudgetUsd} and {MaxBudgetUsd} US dollars.");
        }

        return agent.ReviewInstructions is { } instructions
            && (instructions.Length > MaxInstructionChars || HasControlCharacter(instructions, allowLineBreaks: true))
            ? string.Create(CultureInfo.InvariantCulture, $"Review guidance must be plain text of at most {MaxInstructionChars} characters.")
            : null;
    }

    /// <summary>Describes a problem with the local model provider.</summary>
    /// <param name="provider">Provider name.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeLocalModelProblem(string? provider)
    {
        try
        {
            _ = AgentOptionValues.RequireLocalModelProvider(provider);
            return null;
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Describes a problem with the extra agent options.</summary>
    /// <param name="extraArguments">Extra options.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeExtraArgumentProblem(IReadOnlyList<string> extraArguments)
    {
        if (extraArguments.Count > MaxExtraArguments)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Add at most {MaxExtraArguments} extra agent options.");
        }

        foreach (var argument in extraArguments)
        {
            if (argument is null || argument.Length > MaxExtraArgumentChars || HasControlCharacter(argument))
            {
                return string.Create(CultureInfo.InvariantCulture, $"Each extra agent option must be one line of at most {MaxExtraArgumentChars} characters.");
            }
        }

        return null;
    }

    /// <summary>Describes a problem with the agent program: a bare name such as <c>claude</c>, or a full path that exists on this computer.</summary>
    /// <param name="executablePath">Program name or path.</param>
    /// <param name="runsInContainer">Whether the program runs inside a container, where host files do not apply.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeExecutableProblem(string? executablePath, bool runsInContainer)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return null;
        }

        var trimmed = executablePath.Trim();
        if (IsProgramName(trimmed))
        {
            return null;
        }

        if (DescribePathProblem(trimmed, "The agent program") is { } problem)
        {
            return problem;
        }

        // Inside a container the path refers to the image, so it cannot be checked on this computer.
        return runsInContainer || File.Exists(trimmed) ? null : $"The agent program {trimmed} does not exist.";
    }

    /// <summary>Describes a problem with the review sandbox settings when the sandbox is on.</summary>
    /// <param name="container">Container settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeContainerProblem(AgentContainerSettings? container)
    {
        if (container is not { Enabled: true })
        {
            return null;
        }

        try
        {
            AgentContainerCommand.Validate(container);
            return null;
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Describes a problem with the tunnel settings.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeTunnelProblem(TunnelSettings tunnel) =>
        DescribeTunnelAddressProblem(tunnel)
            ?? DescribeTunnelAccountProblem(tunnel)
            ?? DescribeTunnelTokenProblem(tunnel)
            ?? DescribeEmailProblem(tunnel.CloudflareAllowedEmails);

    /// <summary>Describes a problem with the tunnel choice, public URL and ngrok domain.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeTunnelAddressProblem(TunnelSettings tunnel)
    {
        if (!Enum.IsDefined(tunnel.Provider) || !Enum.IsDefined(tunnel.DevTunnelAuth))
        {
            return "Choose a tunnel and a sign-in mode from the lists.";
        }

        if (!string.IsNullOrWhiteSpace(tunnel.PublicBaseUrl) && !IsPublicHttpsUrl(tunnel.PublicBaseUrl, allowLoopbackHttp: true))
        {
            return "The public URL must be a plain https:// address, such as https://reviews.example.com, without a user name, query or fragment.";
        }

        return !string.IsNullOrWhiteSpace(tunnel.NgrokDomain) && !IsPublicHttpsUrl(tunnel.NgrokDomain, allowLoopbackHttp: false)
            ? "The ngrok domain must be a host name such as reviews.ngrok.app."
            : null;
    }

    /// <summary>Describes a problem with the ngrok sign-in provider and the Dev Tunnels organisation.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeTunnelAccountProblem(TunnelSettings tunnel)
    {
        if (!string.IsNullOrWhiteSpace(tunnel.NgrokOAuthProvider) && !ContainsIgnoreCase(NgrokOAuthProviders, tunnel.NgrokOAuthProvider.Trim()))
        {
            return $"ngrok sign-in must be one of {string.Join(", ", NgrokOAuthProviders)}.";
        }

        return !string.IsNullOrWhiteSpace(tunnel.DevTunnelOrganization) && !PullRequestTarget.IsValidSegment(tunnel.DevTunnelOrganization.Trim())
            ? "The Dev Tunnels organisation must be a GitHub organisation name."
            : null;
    }

    /// <summary>Describes a problem with the Cloudflare and ngrok tokens.</summary>
    /// <param name="tunnel">Tunnel settings.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeTunnelTokenProblem(TunnelSettings tunnel)
    {
        if (tunnel.CloudflareTunnelToken is { } cloudflareToken && !IsTokenText(cloudflareToken, allowBase64: true))
        {
            return "The Cloudflare tunnel token contains characters that a token never has.";
        }

        return tunnel.NgrokAuthToken is { } ngrokToken && !IsTokenText(ngrokToken, allowBase64: false)
            ? "The ngrok token contains characters that a token never has."
            : null;
    }

    /// <summary>Describes a problem with the allowed sign-in emails.</summary>
    /// <param name="emails">Emails.</param>
    /// <returns>The problem, or <see langword="null"/>.</returns>
    private static string? DescribeEmailProblem(IReadOnlyList<string> emails)
    {
        if (emails.Count > MaxListEntries)
        {
            return string.Create(CultureInfo.InvariantCulture, $"Add at most {MaxListEntries} allowed emails.");
        }

        foreach (var email in emails)
        {
            var trimmed = email?.Trim();
            if (string.IsNullOrEmpty(trimmed)
                || trimmed.StartsWith('-')
                || HasControlCharacter(trimmed)
                || !MailAddress.TryCreate(trimmed, out var address)
                || !string.Equals(address.Address, trimmed, StringComparison.Ordinal))
            {
                return $"'{email}' is not a valid email address.";
            }
        }

        return null;
    }

    /// <summary>Checks whether <paramref name="value"/> is a GitHub owner or <c>owner/repo</c>.</summary>
    /// <param name="value">Text.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    private static bool IsOwnerOrRepository(string? value)
    {
        var trimmed = value?.Trim();
        return PullRequestTarget.IsValidSegment(trimmed) || RepositoryMatcher.TryParseRepositorySlug(trimmed, out _, out _);
    }

    /// <summary>Checks whether <paramref name="value"/> is an https URL with a host and nothing else that could change where it goes.</summary>
    /// <param name="value">URL, or a host name that https:// is added to.</param>
    /// <param name="allowLoopbackHttp">Whether plain http is allowed for this computer, for testing.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    private static bool IsPublicHttpsUrl(string value, bool allowLoopbackHttp)
    {
        // A bare host gets https:// added when parsed, so any other scheme must be refused here or "ftp://host"
        // would quietly become https://ftp//host.
        if (HasControlCharacter(value) || HasOtherScheme(value.Trim()) || TunnelSessionHelpers.TryParseConfiguredUri(value) is not { } uri)
        {
            return false;
        }

        var schemeAllowed = uri.Scheme == Uri.UriSchemeHttps || (allowLoopbackHttp && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
        return schemeAllowed && IsPlainAddress(uri);
    }

    /// <summary>Checks whether <paramref name="value"/> names a scheme other than http or https.</summary>
    /// <param name="value">Trimmed URL text.</param>
    /// <returns><see langword="true"/> for text such as <c>ftp://host</c>.</returns>
    private static bool HasOtherScheme(string value) =>
        value.Contains("://", StringComparison.Ordinal)
            && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether <paramref name="uri"/> names a host with no user name, query, fragment or spaces.</summary>
    /// <param name="uri">Absolute URL.</param>
    /// <returns><see langword="true"/> when plain.</returns>
    private static bool IsPlainAddress(Uri uri) =>
        uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6
            && uri.UserInfo.Length == 0
            && uri.Query.Length == 0
            && uri.Fragment.Length == 0
            && !uri.OriginalString.Contains(' ', StringComparison.Ordinal);

    /// <summary>Checks whether <paramref name="value"/> is a model name, or a comma-separated list of them.</summary>
    /// <param name="value">Model text.</param>
    /// <param name="allowList">Whether commas between names are allowed.</param>
    /// <returns><see langword="true"/> when blank or valid.</returns>
    private static bool IsModelName(string? value, bool allowList)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var trimmed = value.Trim();
        if (trimmed.Length > MaxModelChars || trimmed.StartsWith('-'))
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!IsModelChar(ch, allowList))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether <paramref name="ch"/> can appear in a model name.</summary>
    /// <param name="ch">Character.</param>
    /// <param name="allowList">Whether a comma between names is allowed.</param>
    /// <returns><see langword="true"/> when allowed.</returns>
    private static bool IsModelChar(char ch, bool allowList) =>
        char.IsAsciiLetterOrDigit(ch) || ModelPunctuation.Contains(ch) || (allowList && ch == ',');

    /// <summary>Checks whether <paramref name="value"/> is a bare program name such as <c>claude</c> or <c>codex.exe</c>.</summary>
    /// <param name="value">Program text.</param>
    /// <returns><see langword="true"/> when it is a bare name.</returns>
    private static bool IsProgramName(string value)
    {
        if (value.Length > MaxModelChars || value[0] is '-' or '.')
        {
            return false;
        }

        foreach (var ch in value)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether <paramref name="value"/> only holds characters an access token uses.</summary>
    /// <param name="value">Token text.</param>
    /// <param name="allowBase64">Whether base64 characters <c>+ / =</c> are allowed.</param>
    /// <returns><see langword="true"/> when blank or valid.</returns>
    private static bool IsTokenText(string value, bool allowBase64)
    {
        var trimmed = value.Trim();
        if (trimmed.Length > MaxTokenChars)
        {
            return false;
        }

        foreach (var ch in trimmed)
        {
            if (!char.IsAsciiLetterOrDigit(ch) && ch is not ('_' or '-') && !(allowBase64 && ch is '+' or '/' or '='))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks whether <paramref name="values"/> holds <paramref name="value"/>, ignoring case.</summary>
    /// <param name="values">Allowed values.</param>
    /// <param name="value">Value.</param>
    /// <returns><see langword="true"/> when found.</returns>
    private static bool ContainsIgnoreCase(string[] values, string value)
    {
        foreach (var candidate in values)
        {
            if (string.Equals(candidate, value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
