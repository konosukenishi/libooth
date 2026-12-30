#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

namespace Libooth.Editor.Booth
{
    public sealed record Downloadable(
        string Id,
        string Name,
        Uri DownloadUrl)
    {
        public string Id { get; } = IsValidId(Id)
            ? Id
            : throw new ArgumentException("The downloadable ID must contain only ASCII digits.", nameof(Id));

        public string Name { get; } = Name;
        public Uri DownloadUrl { get; } = DownloadUrl;

        public static bool IsValidId([NotNullWhen(true)] string? id)
        {
            return !string.IsNullOrEmpty(id) && id.All(character => character is >= '0' and <= '9');
        }
    }
}