#nullable enable

using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Libooth.Editor.UI
{
    public sealed class AmbientBackground : VisualElement
    {
        private Texture2D? _sourceTexture;
        private Texture2D? _gradientTexture;

        public Texture2D? Source
        {
            get => _sourceTexture;
            set
            {
                if (ReferenceEquals(_sourceTexture, value))
                {
                    return;
                }

                _sourceTexture = value;
                UpdateGradient();
            }
        }

        protected override void ExecuteDefaultActionAtTarget(EventBase evt)
        {
            base.ExecuteDefaultActionAtTarget(evt);

            switch (evt)
            {
                case AttachToPanelEvent:
                    UpdateGradient();
                    break;
                
                case DetachFromPanelEvent:
                    Release();
                    break;
            }
        }

        private void UpdateGradient()
        {
            Release();

            if (panel == null || _sourceTexture == null)
            {
                return;
            }
            
            _gradientTexture = CreateGradientTexture(_sourceTexture);
            style.backgroundImage = new StyleBackground(_gradientTexture);
        }

        private void Release()
        {
            style.backgroundImage = StyleKeyword.None;

            if (_gradientTexture != null)
            {
                Object.DestroyImmediate(_gradientTexture);
                _gradientTexture = null;
            }
        }

        private static Texture2D CreateGradientTexture(Texture2D sourceTexture)
        {
            const int sampleSize = 32;

            var target = RenderTexture.GetTemporary(
                sampleSize, sampleSize, 0, RenderTextureFormat.ARGB32);

            var previous = RenderTexture.active;
            Texture2D? sample = null;
            Color accentColor;

            try
            {
                sample = new Texture2D(
                    sampleSize, sampleSize, TextureFormat.RGBA32, false);
                
                Graphics.Blit(sourceTexture, target);
                RenderTexture.active = target;
                
                sample.ReadPixels(
                    new Rect(0, 0, sampleSize, sampleSize), 0, 0, false);

                accentColor = ExtractAccentColor(sample.GetPixels32());
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);

                if (sample != null)
                {
                    Object.DestroyImmediate(sample);
                }
            }

            const int size = 32;
            var pixels = new Color[size * size];

            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var horizontal = x / (float)(size - 1);
                    var vertical = y / (float)(size - 1);

                    var pixel = accentColor;
                    pixel.a = 0.32f * (1f - horizontal) * vertical;
                    
                    pixels[y * size + x] = pixel;
                }
            }

            var texture = new Texture2D(
                size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            
            texture.SetPixels(pixels);
            texture.Apply(false, true);

            return texture;
        }

        private static Color ExtractAccentColor(Color32[] pixels)
        {
            var counts = new int[512];
            var sums = new Vector3[512];

            foreach (var pixel in pixels)
            {
                if (pixel.a < 128)
                {
                    continue;
                }

                var index =
                    ((pixel.r >> 5) << 6) |
                    ((pixel.g >> 5) << 3) |
                    (pixel.b >> 5);

                counts[index]++;
                sums[index] += new Vector3(pixel.r, pixel.g, pixel.b);
            }

            var dominantIndex = 0;

            for (var i = 0; i < counts.Length; i++)
            {
                if (counts[i] > counts[dominantIndex])
                {
                    dominantIndex = i;
                }
            }

            var dominantCount = counts[dominantIndex];

            if (dominantCount == 0)
            {
                return Color.clear;
            }

            var accentIndex = dominantIndex;
            var baseScore = 0f;

            for (var i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0 || counts[i] < dominantCount * 0.02f)
                {
                    continue;
                }

                var average = sums[i] / counts[i] / 255f;
                var color = new Color(average.x, average.y, average.z);

                Color.RGBToHSV(color, out _, out var saturation, out var value);

                if (value < 0.15f)
                {
                    continue;
                }

                var population = counts[i] / (float)dominantCount;
                var score = saturation * Mathf.Sqrt(population);

                if (score > baseScore)
                {
                    baseScore = score;
                    accentIndex = i;
                }
            }

            var accent = sums[accentIndex] / counts[accentIndex] / 255f;
            return new Color(accent.x, accent.y, accent.z);
        }

        private new class UxmlFactory : UxmlFactory<AmbientBackground, UxmlTraits>
        {
        }
    }
}