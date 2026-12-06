#nullable enable

using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public class MainWindow : EditorWindow
    {
        [SerializeField] private VisualTreeAsset? uxml;

        [MenuItem("Tools/Libooth")]
        public static void ShowWindow()
        {
            GetWindow<MainWindow>("Libooth");
        }

        public void CreateGUI()
        {
            if (uxml == null)
            {
                Debug.LogError("UXML is not assigned.");
                return;
            }

            uxml.CloneTree(rootVisualElement);
        }
    }
}