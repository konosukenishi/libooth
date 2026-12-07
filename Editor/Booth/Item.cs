#nullable enable

using System;
using System.Collections.Generic;

namespace Libooth.Editor.Booth
{
    public sealed record Item
    {
        public string Id { get; }
        public string Name { get; }
        public string Description { get; }
        public Uri Url { get; }
        public Uri ThumbnailUrl { get; }
        public IReadOnlyList<Variation> Variations { get; }

        public Item(
            string id,
            string name,
            string description,
            Uri url,
            Uri thumbnailUrl,
            IReadOnlyList<Variation> variations)
        {
            Id = id;
            Name = name;
            Description = description;
            Url = url;
            ThumbnailUrl = thumbnailUrl;
            Variations = variations;
        }
    }
}