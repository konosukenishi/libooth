#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Booth;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Button = UnityEngine.UIElements.Button;
using Image = UnityEngine.UIElements.Image;
using Label = UnityEngine.UIElements.Label;
using TreeView = UnityEngine.UIElements.TreeView;

namespace Libooth.Editor.UI
{
    public sealed class DownloadableWindow : EditorWindow
    {
        private const string ZipExtension = ".zip";
        private const string PngExtension = ".png";
        private const string JpgExtension = ".jpg";
        private const string JpegExtension = ".jpeg";
        private const string UnityPackageExtension = ".unitypackage";

        private const string SaveDirectoryKey = "dev.konosuke.libooth.SaveDirectory";

        public Downloadable? Downloadable { get; private set; }

        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private Texture2D? folderIcon;
        [SerializeField] private Texture2D? packageIcon;
        [SerializeField] private Texture2D? imageIcon;

        private RemoteImage _thumbnailImage = null!;
        private Label _titleLabel = null!;
        private VisualElement _progressContainer = null!;
        private ProgressBar _progressBar = null!;
        private Label _progressTextLabel = null!;
        private VisualElement _bodyContainer = null!;
        private TreeView _fileTreeView = null!;
        private Button _saveButton = null!;
        private Button _importButton = null!;
        private Button _applyTextureButton = null!;
        private Button _closeButton = null!;

        private FileSystemInfo? SelectedItem => _fileTreeView.selectedItem as FileSystemInfo;
        private DirectoryInfo? _extractionDirectory;

        private CancellationTokenSource? _cancellationTokenSource;

        private readonly TaskCompletionSource<bool> _createGuiTaskCompletionSource = new();

