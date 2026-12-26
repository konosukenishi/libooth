#nullable enable

using System.Linq;
using UnityEditor;
using UnityEngine.UIElements;

namespace Libooth.Editor.UI
{
    public sealed class LoadingSpinner : Image
    {
        public bool IsSpinning
        {
            get => _animation.isActive;
            set
            {
                if (value)
                {
                    _animation.Resume();
                }
                else
                {
                    _animation.Pause();
                }
            }
        }
        
        private readonly IVisualElementScheduledItem _animation;

        public LoadingSpinner()
        {
            pickingMode = PickingMode.Ignore;

            var frames = Enumerable.Range(0, 12)
                .Select(i => EditorGUIUtility.IconContent($"WaitSpin{i:00}").image)
                .ToArray();

            var frame = 0;
            image = frames[frame];
            
            _animation = schedule.Execute(() =>
            {
                frame = (frame + 1) % frames.Length;
                image = frames[frame];
            }).Every(100);
            
            _animation.Pause();
        }

        public new class UxmlFactory : UxmlFactory<LoadingSpinner, UxmlTraits>
        {
        }
    }
}