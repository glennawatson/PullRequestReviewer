// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using CsCheck;
using Microsoft.AspNetCore.Http;
using PullRequestReviewer.Configuration;
using PullRequestReviewer.Tests.TestDoubles;
using PullRequestReviewer.Web.Security;

namespace PullRequestReviewer.Tests.Fuzzing;

/// <summary>Builds a fuzz value generator for any parameter type, so the API surface tests can call members they have never seen.</summary>
[DebuggerDisplay("FuzzValues")]
internal static class FuzzValues
{
    /// <summary>Deepest nesting of constructed types, so recursive shapes stay small.</summary>
    private const int MaxDepth = 3;

    /// <summary>Most items in a generated collection.</summary>
    private const int MaxItems = 4;

    /// <summary>Weight for a real value against <see langword="null"/>.</summary>
    private const int ValueWeight = 20;

    /// <summary>Weight for a value against <see langword="null"/> in nullable value types.</summary>
    private const int NullableValueWeight = 4;

    /// <summary>An enum value no enum in the app defines.</summary>
    private const int UndefinedEnumValue = 999;

    /// <summary>Most days a generated date is from today.</summary>
    private const int MaxDayOffset = 40;

    /// <summary>Fixed date generated dates are spread around, so a failing case replays the same way.</summary>
    private static readonly DateTimeOffset BaseDate = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Values that hit the edges of whole-number checks.</summary>
    private static readonly int[] EdgeInts = [int.MinValue, -1, 0, 1, 2, 5, 30, 31, 80, 443, 5180, 5181, 65_535, 65_536, int.MaxValue];

    /// <summary>Durations, in seconds, that hit the edges of time checks.</summary>
    private static readonly int[] EdgeSeconds = [0, 59, 60, 86_400, 2_592_000, 2_592_001];

    /// <summary>Money values that hit the edges of spending checks.</summary>
    private static readonly decimal[] EdgeDecimals = [0M, 0.001M, 0.01M, 10_000M, 10_000.01M];

    /// <summary>Generators for types that need a hand-made shape.</summary>
    private static readonly Dictionary<Type, Gen<object?>> Known = new()
    {
        [typeof(string)] = FuzzInputs.Text.Select(static s => (object?)s),
        [typeof(int)] = Gen.OneOf(Gen.Int[-3, 120], Gen.OneOf(EdgeInts), Gen.Int).Select(static i => (object?)i),
        [typeof(long)] = Gen.OneOf(Gen.Long[-3, 5_000], Gen.Long).Select(static l => (object?)l),
        [typeof(double)] = Gen.OneOf(Gen.Double[-10, 10_000], Gen.Double).Select(static d => (object?)d),
        [typeof(decimal)] = Gen.OneOf(Gen.Decimal[-10, 20_000], Gen.OneOf(EdgeDecimals)).Select(static d => (object?)d),
        [typeof(bool)] = Gen.Bool.Select(static b => (object?)b),
        [typeof(char)] = Gen.Char.Select(static c => (object?)c),
        [typeof(Guid)] = Gen.Guid.Select(static g => (object?)g),
        [typeof(TimeSpan)] = Gen.OneOf(Gen.Int[-100, 100_000], Gen.OneOf(EdgeSeconds)).Select(static s => (object?)TimeSpan.FromSeconds(s)),
        [typeof(DateTimeOffset)] = Gen.Int[-MaxDayOffset, MaxDayOffset].Select(static d => (object?)BaseDate.AddDays(d)),
        [typeof(Uri)] = FuzzInputs.AnyUri.Select(static u => (object?)u),
        [typeof(CancellationToken)] = Gen.Const((object?)CancellationToken.None),
        [typeof(TimeProvider)] = Gen.Const((object?)TimeProvider.System),
        [typeof(ReviewerSettings)] = FuzzInputs.Settings.Select(static s => (object?)s),
        [typeof(AgentSettings)] = FuzzInputs.Agent.Select(static s => (object?)s),
        [typeof(AgentContainerSettings)] = FuzzInputs.Container.Select(static s => (object?)s),
        [typeof(TunnelSettings)] = FuzzInputs.Tunnel.Select(static s => (object?)s),
        [typeof(ListenerPorts)] = Gen.Const((object?)new ListenerPorts(ReviewerSettings.DefaultListenPort, ReviewerSettings.DefaultGuestListenPort)),
        [typeof(HttpContext)] = FuzzHttp.Context.Select(static c => (object?)c),
    };

