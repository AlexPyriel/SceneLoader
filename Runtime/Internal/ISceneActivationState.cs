using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace GDF.SceneLoader.Internal
{
    /// <summary>
    /// Reads the state of Unity scenes for the loader: which one is active, which loaded scenes still exist,
    /// and how many scenes are loaded in total.
    /// </summary>
    public interface ISceneActivationState
    {
        /// <summary>
        /// Returns whether the supplied scene instance is currently active.
        /// </summary>
        /// <param name="sceneInstance">Loaded scene instance to inspect.</param>
        public bool IsActive(SceneInstance sceneInstance);

        /// <summary>Whether a tracked scene still exists; a scene unloaded outside the loader does not.</summary>
        /// <param name="sceneHandle">Handle the loader tracks.</param>
        /// <returns><see langword="true"/> while the scene is loaded or held before activation.</returns>
        public bool Exists(AsyncOperationHandle<SceneInstance> sceneHandle);

        /// <summary>Whether a tracked scene finished activating. A scene loaded with <c>activateOnLoad: false</c> has not.</summary>
        /// <param name="sceneHandle">Handle the loader tracks.</param>
        /// <returns><see langword="true"/> once the scene is activated.</returns>
        public bool IsActivated(AsyncOperationHandle<SceneInstance> sceneHandle);

        /// <summary>Number of activated scenes Unity has loaded. Unity refuses to unload the last one.</summary>
        /// <returns>The count of loaded scenes.</returns>
        public int CountLoadedScenes();
    }
}
