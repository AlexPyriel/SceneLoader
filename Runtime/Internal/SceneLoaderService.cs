using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using GDF.SceneLoader.Internal.Execution;
using GDF.SceneLoader.Internal.Loading;
using GDF.SceneLoader.Internal.States;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using UnityEngine.Scripting;

namespace GDF.SceneLoader.Internal
{
    /// <summary>
    /// Implements <see cref="ISceneLoaderService"/> and performs sequential scene loading.
    /// </summary>
    public sealed class SceneLoaderService : ISceneLoaderService
    {
        private readonly SceneLoadRegistry _sceneRegistry = new();
        private readonly SceneLoadExecutor _sceneLoadExecutor;
        private readonly ISceneActivationState _sceneActivationState;
        private readonly CancellationTokenSource _disposeCancellationTokenSource = new();
        private readonly CancellationToken _disposeToken;
        private int _isDisposed;

        /// <summary>Creates the service over the Addressables loader and the active-scene probe.</summary>
        /// <param name="sceneLoadService">Low-level scene operations, normally <see cref="AddressableSceneLoader"/>.</param>
        /// <param name="sceneActivationState">Active-scene probe, normally <see cref="UnitySceneActivationState"/>.</param>
        [Preserve]
        public SceneLoaderService(IAddressableSceneLoader sceneLoadService, ISceneActivationState sceneActivationState)
        {
            _disposeToken = _disposeCancellationTokenSource.Token;
            _sceneActivationState = sceneActivationState ?? throw new ArgumentNullException(nameof(sceneActivationState));
            _sceneLoadExecutor = new SceneLoadExecutor(
                sceneLoadService ?? throw new ArgumentNullException(nameof(sceneLoadService)),
                _sceneRegistry,
                _sceneActivationState,
                _disposeToken);
        }

        /// <inheritdoc />
        public ESceneLoadState GetState(AssetReference sceneReference)
        {
            if (!TryGetSceneGuid(sceneReference, out string sceneGuid))
            {
                return ESceneLoadState.None;
            }

            ForgetIfGone(sceneGuid);
            return _sceneRegistry.GetState(sceneGuid);
        }

        /// <inheritdoc />
        public async UniTask<LoadResult> LoadScene(
            AssetReference sceneReference,
            LoadSceneMode loadSceneMode = LoadSceneMode.Single,
            bool activateOnLoad = true,
            bool reportProgress = false,
            CancellationToken cancellationToken = default)
        {
            if (!TryGetSceneGuid(sceneReference, out string sceneGuid))
            {
                return LoadResult.CreateError(SceneLoaderMessages.INVALID_SCENE_REFERENCE);
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return LoadResult.CreateCanceled();
            }

            ForgetIfGone(sceneGuid);
            if (!TryAcquireLoadRequest(
                    sceneReference,
                    sceneGuid,
                    loadSceneMode,
                    activateOnLoad,
                    reportProgress,
                    out LoadRequestState loadRequest,
                    out bool isNewRequest,
                    out List<LoadRequestState> canceledAdditiveRequests,
                    out string rejectionReason))
            {
                return LoadResult.CreateError(rejectionReason);
            }

            if (isNewRequest)
            {
                CancelLoadRequests(canceledAdditiveRequests, SceneLoaderMessages.ADDITIVE_LOAD_CANCELED_BY_SINGLE_TRANSITION);
                _sceneLoadExecutor.RunLoadRequest(loadRequest).Forget();
            }

            try
            {
                if (_disposeToken.IsCancellationRequested)
                {
                    return LoadResult.CreateError(SceneLoaderMessages.SERVICE_DISPOSED);
                }

                // A caller without a token waits to the end, so a request it joined is never withdrawn.
                loadRequest.AddWaiter();
                if (!cancellationToken.CanBeCanceled)
                {
                    return await loadRequest.CompletionSource.Task;
                }

                (bool canceled, LoadResult result) = await loadRequest.CompletionSource.Task
                    .AttachExternalCancellation(cancellationToken)
                    .SuppressCancellationThrow();
                if (!canceled)
                {
                    loadRequest.RemoveWaiter();
                    return result;
                }

                // Nobody else waits for an additive scene: withdraw it, the executor unloads it once Addressables finishes.
                if (loadRequest.RemoveWaiter() == 0 && loadRequest.LoadSceneMode == LoadSceneMode.Additive)
                {
                    // A new load of the scene starts afresh instead of joining the withdrawn one.
                    _sceneRegistry.ClearInFlightAdditiveLoadIfMatches(loadRequest);
                    loadRequest.Cancel(SceneLoaderMessages.LOAD_CANCELED);
                }

                return LoadResult.CreateCanceled();
            }
            catch (OperationCanceledException) when (_disposeToken.IsCancellationRequested)
            {
                return LoadResult.CreateError(SceneLoaderMessages.LOAD_CANCELED_BY_DISPOSE);
            }
            catch (Exception exception)
            {
                return LoadResult.CreateError(exception.Message);
            }
        }