    /// <summary>Gets a value indicating whether a generator can be built for <paramref name="type"/>.</summary>
    /// <param name="type">Parameter type.</param>
    /// <returns><see langword="true"/> when <see cref="For"/> can build values for it.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool CanCreate(Type type) => TryBuild(type, 0, out _);

    /// <summary>Gets a generator of values of <paramref name="type"/>.</summary>
    /// <param name="type">Parameter type.</param>
    /// <returns>The generator.</returns>
    /// <exception cref="NotSupportedException">Thrown when no generator can be built for <paramref name="type"/>.</exception>
    internal static Gen<object?> For(Type type) =>
        TryBuild(type, 0, out var gen) ? gen : throw new NotSupportedException($"No fuzz values for {type}.");

    /// <summary>Gets a generator of argument lists for <paramref name="parameters"/>.</summary>
    /// <param name="parameters">Parameters to fill.</param>
    /// <returns>The generator, or <see langword="null"/> when a parameter type is not supported.</returns>
    internal static Gen<object?[]>? ForParameters(ParameterInfo[] parameters)
    {
        var gens = new Gen<object?>[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var type = parameters[i].ParameterType;
            if (type.IsByRef)
            {
                // Out arguments are written by the method, so the slot only needs to exist; ref arguments are not supported.
                if (!parameters[i].IsOut)
                {
                    return null;
                }

                gens[i] = Gen.Const((object?)null);
            }
            else if (!TryBuildParameter(parameters[i], 0, out gens[i]))
            {
                return null;
            }
        }

        return Combine(gens);
    }

    /// <summary>Combines one generator per slot into a generator of argument arrays.</summary>
    /// <param name="gens">One generator per slot.</param>
    /// <returns>The combined generator.</returns>
    private static Gen<object?[]> Combine(Gen<object?>[] gens)
    {
        var combined = Gen.Const(Array.Empty<object?>());
        foreach (var gen in gens)
        {
            combined = Gen.Select(combined, gen, Append);
        }

        return combined;
    }

    /// <summary>Builds a generator for one parameter, adding <see langword="null"/> only where its nullable annotation allows it.</summary>
    /// <param name="parameter">Parameter to fill.</param>
    /// <param name="depth">Current nesting depth.</param>
    /// <param name="gen">The generator, when one can be built.</param>
    /// <returns><see langword="true"/> when a generator was built.</returns>
    private static bool TryBuildParameter(ParameterInfo parameter, int depth, out Gen<object?> gen)
    {
        if (!TryBuild(parameter.ParameterType, depth, out gen))
        {
            return false;
        }

        // Null passed to a non-nullable parameter breaks the method contract rather than finding a bug, so only nullable ones get it.
        if (!parameter.ParameterType.IsValueType && new NullabilityInfoContext().Create(parameter).WriteState == NullabilityState.Nullable)
        {
            gen = Gen.Frequency((ValueWeight, gen), (1, Gen.Const((object?)null)));
        }

        return true;
    }

    /// <summary>Adds one value to the end of an argument array.</summary>
    /// <param name="head">Arguments so far.</param>
    /// <param name="next">Next argument.</param>
    /// <returns>A new array with <paramref name="next"/> at the end.</returns>
    private static object?[] Append(object?[] head, object? next) => [.. head, next];

