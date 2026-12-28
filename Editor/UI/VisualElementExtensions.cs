using UnityEditor;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    internal static class VisualElementExtensions
    {
        public static void LocalizeTextElements(this VisualElement root)
        {
            root.Query<TextElement>().ForEach(textElement =>
            {
                if (!string.IsNullOrEmpty(textElement.text))
                {
                    textElement.text = L10n.Tr(textElement.text);
                }

                if (!string.IsNullOrEmpty(textElement.tooltip))
                {
                    textElement.tooltip = L10n.Tr(textElement.tooltip);
                }
            });
        }
    }
}