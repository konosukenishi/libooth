#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Libooth.Editor.Booth;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public sealed class DownloadableWindow : EditorWindow
    {
        private const string UnityPackageExtension = ".unitypackage";
        private const string ZipExtension = ".zip";

        private const string SaveDirectoryKey = "dev.konosuke.libooth.SaveDirectory";
        
        public Downloadable? Downloadable { get; private set; }

        [SerializeField] private VisualTreeAsset? uxml;
        [SerializeField] private Texture2D? packageIcon;
        [SerializeField] private Texture2D? folderIcon;

        private RemoteImage _thumbnailImage = null!;
        private Label _titleLabel = null!;
        private VisualElement _progressContainer = null!;
        private ProgressBar _progressBar = null!;
        private Label _progressTextLabel = null!;
        private VisualElement _bodyContainer = null!;
        private TreeView _unityPackageTreeView = null!;
        private Button _saveButton = null!;
        private Button _cancelButton = null!;
        private Button _importButton = null!;
        
        private readonly List<(string Name, int Index)> _unityPackages = new();
        
        private readonly HashSet<int> _selectedUnityPackageIndices = new();

        private readonly TaskCompletionSource<bool> _guiCreated =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private CancellationTokenSource? _cancellationTokenSource;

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

                _progressContainer = rootVisualElement.Q("progress");
                _progressBar = rootVisualElement.Q<ProgressBar>("progress-bar");
                _progressTextLabel = rootVisualElement.Q<Label>("progress-text");
                _thumbnailImage = rootVisualElement.Q<RemoteImage>("thumbnail");
                _titleLabel = rootVisualElement.Q<Label>("title");
                _bodyContainer = rootVisualElement.Q<VisualElement>("body");
                _unityPackageTreeView = rootVisualElement.Q<TreeView>("unity-packages");
                _saveButton = rootVisualElement.Q<Button>("save");
                _cancelButton = rootVisualElement.Q<Button>("cancel");
                _importButton = rootVisualElement.Q<Button>("import");

                _unityPackageTreeView.makeItem = () =>
                {
                    var rowContainer = new VisualElement();
                    rowContainer.AddToClassList("unity-package");

                    var toggle = new Toggle();
                    toggle.RegisterValueChangedCallback(change =>
                    {
                        foreach (var index in (int[])rowContainer.userData)
                        {
                            if (change.newValue)
                            {
                                _selectedUnityPackageIndices.Add(index);
                            }
                            else
                            {
                                _selectedUnityPackageIndices.Remove(index);
                            }
                        }

                        UpdateControls();
                        _unityPackageTreeView.RefreshItems();
                    });

                    var iconImage = new Image
                    {
                        scaleMode = ScaleMode.ScaleToFit,
                        pickingMode = PickingMode.Ignore
                    };

                    var nameLabel = new Label
                    {
                        name = "name",
                        pickingMode = PickingMode.Ignore
                    };

                    rowContainer.Add(toggle);
                    rowContainer.Add(iconImage);
                    rowContainer.Add(nameLabel);

                    return rowContainer;
                };

                _unityPackageTreeView.bindItem = (rowContainer, index) =>
                {
                    var item = _unityPackageTreeView
                        .GetItemDataForIndex<UnityPackageTreeViewItem>(index);

                    rowContainer.userData = item.Indices;
                    rowContainer.tooltip = item.Name;

                    var count = item.Indices.Count(_selectedUnityPackageIndices.Contains);
                    var toggle = rowContainer.Q<Toggle>();

                    toggle.SetValueWithoutNotify(count == item.Indices.Length);
                    toggle.showMixedValue = count > 0 && count < item.Indices.Length;

                    rowContainer.Q<Image>().image = _unityPackageTreeView.GetChildrenIdsForIndex(index).Any()
                        ? folderIcon
                        : packageIcon;

                    rowContainer.Q<Label>("name").text = item.Name;
                };

                _saveButton.clicked += OnSaveClicked;
                _cancelButton.clicked += Close;
                _importButton.clicked += OnImportButtonClicked;

                UpdateControls();
                _guiCreated.TrySetResult(true);
            }
            catch (Exception exception)
            {
                _guiCreated.TrySetException(exception);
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

            try
            {
                await _guiCreated.Task;
                cancellationToken.ThrowIfCancellationRequested();
                
                _unityPackages.Clear();
                _selectedUnityPackageIndices.Clear();

                titleContent = new GUIContent(downloadable.Name);

                _thumbnailImage.Source = thumbnailUrl;
                _thumbnailImage.style.display =
                    thumbnailUrl == null ? DisplayStyle.None : DisplayStyle.Flex;
                _titleLabel.text = downloadable.Name;
                _titleLabel.tooltip = downloadable.Name;

                _progressContainer.style.display = DisplayStyle.Flex;
                _progressBar.style.display = DisplayStyle.Flex;
                _progressBar.value = 0;
                _progressTextLabel.text = "Loading...";

                _bodyContainer.style.display = DisplayStyle.None;
                _unityPackageTreeView.SetRootItems(
                    new List<TreeViewItemData<UnityPackageTreeViewItem>>());

                UpdateControls();
                
                FileInfo? downloadedFile = null;

                var progress = new Progress<BoothClient.DownloadProgress>(value =>
                {
                    if (this == null ||
                        cancellationToken.IsCancellationRequested ||
                        _cancellationTokenSource?.Token != cancellationToken ||
                        downloadedFile != null)
                    {
                        return;
                    }

                    if (value.TotalBytes is > 0)
                    {
                        var fraction = (double)value.DownloadedBytes / value.TotalBytes;

                        _progressBar.value = (float)(fraction * 100);
                        _progressTextLabel.text = $"Downloading: {fraction:P0}";
                    }
                    else
                    {
                        _progressTextLabel.text =
                            $"Downloaded: {value.DownloadedBytes / 1048576d:F1}MB";
                    }
                });

                downloadedFile = await DownloadCache.Local.GetCacheOrDownloadAsync(
                    client,
                    downloadable,
                    progress,
                    cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                _progressBar.value = 100;
                _progressTextLabel.text = "Reading Unity packages...";

                var unityPackages = await Task.Run(
                    () => FindUnityPackages(downloadedFile, downloadable.Name, cancellationToken),
                    cancellationToken);

                cancellationToken.ThrowIfCancellationRequested();

                _unityPackages.AddRange(unityPackages);
                RebuildUnityPackagesTreeView();

                _progressContainer.style.display = DisplayStyle.None;

                _bodyContainer.style.display = DisplayStyle.Flex;
                _bodyContainer.EnableInClassList("empty", _unityPackages.Count == 0);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Cancellation is an expected outcome.
            }
            catch (Exception exception)
            {
                if (this != null &&
                    !cancellationToken.IsCancellationRequested &&
                    _progressBar != null &&
                    _progressTextLabel != null)
                {
                    _progressBar.style.display = DisplayStyle.None;
                    _progressTextLabel.text = "Could not download or read this file.";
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
                        UpdateControls();
                    }
                }
            }
        }

        private void RebuildUnityPackagesTreeView()
        {
            var nextId = 0;

            var unityPackagePaths = _unityPackages
                .Select(unityPackage => (
                    Segments: unityPackage.Name.Replace('\\', '/')
                        .Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries),
                    unityPackage.Index))
                .ToArray();

            _unityPackageTreeView.SetRootItems(CreateTreeItems(unityPackagePaths, 0));
            _unityPackageTreeView.Rebuild();
            _unityPackageTreeView.ExpandAll();

            return;

            List<TreeViewItemData<UnityPackageTreeViewItem>> CreateTreeItems(
                (string[] Segments, int Index)[] packagePaths,
                int depth)
            {
                var folders = packagePaths
                    .Where(packagePath => packagePath.Segments.Length > depth + 1)
                    .GroupBy(
                        packagePath => packagePath.Segments[depth],
                        StringComparer.OrdinalIgnoreCase)
                    .Select(folder =>
                    {
                        var children = folder.ToArray();

                        return new TreeViewItemData<UnityPackageTreeViewItem>(
                            nextId++,
                            new UnityPackageTreeViewItem(
                                folder.Key,
                                children.Select(packagePath => packagePath.Index).ToArray()),
                            CreateTreeItems(children, depth + 1));
                    });

                var files = packagePaths
                    .Where(packagePath => packagePath.Segments.Length == depth + 1)
                    .Select(packagePath => new TreeViewItemData<UnityPackageTreeViewItem>(
                        nextId++,
                        new UnityPackageTreeViewItem(
                            packagePath.Segments[depth],
                            new[] { packagePath.Index })));

                return folders.Concat(files).ToList();
            }
        }

        private void OnSaveClicked()
        {
            if (Downloadable is not { } downloadable ||
                _cancellationTokenSource != null)
            {
                return;
            }

            try
            {
                var downloadedFile = DownloadCache.Local.GetCacheOrThrow(downloadable);
                var directory = EditorPrefs.GetString(SaveDirectoryKey, "");

                var path = EditorUtility.SaveFilePanel(
                    "Save download",
                    Directory.Exists(directory) ? directory : "",
                    Downloadable!.Name,
                    "");

                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                EditorPrefs.SetString(
                    SaveDirectoryKey,
                    Path.GetDirectoryName(path));

                downloadedFile.CopyTo(path, overwrite: true);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);

                EditorUtility.DisplayDialog(
                    "Save failed",
                    "Could not save the downloaded file. See the Console for details.",
                    "OK");
            }
            finally
            {
                UpdateControls();
            }
        }

        private void OnImportButtonClicked()
        {
            if (Downloadable is not { } downloadable ||
                _cancellationTokenSource != null)
            {
                return;
            }

            var unityPackages = _unityPackages
                .Where(unityPackage => _selectedUnityPackageIndices.Contains(unityPackage.Index))
                .ToArray();

            try
            {
                var downloadedFile = DownloadCache.Local.GetCacheOrThrow(downloadable);
                
                using var zipArchive = Path.GetExtension(downloadable.Name).Equals(
                    ZipExtension,
                    StringComparison.OrdinalIgnoreCase)
                    ? ZipFile.OpenRead(downloadedFile.FullName)
                    : null;

                foreach (var unityPackage in unityPackages)
                {
                    var temporaryFile = new FileInfo(Path.Combine(
                        Path.GetTempPath(),
                        $"dev.konosuke.libooth-{Guid.NewGuid():N}{UnityPackageExtension}"));

                    try
                    {
                        if (zipArchive == null)
                        {
                            downloadedFile.CopyTo(temporaryFile.FullName);
                        }
                        else
                        {
                            var zipEntry = zipArchive.Entries[unityPackage.Index];

                            if (zipEntry.FullName != unityPackage.Name)
                            {
                                throw new InvalidDataException(
                                    "The cached archive has changed. Reopen this window.");
                            }

                            zipEntry.ExtractToFile(temporaryFile.FullName);
                        }

                        ImportAndDeleteUnityPackage(temporaryFile);
                    }
                    catch
                    {
                        File.Delete(temporaryFile.FullName);
                        throw;
                    }
                }
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);

                EditorUtility.DisplayDialog(
                    "Import failed",
                    "Could not import the selected Unity package(s). See the Console for details.",
                    "OK");
            }
            finally
            {
                UpdateControls();
            }
        }

        private void UpdateControls()
        {
            if (_saveButton == null ||
                _unityPackageTreeView == null ||
                _importButton == null)
            {
                return;
            }

            var ready = Downloadable is { } downloadable &&
                            DownloadCache.Local.IsCached(downloadable.Id) &&
                            _cancellationTokenSource == null;
            
            _saveButton.SetEnabled(ready);
            _unityPackageTreeView.SetEnabled(ready);
            _importButton.SetEnabled(
                ready && _selectedUnityPackageIndices.Count > 0);
        }

        private void OnEnable()
        {
            DownloadCache.Local.Changed += UpdateControls;
        }

        private void OnFocus()
        {
            UpdateControls();
        }

        private void OnDisable()
        {
            DownloadCache.Local.Changed -= UpdateControls;
            
            _cancellationTokenSource?.Cancel();
            _guiCreated.TrySetCanceled();
        }

        private static List<(string Name, int Index)> FindUnityPackages(
            FileInfo downloadedFile,
            string downloadableName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var unityPackages = new List<(string Name, int Index)>();
            var extension = Path.GetExtension(downloadableName);

            if (extension.Equals(
                    UnityPackageExtension,
                    StringComparison.OrdinalIgnoreCase))
            {
                unityPackages.Add((downloadableName, 0));
            }
            else if (extension.Equals(
                         ZipExtension,
                         StringComparison.OrdinalIgnoreCase))
            {
                using var zipArchive = ZipFile.OpenRead(downloadedFile.FullName);

                for (var index = 0; index < zipArchive.Entries.Count; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var zipEntry = zipArchive.Entries[index];

                    if (!string.IsNullOrEmpty(zipEntry.Name) &&
                        Path.GetExtension(zipEntry.Name).Equals(
                            UnityPackageExtension,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        unityPackages.Add((zipEntry.FullName, index));
                    }
                }
            }

            return unityPackages;
        }

        private static void ImportAndDeleteUnityPackage(FileInfo file)
        {
            var fileName = Path.GetFileNameWithoutExtension(file.Name);

            AssetDatabase.importPackageCompleted += Cleanup;
            AssetDatabase.importPackageCancelled += Cleanup;
            AssetDatabase.importPackageFailed += Failed;

            try
            {
                AssetDatabase.ImportPackage(file.FullName, false);
            }
            catch
            {
                Cleanup(fileName);
                throw;
            }

            return;

            void Cleanup(string packageName)
            {
                if (Path.GetFileNameWithoutExtension(packageName) != fileName)
                {
                    return;
                }

                AssetDatabase.importPackageCompleted -= Cleanup;
                AssetDatabase.importPackageCancelled -= Cleanup;
                AssetDatabase.importPackageFailed -= Failed;

                try
                {
                    file.Delete();
                }
                catch (Exception exception)
                {
                    Debug.LogError(exception);
                }
            }

            void Failed(string packageName, string error)
            {
                if (Path.GetFileNameWithoutExtension(packageName) != fileName)
                {
                    return;
                }

                Debug.LogError($"Unity package import failed: {error}");
                Cleanup(packageName);
            }
        }

        private sealed class UnityPackageTreeViewItem
        {
            public string Name { get; }
            public int[] Indices { get; }

            public UnityPackageTreeViewItem(string name, int[] indices)
            {
                Name = name;
                Indices = indices;
            }
        }
    }
}