    /// <summary>Builds a generator for <paramref name="type"/>, or reports that it cannot.</summary>
    /// <param name="type">Type to build values of.</param>
    /// <param name="depth">Current nesting depth.</param>
    /// <param name="gen">The generator, when one can be built.</param>
    /// <returns><see langword="true"/> when a generator was built.</returns>
    private static bool TryBuild(Type type, int depth, out Gen<object?> gen)
    {
        if (Known.TryGetValue(type, out var known))
        {
            gen = known;
            return true;
        }

        if (Nullable.GetUnderlyingType(type) is { } inner && TryBuild(inner, depth, out var innerGen))
        {
            gen = Gen.Frequency((NullableValueWeight, innerGen), (1, Gen.Const((object?)null)));
            return true;
        }

        if (type.IsEnum)
        {
            gen = EnumValues(type);
            return true;
        }

        if (depth >= MaxDepth)
        {
            gen = Gen.Const((object?)null);
            return false;
        }

        if (IsDictionary(type))
        {
            return TryBuildDictionary(type, depth, out gen);
        }

        return TryItemType(type, out var itemType)
            ? TryBuildCollection(type, itemType, depth, out gen)
            : TryBuildObject(type, depth, out gen);
    }

    /// <summary>Builds a generator of every defined value of an enum, plus one undefined value.</summary>
    /// <param name="type">Enum type.</param>
    /// <returns>The generator.</returns>
    private static Gen<object?> EnumValues(Type type)
    {
        var defined = Enum.GetValuesAsUnderlyingType(type);
        var values = new object?[defined.Length + 1];
        for (var i = 0; i < defined.Length; i++)
        {
            values[i] = Enum.ToObject(type, defined.GetValue(i)!);
        }

        values[^1] = Enum.ToObject(type, UndefinedEnumValue);
        return Gen.OneOf(values);
    }

    /// <summary>Builds a generator of small collections.</summary>
    /// <param name="type">Collection type.</param>
    /// <param name="itemType">Item type.</param>
    /// <param name="depth">Current nesting depth.</param>
    /// <param name="gen">The generator, when one can be built.</param>
    /// <returns><see langword="true"/> when a generator was built.</returns>
    private static bool TryBuildCollection(Type type, Type itemType, int depth, out Gen<object?> gen)
    {
        if (!TryBuild(itemType, depth + 1, out var itemGen))
        {
            gen = Gen.Const((object?)null);
            return false;
        }

        gen = itemGen.Array[0, MaxItems].Select(items => (object?)ToCollection(type, itemType, items));
        return true;
    }