        /// <inheritdoc />
        public async UniTask<LoadResult> ActivateScene(AssetReference sceneReference)
        {
            if (!TryGetSceneGuid(sceneReference, out string sceneGuid))
            {
                return LoadResult.CreateError(SceneLoaderMessages.INVALID_SCENE_REFERENCE);
            }

            if (_disposeToken.IsCancellationRequested)
            {
                return LoadResult.CreateError(SceneLoaderMessages.SERVICE_DISPOSED);
            }

            if (_sceneRegistry.HasInFlightSingleLoad())
            {
                return LoadResult.CreateError(SceneLoaderMessages.SINGLE_TRANSITION_IN_PROGRESS);
            }

            ForgetIfGone(sceneGuid);
            if (!_sceneRegistry.TryGetLoadedScene(sceneGuid, out LoadedSceneState loadedScene))
            {
                return LoadResult.CreateError(SceneLoaderMessages.NotLoaded(sceneGuid));
            }

            try
            {
                if (IsActiveScene(loadedScene))
                {
                    return LoadResult.CreateError(SceneLoaderMessages.AlreadyActive(sceneGuid));
                }

                _disposeToken.ThrowIfCancellationRequested();
                await _sceneLoadExecutor.ActivateLoadedScene(loadedScene, _disposeToken);
                return LoadResult.CreateSuccess();
            }
            catch (OperationCanceledException) when (_disposeToken.IsCancellationRequested)
            {
                return LoadResult.CreateError(SceneLoaderMessages.ACTIVATION_CANCELED_BY_DISPOSE);
            }
            catch (Exception exception)
            {
                return LoadResult.CreateError(exception.Message);
            }
        }

        /// <inheritdoc />
        public async UniTask<LoadResult> UnloadScene(AssetReference sceneReference)
        {
            if (!TryGetSceneGuid(sceneReference, out string sceneGuid))
            {
                return LoadResult.CreateError(SceneLoaderMessages.INVALID_SCENE_REFERENCE);
            }

            if (_disposeToken.IsCancellationRequested)
            {
                return LoadResult.CreateError(SceneLoaderMessages.SERVICE_DISPOSED);
            }

            if (_sceneRegistry.TryGetInFlightUnload(sceneGuid, out UniTaskCompletionSource<LoadResult> inFlightUnload))
            {
                return await inFlightUnload.Task;
            }

            ForgetIfGone(sceneGuid);
            if (!_sceneRegistry.TryGetLoadedScene(sceneGuid, out LoadedSceneState loadedScene))
            {
                return LoadResult.CreateError(SceneLoaderMessages.NotLoaded(sceneGuid));
            }

            if (loadedScene.LoadSceneMode == LoadSceneMode.Single &&
                _sceneRegistry.IsOnlyTrackedLoadedScene(sceneGuid))
            {
                return LoadResult.CreateError(SceneLoaderMessages.LAST_LOADED_SINGLE_SCENE_UNLOAD_NOT_SUPPORTED);
            }

            bool activated = _sceneActivationState.IsActivated(loadedScene.Handle);
            if (activated && _sceneActivationState.CountLoadedScenes() - _sceneRegistry.CountInFlightActivatedUnloads() <= 1)
            {
                // Unity keeps its last scene loaded and still reports the unload as done.
                return LoadResult.CreateError(SceneLoaderMessages.LAST_LOADED_SCENE_UNLOAD_NOT_SUPPORTED);
            }

            UniTaskCompletionSource<LoadResult> unload = new();
            _sceneRegistry.AddInFlightUnload(sceneGuid, unload, activated);
            LoadResult result;
            try
            {
                _disposeToken.ThrowIfCancellationRequested();
                result = await _sceneLoadExecutor.UnloadLoadedScene(loadedScene, _disposeToken);
            }
            catch (OperationCanceledException) when (_disposeToken.IsCancellationRequested)
            {
                result = LoadResult.CreateError(SceneLoaderMessages.UNLOAD_CANCELED_BY_DISPOSE);
            }
            catch (Exception exception)
            {
                result = LoadResult.CreateError(exception.Message);
            }
            finally
            {
                _sceneRegistry.RemoveInFlightUnload(sceneGuid, unload);
            }

            unload.TrySetResult(result);
            return result;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
            {
                return;
            }

            List<LoadedSceneState> loadedScenesToCleanup = _sceneRegistry.SnapshotLoadedScenesAndClear();

            _disposeCancellationTokenSource.Cancel();

            _sceneLoadExecutor.CleanupLoadedScenesOnDispose(loadedScenesToCleanup).Forget();
            _disposeCancellationTokenSource.Dispose();
        }

