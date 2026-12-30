#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Booth;

namespace Libooth.Editor
{
    public sealed class DownloadCache
    {
        public static DownloadCache Local { get; } = new(
            new DirectoryInfo(Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "dev.konosuke.libooth",
                "Cache")));

        public event Action? Changed;

        private readonly DirectoryInfo _directory;

        private DownloadCache(DirectoryInfo directory)
        {
            _directory = directory;
        }

        public bool IsCached(string downloadableId)
        {
            return File.Exists(GetPath(downloadableId));
        }

        public FileInfo GetCacheOrThrow(Downloadable downloadable)
        {
            var path = GetPath(downloadable.Id);

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "The cached download was not found.",
                    path);
            }

            return new FileInfo(path);
        }

        public async Task<FileInfo> GetCacheOrDownloadAsync(
            BoothClient client,
            Downloadable downloadable,
            IProgress<BoothClient.DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = GetPath(downloadable.Id);

            if (File.Exists(path))
            {
                return new FileInfo(path);
            }

            _directory.Create();

            var partial = new FileInfo(
                path + "." + Guid.NewGuid().ToString("N") + ".part");

            try
            {
                await client.DownloadAsync(
                    downloadable, partial, progress, cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                if (partial.Length == 0)
                {
                    throw new InvalidDataException(
                        "The downloaded file is empty.");
                }

                try
                {
                    File.Move(partial.FullName, path);
                }
                catch (IOException) when (File.Exists(path))
                {
                    // Another download has already populated the cache.
                }
            }
            finally
            {
                File.Delete(partial.FullName);
            }

            Changed?.Invoke();
            return new FileInfo(path);
        }

        public void ClearCache(string downloadableId)
        {
            var path = GetPath(downloadableId);

            if (!File.Exists(path))
            {
                return;
            }

            File.Delete(path);
            Changed?.Invoke();
        }

        public void ClearAllCaches()
        {
            if (!Directory.Exists(_directory.FullName))
            {
                return;
            }

            var errors = new List<Exception>();
            foreach (var path in Directory.GetFiles(_directory.FullName, "*.download"))
            {
                if (!Downloadable.IsValidId(Path.GetFileNameWithoutExtension(path)))
                {
                    continue;
                }

                try
                {
                    File.Delete(path);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    errors.Add(exception);
                }
            }

            Changed?.Invoke();

            if (errors.Count > 0)
            {
                throw new AggregateException(errors);
            }
        }

        private string GetPath(string downloadableId)
        {
            if (!Downloadable.IsValidId(downloadableId))
            {
                throw new ArgumentException(
                    "The downloadable ID must contain only ASCII digits.",
                    nameof(downloadableId));
            }

            return Path.Combine(
                _directory.FullName,
                downloadableId + ".download");
        }
    }
}
