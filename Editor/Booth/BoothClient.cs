#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using HtmlAgilityPack;

namespace Libooth.Editor.Booth
{
    public sealed class BoothClient
    {
        private readonly HttpClient _httpClient;

        public BoothClient(HttpClient httpClient)
        {
            _httpClient = httpClient;

            _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Libooth (+https://github.com/konosukenishi/libooth; me@konosuke.dev)");
        }

        public async Task<User> GetCurrentUserAsync(
            CancellationToken cancellationToken = default)
        {
            var document = await FetchHtmlDocumentAsync(
                new Uri("https://accounts.booth.pm/library"),
                cancellationToken);

            var documentNode = document.DocumentNode;

            var idNode = documentNode.SelectSingleNodeOrThrow(
                "//meta[@name='js_const_user_uuid']");

            var userNode = documentNode.SelectSingleNodeOrThrow(
                "//*[@data-current-user]");

            var id = JsonSerializer.Deserialize<string>(
                idNode.GetDecodedAttributeValue("content"));

            if (id == null || string.IsNullOrWhiteSpace(id))
            {
                throw new InvalidOperationException("The BOOTH user ID could not be found.");
            }

            using var user = JsonDocument.Parse(
                userNode.GetDecodedAttributeValue("data-current-user"));

            var name = user.RootElement.GetProperty("nickname").GetString()
                       ?? throw new InvalidOperationException("The BOOTH user name could not be found.");

            var icon = user.RootElement.GetProperty("thumbnail_url").GetString();

            return new User(
                id,
                name,
                string.IsNullOrWhiteSpace(icon) ? null : new Uri(icon));
        }

        public Task<(Item[] Items, bool HasNextPage)> GetItemsAsync(
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            if (page < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(page), page, "The page number must be greater than zero.");
            }

            return GetLibraryItemsAsync(
                new Uri($"https://accounts.booth.pm/library?page={page}"),
                cancellationToken);
        }

        public Task<(Item[] Items, bool HasNextPage)> GetGiftItemsAsync(
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            if (page < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(page), page, "The page number must be greater than zero.");
            }

            return GetLibraryItemsAsync(
                new Uri($"https://accounts.booth.pm/library/gifts?page={page}"),
                cancellationToken);
        }

        public Task<(Item[] Items, bool HasNextPage)> GetFreeItemsAsync(
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            if (page < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(page), page, "The page number must be greater than zero.");
            }

