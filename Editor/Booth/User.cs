#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;

namespace Libooth.Editor.Booth
{
    public sealed record User(
        string Id,
        string Name,
        Uri? IconUrl)
    {
        public string Id { get; } = IsValidId(Id)
            ? Id
            : throw new ArgumentException("The user ID must not be blank.", nameof(Id));

        public string Name { get; } = Name;
        public Uri? IconUrl { get; } = IconUrl;

        public static bool IsValidId([NotNullWhen(true)] string? id)
        {
            return !string.IsNullOrWhiteSpace(id);
        }
    }
}