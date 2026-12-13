#nullable enable

using System;
using System.Collections.Generic;

namespace Libooth.Editor.Booth
{
    public sealed record Item(
        string Id,
        string Name,
        string Description,
        Uri Url,
        Uri ThumbnailUrl,
        IReadOnlyList<Variation> Variations)
    {
        public string Id { get; } = Id;
        public string Name { get; } = Name;
        public string Description { get; } = Description;
        public Uri Url { get; } = Url;
        public Uri ThumbnailUrl { get; } = ThumbnailUrl;
        public IReadOnlyList<Variation> Variations { get; } = Variations;
    }
}