            return GetLibraryItemsAsync(
                new Uri($"https://accounts.booth.pm/library/free_downloads?page={page}"),
                cancellationToken);
        }

        public async Task DownloadAsync(
            Downloadable downloadable,
            FileInfo destination,
            IProgress<DownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            using var response = await _httpClient.GetAsync(
                downloadable.DownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);

            response.EnsureSuccessStatusCode();

            var responseUrl = response.RequestMessage?.RequestUri;
            if (responseUrl?.AbsolutePath.TrimEnd('/') == "/users/sign_in")
            {
                throw new InvalidOperationException(
                    "BOOTH authentication is invalid. The download request was redirected to the sign-in page.");
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType;
            if (mediaType is "text/html" or "application/xhtml+xml")
            {
                throw new InvalidOperationException(
                    "BOOTH returned an HTML page instead of a downloadable file.");
            }

            await using var input = await response.Content
                .ReadAsStreamAsync()
                .ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            destination.Directory?.Create();

            var output = new FileStream(
                destination.FullName,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true);

            try
            {
                await using (output)
                {
                    var totalBytes = response.Content.Headers.ContentLength;
                    var downloadedBytes = 0L;
                    var buffer = new byte[81920];

                    progress?.Report(new DownloadProgress(0, totalBytes));

                    int count;
                    while ((count = await input.ReadAsync(
                                   buffer, 0, buffer.Length, cancellationToken)
                               .ConfigureAwait(false)) != 0)
                    {
                        await output.WriteAsync(
                                buffer, 0, count, cancellationToken)
                            .ConfigureAwait(false);

                        downloadedBytes += count;

                        progress?.Report(
                            new DownloadProgress(downloadedBytes, totalBytes));
                    }

                    await output.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch
            {
                File.Delete(destination.FullName);
                throw;
            }
        }

        private async Task<(Item[] Items, bool HasNextPage)> GetLibraryItemsAsync(
            Uri libraryUrl,
            CancellationToken cancellationToken)
        {
            var document = await FetchHtmlDocumentAsync(libraryUrl, cancellationToken);
            var documentNode = document.DocumentNode;

            documentNode.SelectSingleNodeOrThrow(
                "//*[@id='js-library-search-data']");

            var itemUrls = documentNode.SelectNodesOrEmpty(
                    $"//main//img[{BuildClassPredicate("l-library-item-thumbnail")}]")
                .Select(imageNode => imageNode.SelectSingleNodeOrThrow(
                    "ancestor::a[@href][1]"))
                .Select(linkNode => new Uri(
                    libraryUrl,
                    linkNode.GetDecodedAttributeValue("href")))
                .Distinct()
                .ToArray();

            var hasNextPage = documentNode.SelectNodesOrEmpty(
                    "//main//a[" +
                    "contains(concat(' ', normalize-space(@rel), ' '), ' next ') " +
                    "and @href]")
                .Select(linkNode => new Uri(
                    libraryUrl,
                    linkNode.GetDecodedAttributeValue("href")))
                .Any(url =>
                    url.Scheme == libraryUrl.Scheme &&
                    url.Host == libraryUrl.Host &&
                    url.AbsolutePath == libraryUrl.AbsolutePath);

            using var semaphore = new SemaphoreSlim(3);

            var tasks = itemUrls.Select(async itemUrl =>
            {
                await semaphore.WaitAsync(cancellationToken);

                try
                {
                    return await GetItemAsync(itemUrl, cancellationToken);
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var items = await Task.WhenAll(tasks);
            return (items.OfType<Item>().ToArray(), hasNextPage);
        }

        private async Task<Item?> GetItemAsync(
            Uri itemUrl,
            CancellationToken cancellationToken)
        {
            using var response = await _httpClient.GetAsync(itemUrl, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }

            var document = await ParseHtmlResponseAsync(response, cancellationToken);
            var documentNode = document.DocumentNode;

            if (documentNode.SelectSingleNode($"//main//*[{BuildClassPredicate("private-shop-footer")}]") != null)
            {
                return null;
            }

            var itemNode = documentNode.SelectSingleNodeOrThrow(
                "//*[@id='items' and @data-product-id]");

            var id = itemNode.GetDecodedAttributeValue("data-product-id");

            if (!long.TryParse(id, out _))
            {
                throw new InvalidOperationException($"The BOOTH item ID is invalid. URL: {itemUrl}");
            }

            var nameNode = itemNode.SelectSingleNodeOrThrow(
                $".//div[{BuildClassPredicate("summary")}]//h2");

            var descriptionNode = itemNode.SelectSingleNode(
                $".//div[{BuildClassPredicate("js-market-item-detail-description")}]");

            var thumbnailNode = documentNode.SelectSingleNodeOrThrow(
                "//meta[@property='og:image']");

            var shopLinkNode = itemNode.SelectSingleNodeOrThrow(
                ".//header//a[@data-product-list='from market_show via market_item_detail to shop_index']");

            var shopNameNode = shopLinkNode.SelectSingleNodeOrThrow("./span");

            var shopIconNode = shopLinkNode.SelectSingleNode("./img[@src]");

            var shop = new Shop(
                NormalizeText(shopNameNode.InnerText),
                shopIconNode == null
                    ? null
                    : new Uri(itemUrl, shopIconNode.GetDecodedAttributeValue("src")),
                new Uri(itemUrl, shopLinkNode.GetDecodedAttributeValue("href")));

            var variationsNode = itemNode.SelectSingleNodeOrThrow(
                ".//*[@id='variations']");

            var orderUrls = itemNode.SelectNodesOrEmpty(
                    ".//*[@id='js-item-order']//a[@href] | " +
                    ".//*[@id='variations']//a[@href]")
                .Select(linkNode => new Uri(
                    itemUrl,
                    linkNode.GetDecodedAttributeValue("href")))
                .Where(url =>
                    url is { Host: "accounts.booth.pm", Segments: { Length: 3 } } &&
                    url.Scheme == Uri.UriSchemeHttps &&
                    url.Segments[1] == "orders/" &&
                    long.TryParse(url.Segments[2].TrimEnd('/'), out _))
                .Distinct()
                .ToArray();

            var giftUrls = itemNode.SelectNodesOrEmpty(
                    ".//*[@id='js-item-gift']//a[@href]")
                .Select(linkNode => new Uri(
                    itemUrl,
                    linkNode.GetDecodedAttributeValue("href")))
                .Where(url =>
                    url is { Host: "booth.pm", Segments: { Length: 3 } } &&
                    url.Scheme == Uri.UriSchemeHttps &&
                    url.Segments[1] == "gifts/" &&
                    Guid.TryParse(url.Segments[2].TrimEnd('/'), out _))
                .Distinct()
                .ToArray();

            var files = new List<(string VariationId, Downloadable File)>();

            foreach (var orderUrl in orderUrls)
            {
                files.AddRange(await GetOrderDownloadablesAsync(
                    orderUrl,
                    id,
                    cancellationToken));
            }

            foreach (var giftUrl in giftUrls)
            {
                files.AddRange(await GetGiftDownloadablesAsync(
                    giftUrl,
                    cancellationToken));
            }

            var filesByVariation = files.ToLookup(
                entry => entry.VariationId,
                entry => entry.File);

            var variations = new List<Variation>();

            foreach (var variationNode in variationsNode.SelectNodesOrEmpty("./li"))
            {
                cancellationToken.ThrowIfCancellationRequested();

                var variationNameNode = variationNode.SelectSingleNode(
                    $".//div[{BuildClassPredicate("variation-name")}]");

                var variationIdNode = variationNode.SelectSingleNode(
                    ".//input[@name='cart_item[variation_id]']");

                var freeDownloadNodes = variationNode.SelectNodesOrEmpty(
                        ".//a[@title and starts-with(@href, " +
                        "'https://booth.pm/downloadables/')]")
                    .ToArray();

                var variationId = variationIdNode?.GetDecodedAttributeValue("value");

                if (string.IsNullOrWhiteSpace(variationId))
                {
                    var freeDownloadNode = freeDownloadNodes.FirstOrDefault()
                                           ?? throw new InvalidOperationException(
                                               $"The BOOTH variation ID could not be found. URL: {itemUrl}");

                    var freeDownloadUrl = new Uri(
                        itemUrl,
                        freeDownloadNode.GetDecodedAttributeValue("href"));

                    variationId = HttpUtility.ParseQueryString(
                        freeDownloadUrl.Query)["variation_id"];
                }

                if (variationId == null || string.IsNullOrWhiteSpace(variationId))
                {
                    throw new InvalidOperationException($"The BOOTH variation ID could not be found. URL: {itemUrl}");
                }

                var downloadables = filesByVariation[variationId].ToList();
                downloadables.AddRange(from downloadNode in freeDownloadNodes
                    let downloadUrl = new Uri(itemUrl, downloadNode.GetDecodedAttributeValue("href"))
                    select new Downloadable(downloadUrl.Segments.Last().TrimEnd('/'),
                        NormalizeText(downloadNode.GetAttributeValue("title", "")), downloadUrl));

                variations.Add(new Variation(
                    variationId,
                    NormalizeText(variationNameNode?.InnerText ?? ""),
                    downloadables
                        .GroupBy(file => file.Id)
                        .Select(group => group.First())
                        .ToArray()));
            }

            var variationIds = new HashSet<string>(
                variations.Select(variation => variation.Id));

            if (files.Any(entry => !variationIds.Contains(entry.VariationId)))
            {
                throw new InvalidOperationException(
                    $"An acquired variation was not found on the BOOTH item page. URL: {itemUrl}");
            }

            return new Item(
                id,
                NormalizeText(nameNode.InnerText),
                descriptionNode == null
                    ? ""
                    : ReplaceUrlsWithLinks(string.Join(
                        "\n\n",
                        new[] { descriptionNode }
                            .Concat(descriptionNode.ParentNode.SelectNodesOrEmpty(
                                $"following-sibling::div[1]/section/section[{BuildClassPredicate("shop__text")}]"))
                            .Select(node => HtmlEntity.DeEntitize(node.InnerText).Trim()))),
                itemUrl,
                new Uri(itemUrl, thumbnailNode.GetDecodedAttributeValue("content")),
                shop,
                variations.ToArray());
        }

        private async Task<(string VariationId, Downloadable File)[]> GetOrderDownloadablesAsync(
            Uri orderUrl,
            string itemId,
            CancellationToken cancellationToken)
        {
            var document = await FetchHtmlDocumentAsync(orderUrl, cancellationToken);
            var documentNode = document.DocumentNode;

            var fileRowNodes = documentNode.SelectNodesOrEmpty(
                $"//main//div[{BuildClassPredicate("sheet")}]" +
                $"[.//a[substring-after(@href, '/items/') = '{itemId}']]" +
                $"//div[{BuildClassPredicate("legacy-list-item")}]" +
                "[.//*[@data-test='downloadable' and @data-href]]");

            var files = new List<(string VariationId, Downloadable File)>();

            foreach (var fileRowNode in fileRowNodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var nameNode = fileRowNode.SelectSingleNodeOrThrow(".//b");

                var downloadNode = fileRowNode.SelectSingleNodeOrThrow(
                    ".//*[@data-test='downloadable' and @data-href]");

                var optionsNode = fileRowNode.SelectSingleNodeOrThrow(
                    ".//*[@data-dropdown-items]");

                using var options = JsonDocument.Parse(
                    optionsNode.GetDecodedAttributeValue("data-dropdown-items"));

                var deeplink = options.RootElement.EnumerateArray()
                                   .Select(option => option.GetProperty("deeplinkDownloadableUrl").GetString())
                                   .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                               ?? throw new InvalidOperationException(
                                   $"The BOOTH download deeplink could not be found. URL: {orderUrl}");

                var variationId = HttpUtility.ParseQueryString(
                    new Uri(deeplink).Query)["variation_id"];

                if (variationId == null || string.IsNullOrWhiteSpace(variationId))
                {
                    throw new InvalidOperationException($"The BOOTH variation ID could not be found. URL: {orderUrl}");
                }

                var downloadUrl = new Uri(
                    orderUrl,
                    downloadNode.GetDecodedAttributeValue("data-href"));

                files.Add((
                    variationId,
                    new Downloadable(
                        downloadUrl.Segments.Last().TrimEnd('/'),
                        NormalizeText(nameNode.InnerText),
                        downloadUrl)));
            }

            return files.ToArray();
        }

        private async Task<(string VariationId, Downloadable File)[]> GetGiftDownloadablesAsync(
            Uri giftUrl,
            CancellationToken cancellationToken)
        {
            var document = await FetchHtmlDocumentAsync(giftUrl, cancellationToken);
            var documentNode = document.DocumentNode;

            var downloadNodes = documentNode.SelectNodesOrEmpty(
                "//main//*[@data-test='downloadable' and @data-href]");

            var files = new List<(string VariationId, Downloadable File)>();

            foreach (var downloadNode in downloadNodes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var fileRowNode = downloadNode.SelectSingleNodeOrThrow(
                    $"ancestor::div[.//div[{BuildClassPredicate("whitespace-pre-line")}]][1]");

                var nameNode = fileRowNode.SelectSingleNodeOrThrow(
                    $".//div[{BuildClassPredicate("whitespace-pre-line")}]/div");

                var optionsNode = fileRowNode.SelectSingleNodeOrThrow(
                    ".//*[@data-dropdown-items]");

                using var options = JsonDocument.Parse(
                    optionsNode.GetDecodedAttributeValue("data-dropdown-items"));

                var deeplink = options.RootElement.EnumerateArray()
                                   .Select(option => option.GetProperty("deeplinkDownloadableUrl").GetString())
                                   .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
                               ?? throw new InvalidOperationException(
                                   $"The BOOTH download deeplink could not be found. URL: {giftUrl}");

                var variationId = HttpUtility.ParseQueryString(
                    new Uri(deeplink).Query)["variation_id"];

                if (variationId == null || string.IsNullOrWhiteSpace(variationId))
                {
                    throw new InvalidOperationException($"The BOOTH variation ID could not be found. URL: {giftUrl}");
                }

                var downloadUrl = new Uri(
                    giftUrl,
                    downloadNode.GetDecodedAttributeValue("data-href"));

                files.Add((
                    variationId,
                    new Downloadable(
                        downloadUrl.Segments.Last().TrimEnd('/'),
                        NormalizeText(nameNode.InnerText),
                        downloadUrl)));
            }

            return files.ToArray();
        }

        private async Task<HtmlDocument> FetchHtmlDocumentAsync(
            Uri url,
            CancellationToken cancellationToken)
        {
            using var response = await _httpClient.GetAsync(url, cancellationToken);
            return await ParseHtmlResponseAsync(response, cancellationToken);
        }

        private static async Task<HtmlDocument> ParseHtmlResponseAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken)
        {
            response.EnsureSuccessStatusCode();

            var responseUrl = response.RequestMessage?.RequestUri;
            if (responseUrl?.AbsolutePath.TrimEnd('/') == "/users/sign_in")
            {
                throw new InvalidOperationException(
                    "BOOTH authentication is invalid. The request was redirected to the sign-in page.");
            }

            var html = await response.Content.ReadAsStringAsync();
            cancellationToken.ThrowIfCancellationRequested();

            var document = new HtmlDocument();
            document.LoadHtml(html);

            return document;
        }

        private static string NormalizeText(string text)
        {
            return Regex.Replace(HtmlEntity.DeEntitize(text), @"\s+", " ").Trim();
        }

        private static string ReplaceUrlsWithLinks(string text)
        {
            var escaped = text.Replace("<", "<noparse><</noparse>");

            return Regex.Replace(
                escaped,
                @"https?://[^\s<>""'「」『』（）【】、。]+",
                match =>
                {
                    if (!Uri.TryCreate(match.Value, UriKind.Absolute, out var url) ||
                        string.IsNullOrEmpty(url.Host))
                    {
                        return match.Value;
                    }

                    return $"<a href=\"{url.AbsoluteUri}\">{match.Value}</a>";
                },
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static string BuildClassPredicate(string className)
        {
            return $"contains(concat(' ', normalize-space(@class), ' '), ' {className} ')";
        }

        public readonly struct DownloadProgress
        {
            public long DownloadedBytes { get; }
            public long? TotalBytes { get; }

            public DownloadProgress(long downloadedBytes, long? totalBytes)
            {
                DownloadedBytes = downloadedBytes;
                TotalBytes = totalBytes;
            }
        }
    }

    internal static class HtmlNodeExtensions
    {
        public static HtmlNode SelectSingleNodeOrThrow(this HtmlNode node, string xpath)
        {
            return node.SelectSingleNode(xpath) ??
                   throw new InvalidOperationException($"The required HTML element was not found: {xpath}");
        }

        public static IEnumerable<HtmlNode> SelectNodesOrEmpty(this HtmlNode node, string xpath)
        {
            return node.SelectNodes(xpath)?.AsEnumerable() ?? Enumerable.Empty<HtmlNode>();
        }

        public static string GetDecodedAttributeValue(this HtmlNode node, string name)
        {
            return HtmlEntity.DeEntitize(node.GetAttributeValue(name, ""));
        }
    }
}