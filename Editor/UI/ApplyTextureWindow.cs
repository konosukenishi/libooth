#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public sealed class ApplyTextureWindow : EditorWindow
    {
        public string? DownloadedFilePath { get; private set; }
        
        private Material? Material => _materialField.value as Material;

        [SerializeField] private VisualTreeAsset? uxml;

        private Image _previewImage = null!;
        private ObjectField _materialField = null!;
        private DropdownField _texturePropertyField = null!;
        private Slider _opacitySlider = null!;
        private Toggle _overlayToggle = null!;
        private Button _cancelButton = null!;
        private Button _applyButton = null!;

        private byte[] _downloadedBytes = Array.Empty<byte>();
        private string _downloadedFileName = string.Empty;

        private Color32[]? _downloadedPreviewPixels;
        private int _downloadedPreviewWidth;
        private int _downloadedPreviewHeight;

        private Color32[]? _existingPreviewPixels;
        private int _existingPreviewWidth;
        private int _existingPreviewHeight;

        private Texture? _previewTexture;
        private IVisualElementScheduledItem? _previewUpdateTask;
        private bool _isPreviewUpdatePending;

        private static Texture2D DecodeBytesToTexture(byte[] bytes)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);

            if (texture.LoadImage(bytes))
            {
                return texture;
            }

            DestroyImmediate(texture);
            throw new InvalidDataException("The image data is invalid or unsupported.");
        }

        private static (Color32[] pixels, int width, int height) DownsampleTextureToPreviewPixels(Texture2D texture)
        {
            var scale = Math.Min(1f, 512f / Math.Max(texture.width, texture.height));
            var width = Math.Max(1, Mathf.RoundToInt(texture.width * scale));
            var height = Math.Max(1, Mathf.RoundToInt(texture.height * scale));

            var originalPixels = texture.GetPixels32();
            var pixels = new Color32[width * height];

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var originalX = x * texture.width / width;
                    var originalY = y * texture.height / height;

                    pixels[y * width + x] = originalPixels[originalY * texture.width + originalX];
                }
            }

            return (pixels, width, height);
        }

        private static Color32[] CompositePixels(
            Color32[]? backgroundPixels,
            int backgroundWidth,
            int backgroundHeight,
            Color32[] foregroundPixels,
            int foregroundWidth,
            int foregroundHeight,
            int resultWidth,
            int resultHeight,
            float opacity
        )
        {
            var resultPixels = new Color32[resultWidth * resultHeight];
            var hasBackground = backgroundPixels != null;

            for (var y = 0; y < resultHeight; y++)
            {
                for (var x = 0; x < resultWidth; x++)
                {
                    var index = y * resultWidth + x;

                    var foregroundX = x * foregroundWidth / resultWidth;
                    var foregroundY = y * foregroundHeight / resultHeight;

                    if (!hasBackground)
                    {
                        var foreground = foregroundPixels[foregroundY * foregroundWidth + foregroundX];
                        foreground.a = (byte)(foreground.a * opacity);
                        resultPixels[index] = foreground;
                        continue;
                    }

                    var backgroundX = x * backgroundWidth / resultWidth;
                    var backgroundY = y * backgroundHeight / resultHeight;

                    var top = (Color)foregroundPixels[foregroundY * foregroundWidth + foregroundX];
                    top.a *= opacity;

                    var bottom = (Color)backgroundPixels![backgroundY * backgroundWidth + backgroundX];

                    var alpha = top.a + bottom.a * (1f - top.a);
                    var color = alpha > 0f
                        ? (top * top.a + bottom * bottom.a * (1f - top.a)) / alpha
                        : Color.clear;

                    color.a = alpha;
                    resultPixels[index] = color;
                }
            }

            return resultPixels;
        }

        public void CreateGUI()
        {
            minSize = new Vector2(400, 480);
            rootVisualElement.Clear();

            if (uxml == null)
            {
                Debug.LogError("UXML is not assigned.");
                return;
            }

            uxml.CloneTree(rootVisualElement);
            rootVisualElement.LocalizeTextElements();

            _previewImage = rootVisualElement.Q<Image>("preview");
            _materialField = rootVisualElement.Q<ObjectField>("material");
            _texturePropertyField = rootVisualElement.Q<DropdownField>("texture-property");
            _opacitySlider = rootVisualElement.Q<Slider>("opacity");
            _overlayToggle = rootVisualElement.Q<Toggle>("overlay");
            _cancelButton = rootVisualElement.Q<Button>("cancel");
            _applyButton = rootVisualElement.Q<Button>("apply");

            _materialField.RegisterValueChangedCallback(_ =>
            {
                UpdateTexturePropertyField();
                ClearExistingPreview();
                _isPreviewUpdatePending = true;
                SchedulePreviewUpdate();
            });

            _materialField.allowSceneObjects = false;

            _texturePropertyField.RegisterValueChangedCallback(_ =>
            {
                ClearExistingPreview();
                _isPreviewUpdatePending = true;
                SchedulePreviewUpdate();
            });
            
            _opacitySlider.SetValueWithoutNotify(1f);

            _opacitySlider.RegisterValueChangedCallback(_ =>
            {
                if (!_isPreviewUpdatePending)
                {
                    UpdatePreviewImage();
                }
            });

            _overlayToggle.RegisterValueChangedCallback(_ =>
            {
                if (!_isPreviewUpdatePending)
                {
                    UpdatePreviewImage();
                }
            });

            _cancelButton.clicked += Close;

            _applyButton.clicked += OnApplyButtonClicked;

            UpdatePreviewImage();
            UpdateTexturePropertyField();
            UpdateFooter();
        }

        public void LoadDownloaded(string filePath, string fileName, byte[] bytes)
        {
            titleContent = new GUIContent(fileName);
            
            DownloadedFilePath = filePath;
            _downloadedFileName = fileName;
            _downloadedBytes = bytes;
        }

        private void UpdatePreviewImage()
        {
            DestroyImmediate(_previewTexture);
            _previewTexture = null;

            try
            {
                EnsureDownloadedPreview();
                EnsureExistingPreview();

                _previewTexture = CreatePreviewTexture();

                _previewImage.image = _previewTexture;
                _previewImage.tooltip = string.Empty;
            }
            catch (Exception exception)
            {
                DestroyImmediate(_previewTexture);
                _previewTexture = null;

                _previewImage.image = null;
                _previewImage.tooltip = L10n.Tr("Could not create the preview.");

                Debug.LogException(exception);
            }

            UpdateFooter();
        }

        private void UpdateTexturePropertyField()
        {
            var textureProperties = Material != null
                ? Material.GetTexturePropertyNames()
                : Array.Empty<string>();

            var previousTextureProperty = _texturePropertyField.value;
            _texturePropertyField.choices = new List<string>(textureProperties);

            if (Array.IndexOf(textureProperties, previousTextureProperty) < 0)
            {
                previousTextureProperty = textureProperties.Length > 0 ? textureProperties[0] : "";
            }

            _texturePropertyField.SetValueWithoutNotify(previousTextureProperty);
        }

        private void UpdateFooter()
        {
            _applyButton?.SetEnabled(CanApply());
        }

        private void SchedulePreviewUpdate()
        {
            _previewUpdateTask?.Pause();
            _previewUpdateTask = _previewImage.schedule.Execute(() =>
            {
                _isPreviewUpdatePending = false;
                UpdatePreviewImage();
            }).StartingIn(500);

            UpdateFooter();
        }

        private string? GetExistingTexturePath()
        {
            var textureProperty = _texturePropertyField.value;

            if (Material == null || string.IsNullOrEmpty(textureProperty))
            {
                return null;
            }

            var texture = Material.GetTexture(textureProperty);

            if (texture == null)
            {
                return null;
            }

            var assetPath = AssetDatabase.GetAssetPath(texture);
            return string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath) ? null : assetPath;
        }

        private string? GetSuggestedOutputPath()
        {
            var texturePath = GetExistingTexturePath();

            var directory = Path.GetDirectoryName(texturePath);
            if (directory == null)
            {
                return null;
            }

            directory = directory.Replace('\\', '/');

            if (directory.Length == 0 ||
                !(string.Equals(directory, "Assets", StringComparison.OrdinalIgnoreCase) ||
                  directory.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) ||
                !Directory.Exists(Path.GetFullPath(directory)))
            {
                return null;
            }

            var downloadedFileName = Path.GetFileNameWithoutExtension(_downloadedFileName);
            var outputPath = Path.Combine(directory, $"{downloadedFileName}_Applied.png").Replace('\\', '/');

            return AssetDatabase.GenerateUniqueAssetPath(outputPath);
        }

        private void EnsureDownloadedPreview()
        {
            if (_downloadedPreviewPixels != null)
            {
                return;
            }

            var downloadedTexture = DecodeBytesToTexture(_downloadedBytes);

            try
            {
                (_downloadedPreviewPixels, _downloadedPreviewWidth, _downloadedPreviewHeight) =
                    DownsampleTextureToPreviewPixels(downloadedTexture);
            }
            finally
            {
                DestroyImmediate(downloadedTexture);
            }
        }

        private void EnsureExistingPreview()
        {
            if (!_overlayToggle.value || _existingPreviewPixels != null)
            {
                return;
            }

            var path = GetExistingTexturePath();
            if (path == null)
            {
                return;
            }

            var existingTexture = DecodeBytesToTexture(File.ReadAllBytes(Path.GetFullPath(path)));

            try
            {
                (_existingPreviewPixels, _existingPreviewWidth, _existingPreviewHeight) =
                    DownsampleTextureToPreviewPixels(existingTexture);
            }
            finally
            {
                DestroyImmediate(existingTexture);
            }
        }

        private void ClearDownloadedPreview()
        {
            _downloadedPreviewPixels = null;
            _downloadedPreviewWidth = 0;
            _downloadedPreviewHeight = 0;
        }

        private void ClearExistingPreview()
        {
            _existingPreviewPixels = null;
            _existingPreviewWidth = 0;
            _existingPreviewHeight = 0;
        }

        private Texture2D CreatePreviewTexture()
        {
            var hasExistingPreview = _overlayToggle.value && _existingPreviewPixels != null;

            var width = hasExistingPreview ? _existingPreviewWidth : _downloadedPreviewWidth;
            var height = hasExistingPreview ? _existingPreviewHeight : _downloadedPreviewHeight;
            var scale = Math.Min(1f, 512f / Math.Max(width, height));

            var previewWidth = Math.Max(1, Mathf.RoundToInt(width * scale));
            var previewHeight = Math.Max(1, Mathf.RoundToInt(height * scale));

            var previewPixels = CompositePixels(
                hasExistingPreview ? _existingPreviewPixels : null,
                hasExistingPreview ? _existingPreviewWidth : 0,
                hasExistingPreview ? _existingPreviewHeight : 0,
                _downloadedPreviewPixels!,
                _downloadedPreviewWidth,
                _downloadedPreviewHeight,
                previewWidth,
                previewHeight,
                _opacitySlider.value
            );

            var previewTexture = new Texture2D(previewWidth, previewHeight, TextureFormat.RGBA32, false);
            previewTexture.SetPixels32(previewPixels);
            previewTexture.Apply(false, false);

            return previewTexture;
        }

        private bool CanApply()
        {
            return _previewTexture != null &&
                   Material != null &&
                   !_isPreviewUpdatePending &&
                   !string.IsNullOrEmpty(_texturePropertyField.value) &&
                   (!_overlayToggle.value || GetExistingTexturePath() != null);
        }

        private void OnDisable()
        {
            DestroyImmediate(_previewTexture);
            _previewTexture = null;
            ClearDownloadedPreview();
            ClearExistingPreview();
        }

        private void OnApplyButtonClicked()
        {
            if (!CanApply())
            {
                return;
            }

            var textureProperty = _texturePropertyField.value;

            var suggestedOutputPath = GetSuggestedOutputPath();
            var outputPath = EditorUtility.SaveFilePanelInProject(
                L10n.Tr("Save and apply texture"),
                suggestedOutputPath != null ? Path.GetFileNameWithoutExtension(suggestedOutputPath) : string.Empty,
                "png",
                L10n.Tr("Choose where to save the texture."),
                suggestedOutputPath != null ? Path.GetDirectoryName(suggestedOutputPath) : string.Empty);

            if (string.IsNullOrEmpty(outputPath))
            {
                return;
            }

            if (File.Exists(outputPath) &&
                !EditorUtility.DisplayDialog(
                    L10n.Tr("Overwrite texture?"),
                    string.Format(L10n.Tr("'{0}' already exists. Replace it?"), outputPath),
                    L10n.Tr("Replace"),
                    L10n.Tr("Cancel")))
            {
                return;
            }

            var downloadedTexture = DecodeBytesToTexture(_downloadedBytes);
            Texture2D? existingTexture = null;
            Texture2D? resultTexture = null;

            try
            {
                var existingTexturePath = _overlayToggle.value ? GetExistingTexturePath() : null;
                if (existingTexturePath != null)
                {
                    existingTexture = DecodeBytesToTexture(File.ReadAllBytes(Path.GetFullPath(existingTexturePath)));
                }

                var downloadedPixels = downloadedTexture.GetPixels32();
                var existingPixels = existingTexture != null ? existingTexture.GetPixels32() : null;

                var hasExistingTexture = existingPixels != null;

                var resultWidth = hasExistingTexture ? existingTexture!.width : downloadedTexture.width;
                var resultHeight = hasExistingTexture ? existingTexture!.height : downloadedTexture.height;

                var resultPixels = CompositePixels(
                    existingPixels,
                    hasExistingTexture ? existingTexture!.width : 0,
                    hasExistingTexture ? existingTexture!.height : 0,
                    downloadedPixels,
                    downloadedTexture.width,
                    downloadedTexture.height,
                    resultWidth,
                    resultHeight,
                    _opacitySlider.value);

                resultTexture = new Texture2D(resultWidth, resultHeight, TextureFormat.RGBA32, false);
                resultTexture.SetPixels32(resultPixels);
                resultTexture.Apply(false, false);

                File.WriteAllBytes(outputPath, resultTexture.EncodeToPNG());
            }
            finally
            {
                DestroyImmediate(resultTexture);
                DestroyImmediate(downloadedTexture);
                DestroyImmediate(existingTexture);
            }

            AssetDatabase.ImportAsset(outputPath, ImportAssetOptions.ForceUpdate);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(outputPath);
            Undo.RecordObject(Material!, L10n.Tr("Assign applied texture"));
            Material!.SetTexture(textureProperty, texture);
            EditorUtility.SetDirty(Material);
            AssetDatabase.SaveAssets();
            EditorGUIUtility.PingObject(texture);
            
            Close();
        }
    }
}
