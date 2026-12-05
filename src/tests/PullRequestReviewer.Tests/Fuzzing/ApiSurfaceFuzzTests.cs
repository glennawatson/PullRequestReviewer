// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Reflection;
using CsCheck;
using PullRequestReviewer.Agents;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Execution;
using PullRequestReviewer.GitHub;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Tunnels;
using PullRequestReviewer.Web.Models;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>
/// Fuzz tests generated from the public API by reflection: every record is built from fuzzed values and every member is
/// used, and every public static helper on the pure helper types is called with fuzzed arguments.
/// </summary>
[DebuggerDisplay("ApiSurfaceFuzzTests")]
public sealed class ApiSurfaceFuzzTests
{
    /// <summary>Cases tried for each generated member. Reflection calls are cheap, but there are many members.</summary>
    private const long CasesPerMember = 300;

    /// <summary>Fewest records the app should have, so a broken discovery cannot pass by finding nothing.</summary>
    private const int MinRecords = 20;

    /// <summary>Fewest static helpers the app should have, for the same reason.</summary>
    private const int MinHelpers = 30;

    /// <summary>Name the compiler gives the copy method of a record class.</summary>
    private const string CloneMethodName = "<Clone>$";

    /// <summary>Helper types whose public static members only compute a result, so fuzzed arguments cannot touch files, processes or the network.</summary>
    private static readonly Type[] PureHelperTypes =
    [
        typeof(RequestAccessHelpers), typeof(CliProcessHelpers), typeof(RepositoryMatcher), typeof(ReviewerSettingsValidator), typeof(AgentOptionValues),
        typeof(AgentContainerCommand), typeof(TunnelSessionHelpers), typeof(ReviewPromptHelpers), typeof(ReviewBodyGuard), typeof(PullRequestReviewDispatcher),
        typeof(AgentLabels), typeof(PullRequestTarget), typeof(WebUriParser), typeof(ReviewRequester), typeof(AgentExtraOptionCatalog), typeof(AgentArgumentGuard),
        typeof(SignInPage), typeof(ListenerPorts), typeof(TunnelHost), typeof(GitCheckoutHelpers), typeof(ReviewerSettingsStore), typeof(ReviewerSettings),
    ];

    /// <summary>Public static members on the pure helper types that do touch the file system or start processes.</summary>
    private static readonly HashSet<string> SideEffectMembers =
    [
        nameof(GitCheckoutHelpers.DeleteDirectoryBestEffort), nameof(GitCheckoutHelpers.RemoveAgentConfiguration), nameof(GitCheckoutHelpers.CheckoutPullRequestAsync),
        nameof(TunnelSessionHelpers.StartCliTunnelAsync),
    ];

    /// <summary>The library and web assemblies.</summary>
    private static readonly Assembly[] AppAssemblies = [typeof(ReviewerSettings).Assembly, typeof(AgentLabels).Assembly];

    /// <summary>Exceptions a member may throw to refuse a fuzzed argument. Anything else is a bug.</summary>
    private static readonly Type[] RefusalExceptions =
    [
        typeof(ArgumentException), typeof(InvalidOperationException), typeof(FormatException), typeof(UnauthorizedAccessException), typeof(OperationCanceledException),
    ];

    /// <summary>Verifies every record builds from any accepted values and behaves as a value: equal to its copy, with stable text and hash code.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Records_AnyValues_BehaveAsValues()
    {
        var failures = new List<string>();
        var records = RecordTypes();
        foreach (var type in records)
        {
            if (!FuzzValues.CanCreate(type))
            {
                failures.Add($"{type.Name}: no fuzz values for its constructor");
                continue;
            }

            await RunAsync(failures, type.Name, FuzzValues.For(type), value => CheckRecord(type, value));
        }

        await Assert.That(records.Count).IsGreaterThanOrEqualTo(MinRecords);
        await Assert.That(failures).IsEmpty();
    }

