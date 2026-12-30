#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Libooth.Editor.Booth
{
    public sealed record Variation(
        string Id,
        string Name,
        IReadOnlyList<Downloadable> Downloadables)
    {
        public string Id { get; } = IsValidId(Id)
            ? Id
            : throw new ArgumentException("The variation ID must not be blank.", nameof(Id));

        public string Name { get; } = Name;
        public IReadOnlyList<Downloadable> Downloadables { get; } = Downloadables;

        public static bool IsValidId([NotNullWhen(true)] string? id)
        {
            return !string.IsNullOrWhiteSpace(id);
        }
    }
}