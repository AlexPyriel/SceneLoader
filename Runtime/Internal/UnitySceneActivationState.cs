using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;

namespace GDF.SceneLoader.Internal
{
    /// <summary>
    /// Default Unity-backed implementation for active scene inspection.
    /// </summary>
    [Preserve]
    public sealed class UnitySceneActivationState : ISceneActivationState
    {
        /// <inheritdoc />
        public bool IsActive(SceneInstance sceneInstance)
        {
            return sceneInstance.Scene == SceneManager.GetActiveScene();
        }

        /// <inheritdoc />
        public bool Exists(AsyncOperationHandle<SceneInstance> sceneHandle)
        {
            return sceneHandle.IsValid() && sceneHandle.Status == AsyncOperationStatus.Succeeded && sceneHandle.Result.Scene.IsValid();
        }

        /// <inheritdoc />
        public bool IsActivated(AsyncOperationHandle<SceneInstance> sceneHandle)
        {
            return Exists(sceneHandle) && sceneHandle.Result.Scene.isLoaded;
        }

        /// <inheritdoc />
        public int CountLoadedScenes()
        {
            int loaded = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).isLoaded)
                    loaded++;
            }

            return loaded;
        }
    }
}
