#nullable enable

using System;

namespace Libooth.Editor.Booth
{
    public sealed record Downloadable
    {
        public string Id { get; }
        public string Name { get; }
        public Uri DownloadUrl { get; }

        public Downloadable(string id, string name, Uri downloadUrl)
        {
            Id = id;
            Name = name;
            DownloadUrl = downloadUrl;
        }
    }
}