        private static bool IsImage(string fileName)
        {
            var extension = Path.GetExtension(fileName);

            return extension.Equals(PngExtension, StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(JpgExtension, StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(JpegExtension, StringComparison.OrdinalIgnoreCase);
        }

        public void CreateGUI()
        {
            minSize = new Vector2(320, 420);
            rootVisualElement.Clear();

            try
            {
                if (uxml == null)
                {
                    throw new InvalidOperationException("UXML is not assigned.");
                }

                uxml.CloneTree(rootVisualElement);
                rootVisualElement.LocalizeTextElements();

                _thumbnailImage = rootVisualElement.Q<RemoteImage>("thumbnail");
                _titleLabel = rootVisualElement.Q<Label>("title");
                _progressContainer = rootVisualElement.Q<VisualElement>("progress");
                _progressBar = rootVisualElement.Q<ProgressBar>("progress-bar");
                _progressTextLabel = rootVisualElement.Q<Label>("progress-text");
                _bodyContainer = rootVisualElement.Q<VisualElement>("body");
                _fileTreeView = rootVisualElement.Q<TreeView>("files");
                _saveButton = rootVisualElement.Q<Button>("save");
                _importButton = rootVisualElement.Q<Button>("import");
                _applyTextureButton = rootVisualElement.Q<Button>("apply-texture");
                _closeButton = rootVisualElement.Q<Button>("close");

                rootVisualElement.RegisterCallback<KeyDownEvent>(evt =>
                {
                    if (evt.keyCode != KeyCode.Escape)
                    {
                        return;
                    }

                    evt.PreventDefault();
                    evt.StopPropagation();

                    if (_cancellationTokenSource != null)
                    {
                        return;
                    }

                    Close();
                }, TrickleDown.TrickleDown);

                _fileTreeView.selectionChanged += _ => UpdateFooter();

                _fileTreeView.itemsChosen += _ =>
                {
                    if (_fileTreeView.selectedIndex < 0)
                    {
                        return;
                    }

                    var itemId = _fileTreeView.GetIdForIndex(_fileTreeView.selectedIndex);
                    switch (SelectedItem)
                    {
                        case DirectoryInfo when _fileTreeView.IsExpanded(itemId):
                            _fileTreeView.CollapseItem(itemId, collapseAllChildren: false);
                            break;
                        case DirectoryInfo:
                            _fileTreeView.ExpandItem(itemId);
                            break;
                        case FileInfo file:
                            EditorUtility.OpenWithDefaultApp(file.FullName);
                            break;
                    }
                };

                _fileTreeView.makeItem = () =>
                {
                    var itemContainer = new VisualElement();
                    itemContainer.AddToClassList("files-item");
                    itemContainer.Add(new Image { scaleMode = ScaleMode.ScaleToFit });
                    itemContainer.Add(new Label());
                    return itemContainer;
                };

                _fileTreeView.bindItem = (element, index) =>
                {
                    var fileSystemInfo = _fileTreeView.GetItemDataForIndex<FileSystemInfo>(index);

                    element.Q<Image>().image = fileSystemInfo switch
                    {
                        DirectoryInfo => folderIcon,
                        FileInfo fileInfo when fileInfo.Extension.Equals(
                            UnityPackageExtension,
                            StringComparison.OrdinalIgnoreCase) => packageIcon,
                        FileInfo fileInfo when fileInfo.Extension.Equals(
                            PngExtension,
                            StringComparison.OrdinalIgnoreCase) => imageIcon,
                        FileInfo fileInfo when fileInfo.Extension.Equals(
                            JpgExtension,
                            StringComparison.OrdinalIgnoreCase) => imageIcon,
                        FileInfo fileInfo when fileInfo.Extension.Equals(
                            JpegExtension,
                            StringComparison.OrdinalIgnoreCase) => imageIcon,
                        _ => EditorGUIUtility.IconContent("DefaultAsset Icon").image
                    };

                    element.Q<Label>().text = fileSystemInfo.Name;
                };

                _saveButton.clicked += OnSaveButtonClicked;

                _importButton.clicked += OnImportButtonClicked;

                _applyTextureButton.clicked += OnApplyTextureButtonClicked;

                _closeButton.clicked += Close;

                _createGuiTaskCompletionSource.TrySetResult(true);

                UpdateFooter();
            }
            catch (Exception exception)
            {
                _createGuiTaskCompletionSource.SetException(exception);
            }
        }

        public async Task LoadDownloadableAsync(
            BoothClient client,
            Downloadable downloadable,
            Uri? thumbnailUrl = null)
        {
            _cancellationTokenSource?.Cancel();

            using var cancellationTokenSource = new CancellationTokenSource();
            _cancellationTokenSource = cancellationTokenSource;

            var cancellationToken = cancellationTokenSource.Token;

            Downloadable = downloadable;

            DirectoryInfo? extractionDirectory = null;

            try
            {
                await _createGuiTaskCompletionSource.Task;
                cancellationToken.ThrowIfCancellationRequested();
                ClearExtraction();

                titleContent = new GUIContent(downloadable.Name);

                _thumbnailImage.Source = thumbnailUrl;
                _thumbnailImage.style.display =
                    thumbnailUrl == null ? DisplayStyle.None : DisplayStyle.Flex;

                _titleLabel.text = downloadable.Name;
                _titleLabel.tooltip = downloadable.Name;

                _progressContainer.style.display = DisplayStyle.Flex;

                _progressBar.value = 0;
                _progressBar.style.display = DisplayStyle.Flex;

                _progressTextLabel.text = L10n.Tr("Loading...");

                _bodyContainer.style.display = DisplayStyle.None;

                _fileTreeView.ClearSelection();
                _fileTreeView.SetRootItems(new List<TreeViewItemData<FileSystemInfo>>());


                var progress = new Progress<BoothClient.DownloadProgress>();
                progress.ProgressChanged += OnProgressChanged;

                FileInfo? downloadedFile;

                try
                {
                    downloadedFile = await DownloadCache.Local.GetCacheOrDownloadAsync(
                        client, downloadable, progress, cancellationToken);
                }
                finally
                {
                    progress.ProgressChanged -= OnProgressChanged;
                }

                cancellationToken.ThrowIfCancellationRequested();

                _progressBar.value = 100;

                _progressTextLabel.text = L10n.Tr("Reading files...");

                extractionDirectory = Directory.CreateDirectory(FileUtil.GetUniqueTempPathInProject());

                await Task.Run(async () =>
                {
                    if (!Path.GetExtension(downloadable.Name).Equals(ZipExtension, StringComparison.OrdinalIgnoreCase))
                    {
                        var file = new FileInfo(Path.Combine(extractionDirectory.FullName, downloadable.Name));

                        await using var inputStream = downloadedFile.OpenRead();
                        await using var outputStream = file.Open(FileMode.CreateNew, FileAccess.Write, FileShare.None);

                        await inputStream.CopyToAsync(outputStream, 81920, cancellationToken);

                        return;
                    }

                    await using var stream = new FileStream(
                        downloadedFile.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);

                    using var archive = new ZipArchive(
                        stream, ZipArchiveMode.Read, leaveOpen: true, new ArchiveNameEncoding());

                    var extractionPath = extractionDirectory.FullName;

                    if (archive.Entries
                            .Where(entry => !string.IsNullOrEmpty(entry.Name))
                            .Select(entry => entry.FullName.Split('/')[0])
                            .Distinct(StringComparer.Ordinal)
                            .Count() != 1 ||
                        archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name))
                            .Any(entry => !entry.FullName.Contains("/")))
                    {
                        extractionPath = Path.Combine(
                            extractionDirectory.FullName,
                            Path.GetFileNameWithoutExtension(downloadable.Name));
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    archive.ExtractToDirectory(extractionPath);
                }, cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                _extractionDirectory = extractionDirectory;
                extractionDirectory = null;

                await UpdateFileTreeViewAsync(cancellationToken);

                _progressContainer.style.display = DisplayStyle.None;

                _bodyContainer.style.display = DisplayStyle.Flex;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancellation is an expected outcome.
            }
            catch (Exception exception)
            {
                if (this != null &&
                    !cancellationToken.IsCancellationRequested &&
                    _createGuiTaskCompletionSource.Task.IsCompletedSuccessfully)
                {
                    _progressBar.style.display = DisplayStyle.None;
                    _progressTextLabel.text = L10n.Tr("Could not download or read this file.");
                }

                Debug.LogException(exception);
            }
            finally
            {
                if (ReferenceEquals(_cancellationTokenSource, cancellationTokenSource))
                {
                    _cancellationTokenSource = null;

                    if (this != null)
                    {
                        UpdateFooter();
                    }
                }

                if (extractionDirectory != null && ReferenceEquals(extractionDirectory, _extractionDirectory))
                {
                    _extractionDirectory = null;
                }

                if (extractionDirectory != null && Directory.Exists(extractionDirectory.FullName))
                {
                    extractionDirectory.Delete(recursive: true);
                }
            }

            return;

            void OnProgressChanged(object? sender, BoothClient.DownloadProgress value)
            {
                if (this == null || cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                if (value.TotalBytes > 0)
                {
                    var fraction = (double)value.DownloadedBytes / value.TotalBytes;

                    _progressBar.value = (float)(fraction * 100);
                    _progressTextLabel.text = string.Format(
                        L10n.Tr("Downloading: {0:P0}"), fraction);
                }
                else
                {
                    _progressTextLabel.text = string.Format(
                        L10n.Tr("Downloaded: {0:F1}MB"), value.DownloadedBytes / 1048576d);
                }
            }
        }

        private async Task UpdateFileTreeViewAsync(CancellationToken cancellationToken)
        {
            var nextId = 0;

            var directory = _extractionDirectory ?? throw new InvalidOperationException("No extraction directory.");
            var rootItems = await Task.Run(() => CreateTreeItems(directory), cancellationToken);

            cancellationToken.ThrowIfCancellationRequested();

            _fileTreeView.SetRootItems(rootItems);
            _fileTreeView.Rebuild();
            _fileTreeView.ExpandAll();

            if (rootItems.Count > 0)
            {
                _fileTreeView.SetSelectionById(rootItems[0].id);
            }

            _bodyContainer.EnableInClassList("empty", rootItems.Count == 0);

            return;

            List<TreeViewItemData<FileSystemInfo>> CreateTreeItems(DirectoryInfo directoryInfo)
            {
                var result = new List<TreeViewItemData<FileSystemInfo>>();
                var entries = directoryInfo.EnumerateFileSystemInfos()
                    .OrderBy(entry => entry is FileInfo)
                    .ThenBy(entry => entry.Name, StringComparer.Ordinal);

                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var id = nextId++;
                    var children = entry is DirectoryInfo subdirectoryInfo ? CreateTreeItems(subdirectoryInfo) : null;
                    result.Add(new TreeViewItemData<FileSystemInfo>(id, entry, children));
                }

                return result;
            }
        }

        private void UpdateFooter()
        {
            if (!_createGuiTaskCompletionSource.Task.IsCompleted)
            {
                return;
            }

            var isLoaded = _extractionDirectory != null && _cancellationTokenSource == null;

            _saveButton.SetEnabled(isLoaded && SelectedItem != null);

            _fileTreeView.SetEnabled(isLoaded);

            var selectedFileInfo = isLoaded ? SelectedItem as FileInfo : null;

            _importButton.style.display =
                selectedFileInfo?.Extension.Equals(UnityPackageExtension, StringComparison.OrdinalIgnoreCase) == true
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;

            _applyTextureButton.style.display = selectedFileInfo != null && IsImage(selectedFileInfo.Name)
                ? DisplayStyle.Flex
                : DisplayStyle.None;
        }

        private void ClearExtraction()
        {
            var extractionDirectory = _extractionDirectory;
            _extractionDirectory = null;
            extractionDirectory?.Delete(recursive: true);
        }

        private void OnDisable()
        {
            _cancellationTokenSource?.Cancel();
            _createGuiTaskCompletionSource.TrySetCanceled();
            ClearExtraction();
        }

        private void OnSaveButtonClicked()
        {
            if (SelectedItem is not { } fileSystemInfo)
            {
                return;
            }

            var previousDirectory = EditorPrefs.GetString(SaveDirectoryKey, "");
            var initialDirectory = Directory.Exists(previousDirectory) ? previousDirectory : "";

            var destination = fileSystemInfo is DirectoryInfo
                ? EditorUtility.SaveFolderPanel(L10n.Tr("Save folder as"), initialDirectory, fileSystemInfo.Name)
                : EditorUtility.SaveFilePanel(L10n.Tr("Save file as"), initialDirectory, fileSystemInfo.Name, "");

            if (string.IsNullOrEmpty(destination)) return;

            try
            {
                if (fileSystemInfo is DirectoryInfo)
                {
                    if (Directory.Exists(destination) || File.Exists(destination))
                    {
                        throw new IOException(L10n.Tr("Choose a new folder name."));
                    }

                    FileUtil.CopyFileOrDirectory(fileSystemInfo.FullName, destination);
                }
                else
                {
                    File.Copy(fileSystemInfo.FullName, destination, overwrite: true);
                }

                EditorPrefs.SetString(SaveDirectoryKey, Path.GetDirectoryName(destination));
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog(
                    L10n.Tr("Save failed"),
                    L10n.Tr("Could not save this file. See the Console for details."),
                    L10n.Tr("OK"));
            }
        }

        private void OnImportButtonClicked()
        {
            if (SelectedItem is not FileInfo fileInfo ||
                !fileInfo.Extension.Equals(UnityPackageExtension, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                AssetDatabase.ImportPackage(fileInfo.FullName, interactive: true);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorUtility.DisplayDialog(
                    L10n.Tr("Import failed"),
                    L10n.Tr("Could not import this Unity package. See the Console for details."),
                    L10n.Tr("OK"));
            }
        }

        private void OnApplyTextureButtonClicked()
        {
            if (SelectedItem is not FileInfo fileInfo || !IsImage(fileInfo.Name))
            {
                return;
            }

            var existingWindow = Resources.FindObjectsOfTypeAll<ApplyTextureWindow>()
                .FirstOrDefault(window => window.DownloadedFilePath == fileInfo.FullName);

            if (existingWindow != null)
            {
                existingWindow.Focus();
                return;
            }

            var window = CreateInstance<ApplyTextureWindow>();

            window.LoadDownloaded(fileInfo.FullName, fileInfo.Name, File.ReadAllBytes(fileInfo.FullName));

            window.ShowUtility();
            window.position = new Rect(
                position.center.x - 200f,
                position.center.y - 240f,
                400,
                480);
        }

        private sealed class ArchiveNameEncoding : UTF8Encoding
        {
            public ArchiveNameEncoding() : base(false, true)
            {
            }

            public override string GetString(byte[] bytes, int index, int count)
            {
                try
                {
                    return base.GetString(bytes, index, count);
                }
                catch (DecoderFallbackException)
                {
                    return GetEncoding(932).GetString(bytes, index, count);
                }
            }
        }
    }
}