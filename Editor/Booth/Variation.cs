#nullable enable

using System.Collections.Generic;

namespace Libooth.Editor.Booth
{
    public sealed record Variation(
        string Id,
        string Name,
        IReadOnlyList<Downloadable> Downloadables)
    {
        public string Id { get; } = Id;
        public string Name { get; } = Name;
        public IReadOnlyList<Downloadable> Downloadables { get; } = Downloadables;
    }
}