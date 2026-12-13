#nullable enable

using System;

namespace Libooth.Editor.Booth
{
    public sealed record User(
        string Id,
        string Name,
        Uri? IconUrl)
    {
        public string Id { get; } = Id;
        public string Name { get; } = Name;
        public Uri? IconUrl { get; } = IconUrl;
    }
}