// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using CsCheck;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;
using Refit;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Fuzz tests that sync the repository index against a GitHub that answers with anything, checking only allowed repositories are listed.</summary>
[DebuggerDisplay("RepositoryIndexFuzzTests")]
public sealed class RepositoryIndexFuzzTests
{
    /// <summary>Sequences tried.</summary>
    private const long Sequences = 200;

    /// <summary>Most steps in one sequence.</summary>
    private const int MaxSteps = 6;

    /// <summary>Most answers in one script; requests cycle through them.</summary>
    private const int MaxAnswers = 6;

    /// <summary>Most repositories in an ordinary answer.</summary>
    private const int MaxRepositories = 5;

    /// <summary>Repositories in a large answer, past the 300 kept per owner.</summary>
    private const int ManyRepositories = 305;

    /// <summary>Weight of a well-formed answer against a broken one.</summary>
    private const int GoodWeight = 4;

    /// <summary>Quiet window for the typeahead stream.</summary>
    private static readonly TimeSpan QuietWindow = TimeSpan.FromMilliseconds(1);

    /// <summary>Longest one sequence may take; every answer is local, so a slower one is stuck.</summary>
    private static readonly TimeSpan SequenceLimit = TimeSpan.FromSeconds(10);

    /// <summary>Error statuses GitHub can answer with.</summary>
    private static readonly HttpStatusCode[] ErrorStatuses =
    [
        HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError,
    ];

    /// <summary>Exceptions the index may surface for a GitHub that misbehaves or a refused request.</summary>
    private static readonly Type[] Refusals =
    [
        typeof(ApiException), typeof(HttpRequestException), typeof(JsonException), typeof(UnauthorizedAccessException), typeof(ArgumentException),
        typeof(ObjectDisposedException), typeof(OperationCanceledException), typeof(InvalidOperationException),
    ];

    /// <summary>How GitHub answers one request.</summary>
    private enum AnswerKind
    {
        /// <summary>A short list, mostly owned by whoever was asked about.</summary>
        Good = 0,

        /// <summary>More repositories than the index keeps.</summary>
        Many = 1,

        /// <summary>An error status.</summary>
        Error = 2,

        /// <summary>Text that is not JSON.</summary>
        Garbage = 3,

        /// <summary>JSON missing fields the models expect.</summary>
        MissingFields = 4,

        /// <summary>The owner is a personal account, so the organisation listing is not found and the user listing answers.</summary>
        PersonalAccount = 5,
    }

    /// <summary>What one step of a sequence does.</summary>
    private enum StepKind
    {
        /// <summary>Sync the index.</summary>
        Sync = 0,

        /// <summary>List open pull requests of an allowed repository.</summary>
        PullsAllowed = 1,

        /// <summary>List open pull requests of any repository.</summary>
        PullsAny = 2,

        /// <summary>Save changed settings.</summary>
        Save = 3,

        /// <summary>Search the index.</summary>
        Search = 4,

        /// <summary>Shut the index down.</summary>
        Dispose = 5,
    }

    /// <summary>Verifies any GitHub answers and steps leave the index listing only repositories the current settings allow.</summary>
    /// <param name="cancellationToken">Test cancellation token.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RepositoryIndex_AnyAnswers_ListsOnlyAllowedRepositories(CancellationToken cancellationToken)
    {
        var answer = Gen.Select(
            Gen.Frequency((GoodWeight, Gen.Const(AnswerKind.Good)), (1, Gen.Enum<AnswerKind>())),
            Gen.Int[0, MaxRepositories],
            Gen.Int[0, ErrorStatuses.Length - 1],
            FuzzInputs.Text,
            static (kind, count, status, text) => new Answer(kind, count, ErrorStatuses[status], text));
        var steps = Gen.Select(Gen.Enum<StepKind>(), FuzzInputs.Settings, FuzzInputs.Text, static (kind, settings, text) => new Step(kind, settings, text)).Array[1, MaxSteps];

        // A listed repository GitHub no longer shows, whatever the seed. A not-found answer is not retried, so this
        // case can use the overload on the real clock.
        var gone = ReviewerSettings.Default with { AllowedRepositories = ["reactiveui/Gone"] };
        await RunSequenceAsync(gone, [new(AnswerKind.Error, 0, HttpStatusCode.NotFound, "gone")], [new(StepKind.Sync, gone, "gone")], realClock: true, cancellationToken)
            .WaitAsync(SequenceLimit, cancellationToken);
        await Gen.Select(FuzzInputs.Settings, answer.Array[1, MaxAnswers], steps).SampleAsync(
            async (settings, answers, sequence) => await RunSequenceAsync(settings, answers, sequence, realClock: false, cancellationToken).WaitAsync(SequenceLimit, cancellationToken),
            iter: Sequences);
    }

