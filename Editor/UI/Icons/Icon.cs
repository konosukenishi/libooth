using System;
using UnityEditor;
using UnityEngine;

namespace Libooth.Editor.UI.Icons
{
    public enum Icon
    {
        CircleCheck,
        Download,
        Folder,
        Package,
        PackageOpen,
        PackagePlus
    }

    public static class IconExtensions
    {
        public static Texture2D Load(this Icon icon)
        {
            var fileName = icon switch
            {
                Icon.CircleCheck => "circle-check.png",
                Icon.Download => "download.png",
                Icon.Folder => "folder.png",
                Icon.Package => "package.png",
                Icon.PackageOpen => "package-open.png",
                Icon.PackagePlus => "package-plus.png",
                _ => throw new ArgumentOutOfRangeException(
                    nameof(icon), icon, null)
            };
            
            return AssetDatabase.LoadAssetAtPath<Texture2D>(
                $"Packages/dev.konosuke.libooth/Editor/UI/Icons/{fileName}");
        }
    }
}