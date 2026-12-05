// Copyright (c) Glenn Watson and Contributors. All rights reserved.
// Glenn Watson and Contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace PullRequestReviewer.Tests.TestDoubles;

/// <summary>Clicks and edits on a rendered component, the way a user would.</summary>
internal static class RenderedComponentExtensions
{
    /// <summary>Actions on a rendered component.</summary>
    /// <typeparam name="TComponent">Component type.</typeparam>
    /// <param name="cut">Rendered component.</param>
    extension<TComponent>(IRenderedComponent<TComponent> cut)
        where TComponent : IComponent
    {
        /// <summary>Clicks the first button whose text is <paramref name="text"/>.</summary>
        /// <param name="text">Button text.</param>
        /// <returns>A task that completes when the click handler has finished.</returns>
        /// <exception cref="InvalidOperationException">No button has that text.</exception>
        internal Task ClickButtonAsync(string text)
        {
            foreach (var button in cut.FindAll("button"))
            {
                if (string.Equals(button.TextContent.Trim(), text, StringComparison.Ordinal))
                {
                    return button.ClickAsync(new());
                }
            }

            throw new InvalidOperationException($"No button reads '{text}'.");
        }

        /// <summary>Clicks the first element matched by <paramref name="selector"/> whose text contains <paramref name="text"/>.</summary>
        /// <param name="selector">CSS selector.</param>
        /// <param name="text">Text the element contains.</param>
        /// <returns>A task that completes when the click handler has finished.</returns>
        /// <exception cref="InvalidOperationException">No such element.</exception>
        internal Task ClickContainingAsync(string selector, string text)
        {
            foreach (var element in cut.FindAll(selector))
            {
                if (element.TextContent.Contains(text, StringComparison.Ordinal))
                {
                    return element.ClickAsync(new());
                }
            }

            throw new InvalidOperationException($"No '{selector}' contains '{text}'.");
        }

        /// <summary>Types <paramref name="value"/> into the field matched by <paramref name="selector"/> and leaves it.</summary>
        /// <param name="selector">CSS selector.</param>
        /// <param name="value">New value.</param>
        /// <returns>A task that completes when the change handler has finished.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Task ChangeAsync(string selector, object value) => cut.Find(selector).ChangeAsync(new() { Value = value });
    }
}
