#nullable enable

using System;

namespace Libooth.Editor.Booth
{
    public sealed record Downloadable(
        string Id,
        string Name,
        Uri DownloadUrl)
    {
        public string Id { get; } = Id;
        public string Name { get; } = Name;
        public Uri DownloadUrl { get; } = DownloadUrl;
    }
}