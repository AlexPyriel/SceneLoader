using System;
using UnityEngine.Scripting;

namespace GDF.SceneLoader.Internal.Loading
{
    /// <summary>
    /// Default scene loading progress implementation for the package.
    /// </summary>
    [Preserve]
    public sealed class SceneLoadingProgress : ISceneLoadingProgress, ISceneLoadingProgressReporter
    {
        /// <inheritdoc />
        public event Action<float> ProgressChanged;

        /// <inheritdoc />
        public float Current { get; private set; }

        /// <inheritdoc />
        public void Report(float progress)
        {
            Current = progress;
            ProgressChanged?.Invoke(progress);
        }
    }
}
