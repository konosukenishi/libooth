#nullable enable

using System;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Libooth.Editor.UI
{
    public sealed class RemoteImage : Image
    {
        public event Action<Texture2D?>? ImageChanged;

        private Uri? _source;
        private UnityWebRequest? _request;
        private Texture2D? _texture;

        public Uri? Source
        {
            get => _source;
            set
            {
                if (value != null &&
                    (!value.IsAbsoluteUri ||
                     (value.Scheme != Uri.UriSchemeHttp &&
                      value.Scheme != Uri.UriSchemeHttps)))
                {
                    throw new ArgumentException("The image source must be an absolute HTTP or HTTPS URL.");
                }

                if (Equals(_source, value))
                {
                    return;
                }

                _source = value;
                Load();
            }
        }

        public RemoteImage()
        {
            scaleMode = ScaleMode.ScaleToFit;
        }

        protected override void ExecuteDefaultActionAtTarget(EventBase evt)
        {
            base.ExecuteDefaultActionAtTarget(evt);

            switch (evt)
            {
                case AttachToPanelEvent:
                    Load();
                    break;

                case DetachFromPanelEvent:
                    Release();
                    break;
            }
        }

        private void Load()
        {
            Release();

            if (panel == null || _source == null)
            {
                return;
            }

            var request = UnityWebRequestTexture.GetTexture(
                _source.AbsoluteUri,
                nonReadable: true);

            request.timeout = 30;
            _request = request;

            try
            {
                request.SendWebRequest().completed += _ => Complete(request);
            }
            catch
            {
                Release();
                throw;
            }
        }

        private void Complete(UnityWebRequest request)
        {
            if (!ReferenceEquals(_request, request))
            {
                return;
            }

            _request = null;

            try
            {
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning(
                        $"Failed to load image. URL: {request.url}. " +
                        $"Error: {request.error}");

                    return;
                }

                _texture = DownloadHandlerTexture.GetContent(request);
                image = _texture;
                ImageChanged?.Invoke(_texture);
            }
            finally
            {
                request.Dispose();
            }
        }

        private void Release()
        {
            var request = _request;
            _request = null;

            if (request != null)
            {
                try
                {
                    request.Abort();
                }
                finally
                {
                    request.Dispose();
                }
            }

            image = null;
            ImageChanged?.Invoke(null);

            if (_texture != null)
            {
                Object.DestroyImmediate(_texture);
                _texture = null;
            }
        }

        public new class UxmlFactory : UxmlFactory<RemoteImage, UxmlTraits>
        {
        }

        public new class UxmlTraits : Image.UxmlTraits
        {
            private readonly UxmlStringAttributeDescription _src = new()
            {
                name = "src",
                defaultValue = ""
            };

            public override void Init(
                VisualElement ve,
                IUxmlAttributes bag,
                CreationContext cc)
            {
                base.Init(ve, bag, cc);

                var source = _src.GetValueFromBag(bag, cc);

                ((RemoteImage)ve).Source = string.IsNullOrWhiteSpace(source) ? null : new Uri(source, UriKind.Absolute);
            }
        }
    }
}