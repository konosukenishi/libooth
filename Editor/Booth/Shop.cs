#nullable enable

using System;

namespace Libooth.Editor.Booth
{
    public sealed record Shop(
        string Name,
        Uri? IconUrl,
        Uri? Url)
    {
        public string Name { get; } = Name;
        public Uri? IconUrl { get; } = IconUrl;
        public Uri? Url { get; } = Url;
    }
}