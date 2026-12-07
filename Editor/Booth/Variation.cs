#nullable enable

using System.Collections.Generic;

namespace Libooth.Editor.Booth
{
    public sealed record Variation
    {
        public string Id { get; }
        public string Name { get; }
        public IReadOnlyList<Downloadable> Downloadables { get; }

        public Variation(
            string id,
            string name,
            IReadOnlyList<Downloadable> downloadables)
        {
            Id = id;
            Name = name;
            Downloadables = downloadables;
        }
    }
}