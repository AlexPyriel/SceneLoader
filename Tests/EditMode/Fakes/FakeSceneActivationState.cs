using GDF.SceneLoader.Internal;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace GDF.SceneLoader.Tests.EditMode
{
    /// <summary>
    /// Controls active-scene evaluation in edit mode tests.
    /// </summary>
    internal sealed class FakeSceneActivationState : ISceneActivationState
    {
        /// <summary>
        /// Gets or sets the value returned for active-scene checks.
        /// </summary>
        internal bool IsActiveResult { get; set; }

        /// <inheritdoc />
        /// <summary>Scenes Unity has loaded; high enough that unload rules depend on the tracked scenes only.</summary>
        internal int LoadedSceneCount { get; set; } = 100;

        public bool IsActive(SceneInstance sceneInstance)
        {
            return IsActiveResult;
        }

        public bool Exists(AsyncOperationHandle<SceneInstance> sceneHandle) => true;

        public bool IsActivated(AsyncOperationHandle<SceneInstance> sceneHandle) => true;

        public int CountLoadedScenes() => LoadedSceneCount;
    }
}