    /// <summary>Verifies every public method on a record accepts fuzzed arguments, refusing bad ones only with an argument or state error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task RecordMethods_AnyArguments_RefuseCleanly()
    {
        var failures = new List<string>();
        foreach (var type in RecordTypes())
        {
            foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                var args = IsCallable(method) ? FuzzValues.ForParameters(method.GetParameters()) : null;
                if (args is null)
                {
                    continue;
                }

                await RunAsync(failures, $"{type.Name}.{method.Name}", Gen.Select(FuzzValues.For(type), args), pair => InvokeAsync(method, pair.Item1, pair.Item2));
            }
        }

        await Assert.That(failures).IsEmpty();
    }

    /// <summary>Verifies every public static helper on the pure helper types accepts fuzzed arguments, refusing bad ones only with an argument or state error.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task StaticHelpers_AnyArguments_RefuseCleanly()
    {
        var failures = new List<string>();
        var called = 0;
        foreach (var type in PureHelperTypes)
        {
            foreach (var method in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                var args = IsCallable(method) && !SideEffectMembers.Contains(method.Name) ? FuzzValues.ForParameters(method.GetParameters()) : null;
                if (args is null)
                {
                    continue;
                }

                called++;
                await RunAsync(failures, $"{type.Name}.{method.Name}", args, values => InvokeAsync(method, null, values));
            }
        }

        await Assert.That(called).IsGreaterThanOrEqualTo(MinHelpers);
        await Assert.That(failures).IsEmpty();
    }

    /// <summary>Verifies every exception type the app defines keeps the message and cause it is given, through each of its constructors.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Exceptions_AnyMessageAndCause_AreKept()
    {
        var failures = new List<string>();
        var found = 0;
        foreach (var assembly in AppAssemblies)
        {
            foreach (var type in assembly.GetExportedTypes())
            {
                if (!typeof(Exception).IsAssignableFrom(type) || type.IsAbstract)
                {
                    continue;
                }

                found++;
                foreach (var constructor in type.GetConstructors())
                {
                    await RunAsync(failures, $"{type.Name}({constructor.GetParameters().Length})", FuzzInputs.OptionalText, message => CheckException(constructor, message));
                }
            }
        }

        await Assert.That(found).IsGreaterThanOrEqualTo(1);
        await Assert.That(failures).IsEmpty();
    }

    /// <summary>Builds an exception through <paramref name="constructor"/> and checks it kept its message and cause.</summary>
    /// <param name="constructor">Constructor taking nothing, a message, or a message and a cause.</param>
    /// <param name="message">Message to pass.</param>
    /// <returns>A completed task.</returns>
    /// <exception cref="InvalidDataException">Thrown when the message or cause was lost.</exception>
    private static Task CheckException(ConstructorInfo constructor, string? message)
    {
        var cause = new InvalidOperationException("cause");
        var parameters = constructor.GetParameters();
        object?[] args = parameters.Length switch
        {
            0 => [],
            1 => [message],
            _ => [message, cause],
        };
        var built = (Exception)constructor.Invoke(args);
        var keptMessage = parameters.Length == 0 || message is null || built.Message == message;
        var keptCause = parameters.Length < 2 || ReferenceEquals(built.InnerException, cause);
        return keptMessage && keptCause ? Task.CompletedTask : throw new InvalidDataException($"{constructor.DeclaringType!.Name} lost its message or cause");
    }

    /// <summary>Lists every record class in the library and web assemblies.</summary>
    /// <returns>The record types.</returns>
    private static List<Type> RecordTypes()
    {
        var records = new List<Type>();
        foreach (var assembly in AppAssemblies)
        {
            foreach (var type in assembly.GetExportedTypes())
            {
                if (!type.IsAbstract && !type.IsGenericTypeDefinition && type.GetMethod(CloneMethodName) is not null)
                {
                    records.Add(type);
                }
            }
        }

        return records;
    }

    /// <summary>Gets a value indicating whether a discovered method is an ordinary method the fuzzer should call.</summary>
    /// <param name="method">Discovered method.</param>
    /// <returns><see langword="false"/> for accessors, operators, generic methods and the value members <see cref="CheckRecord"/> covers.</returns>
    private static bool IsCallable(MethodInfo method) =>
        !method.IsSpecialName && !method.ContainsGenericParameters
        && method.Name is not (nameof(Equals) or nameof(GetHashCode) or nameof(ToString) or "Deconstruct" or CloneMethodName);

    /// <summary>Checks one record value: every property reads, it equals its copy, and its text and hash code are stable.</summary>
    /// <param name="type">Record type.</param>
    /// <param name="value">Generated value, or <see langword="null"/> when its constructor refused the arguments.</param>
    /// <returns>A task that completes when the value has been checked.</returns>
    /// <exception cref="InvalidDataException">Thrown when the record does not behave as a value.</exception>
    private static Task CheckRecord(Type type, object? value)
    {
        if (value is null)
        {
            return Task.CompletedTask;
        }

        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (property.GetIndexParameters().Length == 0)
            {
                _ = property.GetValue(value);
            }
        }

        var copy = type.GetMethod(CloneMethodName)!.Invoke(value, null)!;
        var sameText = string.Equals(value.ToString(), copy.ToString(), StringComparison.Ordinal);
        if (!value.Equals(copy) || value.GetHashCode() != copy.GetHashCode() || !sameText || value.Equals(new()))
        {
            throw new InvalidDataException($"{type.Name} does not behave as a value: {value}");
        }

        var deconstruct = type.GetMethod("Deconstruct");
        _ = deconstruct?.Invoke(value, new object?[deconstruct.GetParameters().Length]);
        return Task.CompletedTask;
    }

    /// <summary>Calls <paramref name="method"/>, awaiting it when it returns a task.</summary>
    /// <param name="method">Method to call.</param>
    /// <param name="target">Instance, or <see langword="null"/> for a static method.</param>
    /// <param name="args">Arguments.</param>
    /// <returns>A task that completes when the call has finished.</returns>
    private static async Task InvokeAsync(MethodInfo method, object? target, object?[] args)
    {
        if (target is null && !method.IsStatic)
        {
            return;
        }

        switch (method.Invoke(target, args))
        {
            case Task task:
            {
                await task;
                break;
            }

            case ValueTask valueTask:
            {
                await valueTask;
                break;
            }

            case { } other when other.GetType().GetMethod("AsTask") is { } asTask:
            {
                await (Task)asTask.Invoke(other, null)!;
                break;
            }
        }
    }

    /// <summary>Runs one property, recording a readable failure instead of stopping at the first member that fails.</summary>
    /// <typeparam name="T">Generated value type.</typeparam>
    /// <param name="failures">Failures so far.</param>
    /// <param name="name">Member name for the failure message.</param>
    /// <param name="gen">Value generator.</param>
    /// <param name="check">Check to run for each value.</param>
    /// <returns>A task that completes when every case has run.</returns>
    private static async Task RunAsync<T>(List<string> failures, string name, Gen<T> gen, Func<T, Task> check)
    {
        try
        {
            await gen.SampleAsync(value => CheckAllowingRefusalAsync(check, value), iter: CasesPerMember);
        }
        catch (CsCheckException ex)
        {
            failures.Add($"{name}: {ex.InnerException?.GetType().Name} {ex.InnerException?.Message} {ex.Message}");
        }
    }

    /// <summary>Runs one case, treating a clean refusal of a bad argument as success.</summary>
    /// <typeparam name="T">Generated value type.</typeparam>
    /// <param name="check">Check to run.</param>
    /// <param name="value">Generated value.</param>
    /// <returns>A task that completes when the case has run.</returns>
    private static async Task CheckAllowingRefusalAsync<T>(Func<T, Task> check, T value)
    {
        try
        {
            await check(value);
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            // A clean refusal of a bad argument is the expected outcome.
        }
    }

    /// <summary>Gets a value indicating whether an exception, once unwrapped, is a clean refusal.</summary>
    /// <param name="exception">Thrown exception.</param>
    /// <returns><see langword="true"/> for the exception types in <see cref="RefusalExceptions"/>.</returns>
    private static bool IsRefusal(Exception exception)
    {
        while (exception is TargetInvocationException or AggregateException && exception.InnerException is { } inner)
        {
            exception = inner;
        }

        foreach (var type in RefusalExceptions)
        {
            if (type.IsInstanceOfType(exception))
            {
                return true;
            }
        }

        return false;
    }
}
