using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using GDF.SceneLoader.Internal;
using NUnit.Framework;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace GDF.SceneLoader.Tests.EditMode
{
    /// <summary>
    /// A canceled load answers at once; an additive scene nobody else waits for is unloaded once it has loaded; a
    /// single-scene load always completes.
    /// </summary>
    public sealed class SceneLoaderCancellationTests
    {
        private const string SCENE_GUID = "cancel-scene-guid";

        [UnityTest]
        public IEnumerator CanceledBeforeTheCall_DoesNotStartALoad() => UniTask.ToCoroutine(async () =>
        {
            using SceneLoaderServiceFixture fixture = new();
            using CancellationTokenSource cancellation = new();
            cancellation.Cancel();

            LoadResult result = await fixture.Service.LoadScene(Scene(), LoadSceneMode.Additive, cancellationToken: cancellation.Token);

            Assert.That(result.Canceled, Is.True);
            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo(SceneLoaderMessages.LOAD_CANCELED));
            Assert.That(fixture.Loader.LoadCalls, Is.Empty);
        });

        [UnityTest]
        public IEnumerator CanceledAdditiveLoad_AnswersAtOnce_AndUnloadsTheSceneOnceLoaded() => UniTask.ToCoroutine(async () =>
        {
            using SceneLoaderServiceFixture fixture = new();
            using CancellationTokenSource cancellation = new();
            AssetReference scene = Scene();

            UniTask<LoadResult> load = fixture.Service.LoadScene(scene, LoadSceneMode.Additive, cancellationToken: cancellation.Token);
            cancellation.Cancel();
            LoadResult result = await load;

            Assert.That(result.Canceled, Is.True);
            fixture.Loader.CompleteLoad(0);
            await UniTask.Yield();

            Assert.That(fixture.Loader.UnloadedSceneGuids, Is.EqualTo(new[] { SCENE_GUID }));
            Assert.That(fixture.Service.GetState(scene), Is.EqualTo(ESceneLoadState.None));
        });

        [UnityTest]
        public IEnumerator OneOfTwoCallersCancels_TheOtherGetsTheScene() => UniTask.ToCoroutine(async () =>
        {
            using SceneLoaderServiceFixture fixture = new();
            using CancellationTokenSource cancellation = new();
            AssetReference scene = Scene();

            UniTask<LoadResult> canceled = fixture.Service.LoadScene(scene, LoadSceneMode.Additive, cancellationToken: cancellation.Token);
            UniTask<LoadResult> kept = fixture.Service.LoadScene(scene, LoadSceneMode.Additive);
            cancellation.Cancel();

            Assert.That((await canceled).Canceled, Is.True);
            fixture.Loader.CompleteLoad(0);
            LoadResult result = await kept;

            Assert.That(result.Success, Is.True);
            Assert.That(fixture.Loader.UnloadedSceneGuids, Is.Empty);
            Assert.That(fixture.Service.GetState(scene), Is.EqualTo(ESceneLoadState.Loaded));
        });

        [UnityTest]
        public IEnumerator CanceledSingleLoad_StillCompletesTheTransition() => UniTask.ToCoroutine(async () =>
        {
            using SceneLoaderServiceFixture fixture = new();
            using CancellationTokenSource cancellation = new();
            AssetReference scene = Scene();

            UniTask<LoadResult> load = fixture.Service.LoadScene(scene, cancellationToken: cancellation.Token);
            cancellation.Cancel();

            Assert.That((await load).Canceled, Is.True);
            fixture.Loader.CompleteLoad(0);
            await UniTask.Yield();

            Assert.That(fixture.Loader.UnloadedSceneGuids, Is.Empty);
            Assert.That(fixture.Service.GetState(scene), Is.EqualTo(ESceneLoadState.Loaded));
        });

        [UnityTest]
        public IEnumerator AfterAWithdrawnLoad_ANewLoadStartsAfresh() => UniTask.ToCoroutine(async () =>
        {
            using SceneLoaderServiceFixture fixture = new();
            using CancellationTokenSource cancellation = new();
            AssetReference scene = Scene();
            UniTask<LoadResult> withdrawn = fixture.Service.LoadScene(scene, LoadSceneMode.Additive, cancellationToken: cancellation.Token);
            cancellation.Cancel();
            await withdrawn;

            UniTask<LoadResult> fresh = fixture.Service.LoadScene(scene, LoadSceneMode.Additive);
            fixture.Loader.CompleteLoad(0);
            fixture.Loader.CompleteLoad(1);
            LoadResult result = await fresh;

            Assert.That(fixture.Loader.LoadCalls.Count, Is.EqualTo(2));
            Assert.That(result.Success, Is.True);
        });

        private static AssetReference Scene() => new(SCENE_GUID);
    }
}