        private bool TryAcquireLoadRequest(
            AssetReference sceneReference,
            string sceneGuid,
            LoadSceneMode loadSceneMode,
            bool activateOnLoad,
            bool reportProgress,
            out LoadRequestState loadRequest,
            out bool isNewRequest,
            out List<LoadRequestState> canceledAdditiveRequests,
            out string rejectionReason)
        {
            canceledAdditiveRequests = null;
            rejectionReason = null;

            if (_disposeToken.IsCancellationRequested)
            {
                loadRequest = null;
                isNewRequest = false;
                rejectionReason = SceneLoaderMessages.SERVICE_DISPOSED;
                return false;
            }

            if (loadSceneMode == LoadSceneMode.Single)
            {
                if (_sceneRegistry.TryGetInFlightSingleLoad(out LoadRequestState inFlightSingleLoad))
                {
                    if (SceneLoadPolicy.CanJoinSingleRequest(
                            inFlightSingleLoad,
                            sceneGuid,
                            activateOnLoad,
                            reportProgress,
                            out rejectionReason))
                    {
                        loadRequest = inFlightSingleLoad;
                        isNewRequest = false;
                        return true;
                    }

                    loadRequest = null;
                    isNewRequest = false;
                    return false;
                }

                if (_sceneRegistry.TryGetLoadedScene(sceneGuid, out LoadedSceneState loadedSingleScene))
                {
                    rejectionReason = SceneLoadPolicy.GetAlreadyLoadedRejectionReason(loadedSingleScene, loadSceneMode);
                    loadRequest = null;
                    isNewRequest = false;
                    return false;
                }

                canceledAdditiveRequests = _sceneRegistry.SnapshotAndClearInFlightAdditiveLoads();

                loadRequest = new LoadRequestState(sceneReference, sceneGuid, loadSceneMode, activateOnLoad, reportProgress);
                _sceneRegistry.SetInFlightSingleLoad(loadRequest);
                isNewRequest = true;
                return true;
            }

            if (_sceneRegistry.HasInFlightSingleLoad())
            {
                loadRequest = null;
                isNewRequest = false;
                rejectionReason = SceneLoaderMessages.SINGLE_TRANSITION_IN_PROGRESS;
                return false;
            }

            if (_sceneRegistry.TryGetLoadedScene(sceneGuid, out LoadedSceneState loadedAdditiveScene))
            {
                rejectionReason = SceneLoadPolicy.GetAlreadyLoadedRejectionReason(loadedAdditiveScene, loadSceneMode);
                loadRequest = null;
                isNewRequest = false;
                return false;
            }

            if (_sceneRegistry.TryGetInFlightAdditiveLoad(sceneGuid, out LoadRequestState inFlightAdditiveLoad))
            {
                if (SceneLoadPolicy.CanJoinAdditiveRequest(
                        inFlightAdditiveLoad,
                        activateOnLoad,
                        reportProgress,
                        out rejectionReason))
                {
                    loadRequest = inFlightAdditiveLoad;
                    isNewRequest = false;
                    return true;
                }

                loadRequest = null;
                isNewRequest = false;
                return false;
            }

            loadRequest = new LoadRequestState(sceneReference, sceneGuid, loadSceneMode, activateOnLoad, reportProgress);
            _sceneRegistry.AddInFlightAdditiveLoad(loadRequest);
            isNewRequest = true;
            return true;
        }

        private void CancelLoadRequests(List<LoadRequestState> loadRequests, string reason)
        {
            if (loadRequests == null)
            {
                return;
            }

            foreach (LoadRequestState request in loadRequests)
            {
                request.Cancel(reason);
            }
        }

        private void ForgetIfGone(string sceneGuid)
        {
            if (!_sceneRegistry.TryGetLoadedScene(sceneGuid, out LoadedSceneState loadedScene) ||
                _sceneActivationState.Exists(loadedScene.Handle))
            {
                return;
            }

            // Unloaded outside the loader: stop tracking it and give the handle back to Addressables.
            if (_sceneRegistry.TryRemoveLoadedSceneIfTracked(sceneGuid, loadedScene.Handle) && loadedScene.Handle.IsValid())
            {
                Addressables.Release(loadedScene.Handle);
            }
        }

        private bool IsActiveScene(LoadedSceneState loadedScene)
        {
            return _sceneActivationState.IsActive(loadedScene.Handle.Result);
        }

        private static bool TryGetSceneGuid(AssetReference sceneReference, out string sceneGuid)
        {
            sceneGuid = sceneReference?.AssetGUID;
            return !string.IsNullOrWhiteSpace(sceneGuid);
        }
    }

}
