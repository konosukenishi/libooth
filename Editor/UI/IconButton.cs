#nullable enable

using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public sealed class IconButton : Button
    {
        private readonly Image _iconImage;

        private readonly Label _textLabel = new()
        {
            pickingMode = PickingMode.Ignore
        };

        private Icon? _icon;

        public Icon? icon
        {
            get => _icon;
            set
            {
                var fileName = value switch
                {
                    null => null,
                    Icon.CircleCheck => "circle-check.png",
                    Icon.Download => "download.png",
                    Icon.Folder => "folder.png",
                    Icon.FolderOutput => "folder-output.png",
                    Icon.Image => "image.png",
                    Icon.LogIn => "log-in.png",
                    Icon.Package => "package.png",
                    Icon.PackageOpen => "package-open.png",
                    Icon.PackagePlus => "package-plus.png",
                    Icon.Paintbrush => "paintbrush.png",
                    _ => throw new ArgumentOutOfRangeException(
                        nameof(icon), icon, null)
                };

                var texture = fileName == null
                    ? null
                    : AssetDatabase.LoadAssetAtPath<Texture2D>(
                        $"Packages/dev.konosuke.libooth/Editor/UI/Icons/{fileName}");

                _icon = value;
                _iconImage.image = texture;
                _iconImage.style.display =
                    value == null ? DisplayStyle.None : DisplayStyle.Flex;
            }
        }

        public override string text
        {
            get => _textLabel.text;
            set => _textLabel.text = value;
        }

        public IconButton() : this(null)
        {
        }

        public IconButton(Action? clickEvent) : base(clickEvent)
        {
            AddToClassList("icon-button");

            style.flexDirection = FlexDirection.Row;
            style.justifyContent = Justify.Center;
            style.alignItems = Align.Center;

            _iconImage = new Image
            {
                scaleMode = ScaleMode.ScaleToFit,
                pickingMode = PickingMode.Ignore,
                style =
                {
                    display = DisplayStyle.None,
                    flexShrink = 0,
                    width = 16,
                    height = 16,
                    marginRight = 4
                }
            };
            _iconImage.AddToClassList("icon");

            _textLabel.style.marginLeft = 0;
            _textLabel.style.marginRight = 0;
            _textLabel.style.marginTop = 0;
            _textLabel.style.marginBottom = 0;

            Add(_iconImage);
            Add(_textLabel);

            RegisterCallback<AttachToPanelEvent>(_ => schedule.Execute(UpdateIconTint));
            RegisterCallback<CustomStyleResolvedEvent>(_ => UpdateIconTint());
        }

        private void UpdateIconTint()
        {
            if (panel != null)
            {
                _iconImage.tintColor = _textLabel.resolvedStyle.color;
            }
        }

        public enum Icon
        {
            CircleCheck,
            Download,
            Folder,
            FolderOutput,
            Image,
            LogIn,
            Package,
            PackageOpen,
            PackagePlus,
            Paintbrush
        }

        public new class UxmlFactory : UxmlFactory<IconButton, UxmlTraits>
        {
        }

        public new class UxmlTraits : Button.UxmlTraits
        {
            private readonly UxmlStringAttributeDescription _icon = new()
            {
                name = "icon",
                defaultValue = ""
            };

            public override void Init(
                VisualElement element,
                IUxmlAttributes attributes,
                CreationContext context)
            {
                base.Init(element, attributes, context);

                var icon = _icon.GetValueFromBag(attributes, context);

                ((IconButton)element).icon = string.IsNullOrWhiteSpace(icon)
                    ? null
                    : (Icon)Enum.Parse(typeof(Icon), icon);
            }
        }
    }
}