    /// <summary>Gets a value indicating whether <paramref name="type"/> is a dictionary type the fuzzer can fill.</summary>
    /// <param name="type">Any type.</param>
    /// <returns><see langword="true"/> for the dictionary interfaces and <see cref="Dictionary{TKey, TValue}"/>.</returns>
    private static bool IsDictionary(Type type)
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        return definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(IDictionary<,>) || definition == typeof(Dictionary<,>);
    }

    /// <summary>Builds a generator of small dictionaries, keeping the first value for a repeated key.</summary>
    /// <param name="type">Dictionary type.</param>
    /// <param name="depth">Current nesting depth.</param>
    /// <param name="gen">The generator, when one can be built.</param>
    /// <returns><see langword="true"/> when a generator was built.</returns>
    private static bool TryBuildDictionary(Type type, int depth, out Gen<object?> gen)
    {
        var arguments = type.GetGenericArguments();
        gen = Gen.Const((object?)null);
        if (!TryBuild(arguments[0], depth + 1, out var keyGen) || !TryBuild(arguments[1], depth + 1, out var valueGen))
        {
            return false;
        }

        var dictionaryType = typeof(Dictionary<,>).MakeGenericType(arguments);
        gen = Gen.Select(keyGen, valueGen).Array[0, MaxItems].Select(pairs => (object?)ToDictionary(dictionaryType, pairs));
        return true;
    }

    /// <summary>Fills a new dictionary from generated pairs.</summary>
    /// <param name="dictionaryType">Concrete dictionary type.</param>
    /// <param name="pairs">Generated keys and values.</param>
    /// <returns>The dictionary.</returns>
    private static object ToDictionary(Type dictionaryType, (object? Key, object? Value)[] pairs)
    {
        var dictionary = (System.Collections.IDictionary)Activator.CreateInstance(dictionaryType)!;
        foreach (var (key, value) in pairs)
        {
            if (key is not null && !dictionary.Contains(key))
            {
                dictionary.Add(key, value);
            }
        }

        return dictionary;
    }

    /// <summary>Builds a generator that calls the widest public constructor with generated arguments.</summary>
    /// <param name="type">Type to construct.</param>
    /// <param name="depth">Current nesting depth.</param>
    /// <param name="gen">The generator, when one can be built.</param>
    /// <returns><see langword="true"/> when a generator was built.</returns>
    private static bool TryBuildObject(Type type, int depth, out Gen<object?> gen)
    {
        gen = Gen.Const((object?)null);
        if (!TryConstructor(type, out var constructor))
        {
            return false;
        }

        var parameters = constructor.GetParameters();
        var gens = new Gen<object?>[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            if (!TryBuildParameter(parameters[i], depth + 1, out gens[i]))
            {
                return false;
            }
        }

        gen = Combine(gens).Select(args => TryCreate(constructor, args));
        return true;
    }

    /// <summary>Finds the item type of a supported collection type.</summary>
    /// <param name="type">Collection type.</param>
    /// <param name="itemType">Item type.</param>
    /// <returns><see langword="true"/> for arrays and the list and enumerable interfaces.</returns>
    private static bool TryItemType(Type type, out Type itemType)
    {
        itemType = typeof(object);
        if (type.IsArray)
        {
            itemType = type.GetElementType()!;
            return true;
        }

        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();
        var isList = definition == typeof(IReadOnlyList<>) || definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyCollection<>)
            || definition == typeof(List<>) || definition == typeof(IList<>) || definition == typeof(ICollection<>);
        if (isList)
        {
            itemType = type.GetGenericArguments()[0];
        }

        return isList;
    }

    /// <summary>Turns generated items into the collection type a parameter expects.</summary>
    /// <param name="type">Collection type.</param>
    /// <param name="itemType">Item type.</param>
    /// <param name="items">Generated items.</param>
    /// <returns>The collection.</returns>
    private static object ToCollection(Type type, Type itemType, object?[] items)
    {
        var array = Array.CreateInstance(itemType, items.Length);
        for (var i = 0; i < items.Length; i++)
        {
            array.SetValue(items[i], i);
        }

        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)
            ? Activator.CreateInstance(type, array)!
            : array;
    }

    /// <summary>Finds the widest public constructor of a concrete, non-delegate type from this app.</summary>
    /// <param name="type">Type to construct.</param>
    /// <param name="constructor">The constructor.</param>
    /// <returns><see langword="true"/> when one exists.</returns>
    private static bool TryConstructor(Type type, out ConstructorInfo constructor)
    {
        constructor = null!;
        var fromApp = type.Assembly == typeof(ReviewerSettings).Assembly || type.Assembly == typeof(ListenerPorts).Assembly;
        if (!fromApp || type.IsAbstract || type.IsInterface || typeof(Delegate).IsAssignableFrom(type) || type.IsGenericTypeDefinition)
        {
            return false;
        }

        var widest = -1;
        foreach (var candidate in type.GetConstructors())
        {
            var count = candidate.GetParameters().Length;
            if (count <= widest || HasByRef(candidate))
            {
                continue;
            }

            widest = count;
            constructor = candidate;
        }

        return widest >= 0;
    }

    /// <summary>Gets a value indicating whether a constructor has a ref or out parameter.</summary>
    /// <param name="constructor">Constructor to check.</param>
    /// <returns><see langword="true"/> when any parameter is passed by reference.</returns>
    private static bool HasByRef(ConstructorInfo constructor)
    {
        foreach (var parameter in constructor.GetParameters())
        {
            if (parameter.ParameterType.IsByRef)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Calls a constructor, giving <see langword="null"/> when it refuses the arguments.</summary>
    /// <param name="constructor">Constructor to call.</param>
    /// <param name="args">Arguments.</param>
    /// <returns>The new object, or <see langword="null"/>.</returns>
    private static object? TryCreate(ConstructorInfo constructor, object?[] args)
    {
        try
        {
            return constructor.Invoke(args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