    /// <summary>Runs one sequence and checks the index after every step.</summary>
    /// <param name="settings">Starting settings.</param>
    /// <param name="answers">Answers GitHub cycles through.</param>
    /// <param name="sequence">Steps to run.</param>
    /// <param name="realClock">Whether the client retries on the real clock, through the overload that takes no clock.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous check.</returns>
    private static async Task RunSequenceAsync(ReviewerSettings settings, Answer[] answers, Step[] sequence, bool realClock, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), $"prr-index-fuzz-{Guid.NewGuid():N}.json");
        var served = 0;
        try
        {
            // One owner is always allowed, so every sync asks GitHub about at least one owner.
            using var store = new ReviewerSettingsStore(settings with { GitHubToken = "tok", AllowedOwners = [.. settings.AllowedOwners, "reactiveui"] }, path);
            using var handler = new StubHttpMessageHandler(request => Respond(request, answers[Interlocked.Increment(ref served) % answers.Length]));

            // Rate-limit and server-error answers are retried with back-off; this clock skips the waiting.
            var (api, client) = realClock
                ? GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"))
                : GitHubClientHelpers.CreateClient(handler, static _ => ValueTask.FromResult("tok"), new ImmediateTimeProvider());
            using var ownedClient = client;
            var index = new RepositoryIndex(api, store, new FakeProcessRunner());
            using (index)
            {
                var disposed = false;
                foreach (var step in sequence)
                {
                    disposed |= step.Kind == StepKind.Dispose;
                    await ApplyAsync(index, store, step, disposed, cancellationToken);
                }
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Applies one step, accepting a clean refusal, then checks the listed repositories.</summary>
    /// <param name="index">Index under test.</param>
    /// <param name="store">Settings store.</param>
    /// <param name="step">Step to apply.</param>
    /// <param name="disposed">Whether the index has been shut down, after which it no longer lists repositories.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the step has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the index lists a repository the settings do not allow.</exception>
    private static async Task ApplyAsync(RepositoryIndex index, ReviewerSettingsStore store, Step step, bool disposed, CancellationToken cancellationToken)
    {
        try
        {
            await RunStepAsync(index, store, step, cancellationToken);
        }
        catch (Exception ex) when (Array.Exists(Refusals, t => t.IsInstanceOfType(ex)))
        {
            // GitHub errors, refused repositories and a closed index are expected outcomes.
        }

        if (disposed)
        {
            return;
        }

        foreach (var repo in index.Current)
        {
            if (!store.Current.IsRepositoryAllowed(repo.Owner.Login, repo.Name))
            {
                throw new InvalidDataException($"Index lists {repo.FullName}, which the settings do not allow");
            }
        }
    }

    /// <summary>Runs one step.</summary>
    /// <param name="index">Index under test.</param>
    /// <param name="store">Settings store.</param>
    /// <param name="step">Step to run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the step has run.</returns>
    private static async Task RunStepAsync(RepositoryIndex index, ReviewerSettingsStore store, Step step, CancellationToken cancellationToken)
    {
        switch (step.Kind)
        {
            case StepKind.Sync:
            {
                _ = await index.SyncAsync(cancellationToken);
                break;
            }

            case StepKind.PullsAllowed:
            {
                var owner = store.Current.AllowedOwners.Count > 0 ? store.Current.AllowedOwners[0] : step.Text;
                _ = await index.GetOpenPullRequestsAsync(owner, step.Text, cancellationToken);
                break;
            }

            case StepKind.PullsAny:
            {
                _ = await index.GetOpenPullRequestsAsync(step.Text, step.Text, cancellationToken);
                break;
            }

            case StepKind.Save:
            {
                _ = await store.SaveAsync(step.Settings with { GitHubToken = "tok" }, cancellationToken);
                break;
            }

            case StepKind.Search:
            {
                using var queries = new BehaviorSignal<(string Query, string? Owner)>((step.Text, null));
                using var subscription = index.CreateTypeaheadStream(queries, QuietWindow).Subscribe(static _ => { });
                break;
            }

            default:
            {
                index.Dispose();
                break;
            }
        }
    }

    /// <summary>Answers one GitHub request from the script.</summary>
    /// <param name="request">Request.</param>
    /// <param name="answer">Scripted answer.</param>
    /// <returns>Status and body.</returns>
    private static (HttpStatusCode Status, string Body) Respond(HttpRequestMessage request, Answer answer)
    {
        var segments = request.RequestUri!.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var owner = segments.Length > 1 ? segments[1] : "reactiveui";
        var isPulls = segments[^1] == "pulls";
        var isSingle = segments.Length == 3 && segments[0] == "repos";
        return answer.Kind switch
        {
            AnswerKind.Error => (answer.Status, new JsonObject { ["message"] = answer.Text }.ToJsonString()),
            AnswerKind.Garbage => (HttpStatusCode.OK, answer.Text),
            AnswerKind.MissingFields => (HttpStatusCode.OK, isSingle ? "{}" : "[{}]"),
            AnswerKind.PersonalAccount when segments[0] == "orgs" => (HttpStatusCode.NotFound, """{"message":"Not Found"}"""),
            _ when isPulls => (HttpStatusCode.OK, Pulls(answer).ToJsonString()),
            _ when isSingle => (HttpStatusCode.OK, Repository(segments[1], segments[2], int.IsEvenInteger(answer.Count)).ToJsonString()),
            _ => (HttpStatusCode.OK, Repositories(owner, answer).ToJsonString()),
        };
    }

    /// <summary>Builds a list of repositories, some owned by someone other than the owner asked about.</summary>
    /// <param name="owner">Owner the request named.</param>
    /// <param name="answer">Scripted answer.</param>
    /// <returns>The JSON array.</returns>
    private static JsonArray Repositories(string owner, Answer answer)
    {
        var count = answer.Kind == AnswerKind.Many ? ManyRepositories : answer.Count;
        var list = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            var name = i == 0 && answer.Text.Length > 0 ? answer.Text : $"repo{i}";
            list.Add(Repository(i % MaxRepositories is 1 ? "someone-else" : owner, name, int.IsEvenInteger(i)));
        }

        return list;
    }

    /// <summary>Builds one repository.</summary>
    /// <param name="ownerLogin">Owner login.</param>
    /// <param name="repoName">Repository name.</param>
    /// <param name="isPrivate">Whether it is private.</param>
    /// <returns>The JSON object.</returns>
    private static JsonObject Repository(string ownerLogin, string repoName, bool isPrivate) => new()
    {
        ["name"] = repoName,
        ["full_name"] = $"{ownerLogin}/{repoName}",
        ["owner"] = new JsonObject { ["login"] = ownerLogin },
        ["description"] = null,
        ["private"] = isPrivate,
    };

    /// <summary>Builds a list of pull requests.</summary>
    /// <param name="answer">Scripted answer.</param>
    /// <returns>The JSON array.</returns>
    private static JsonArray Pulls(Answer answer)
    {
        var list = new JsonArray();
        for (var i = 0; i < answer.Count; i++)
        {
            list.Add(new JsonObject
            {
                ["number"] = i + 1,
                ["title"] = answer.Text,
                ["draft"] = int.IsEvenInteger(i),
                ["user"] = new JsonObject { ["login"] = "dev" },
                ["head"] = new JsonObject { ["ref"] = "fix", ["sha"] = "abc" },
                ["base"] = new JsonObject { ["ref"] = "main", ["sha"] = "def" },
            });
        }

        return list;
    }

    /// <summary>One scripted GitHub answer.</summary>
    /// <param name="Kind">How GitHub answers.</param>
    /// <param name="Count">How many items to list.</param>
    /// <param name="Status">Status for an error answer.</param>
    /// <param name="Text">Free text for names, titles and garbage.</param>
    [DebuggerDisplay("{Kind} {Count}")]
    private sealed record Answer(AnswerKind Kind, int Count, HttpStatusCode Status, string Text);

    /// <summary>One generated step.</summary>
    /// <param name="Kind">What the step does.</param>
    /// <param name="Settings">Settings to save, for a save step.</param>
    /// <param name="Text">Free text for names and search terms.</param>
    [DebuggerDisplay("{Kind}")]
    private sealed record Step(StepKind Kind, ReviewerSettings Settings, string Text);
}
