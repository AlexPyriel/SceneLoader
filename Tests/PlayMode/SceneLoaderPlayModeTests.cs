using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using GDF.SceneLoader.Internal;
using GDF.SceneLoader.Internal.Loading;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace GDF.SceneLoader.Tests.PlayMode
{
    /// <summary>
    /// Scene flows on real Addressables scenes. Runs only in the package test host, which provides the scenes
    /// <c>GdfTestSceneA..C</c>: a scene held before activation stalls Unity's whole scene queue, which fakes cannot show.
    /// </summary>
    public sealed class SceneLoaderPlayModeTests
    {
        private static readonly TimeSpan HANG = TimeSpan.FromSeconds(8);

        private SceneLoaderService _loader;
        private SceneLoadingProgress _progress;

        [SetUp]
        public void SetUp()
        {
            _progress = new SceneLoadingProgress();
            _loader = new SceneLoaderService(new AddressableSceneLoader(_progress), new UnitySceneActivationState());
        }

        [UnityTearDown]
        public IEnumerator TearDown() => UniTask.ToCoroutine(async () =>
        {
            _loader.Dispose();

            // Unity's scene queue is shared by every loader: a held scene left behind would stall the next test.
            DateTime deadline = DateTime.UtcNow + HANG;
            while (HasHeldTestScene() && DateTime.UtcNow < deadline)
                await UniTask.Yield();

            Assert.IsFalse(HasHeldTestScene(), "Dispose left a scene held before activation: " + DescribeScenes());
        });

        [UnityTest]
        public IEnumerator A_SinglePreload_CompletesAndActivates() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");

            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Single, activateOnLoad: false), "preload B as single");
            await Must(_loader.ActivateScene(Scene("B")), "activate B");

            Assert.AreEqual("GdfTestSceneB", SceneManager.GetActiveScene().name);
            Assert.IsFalse(SceneManager.GetSceneByName("GdfTestSceneA").isLoaded, "A must be gone after B took over.");
        });

        [UnityTest]
        public IEnumerator B_AdditivePreloadThenSingle_Completes() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive, activateOnLoad: false), "preload B");

            await Must(_loader.LoadScene(Scene("C")), "single C after a preload");
            Assert.AreEqual("GdfTestSceneC", SceneManager.GetActiveScene().name);
        });

        [UnityTest]
        public IEnumerator C_SingleCancelsInFlightPreload_Completes() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            UniTask<LoadResult> preload = _loader.LoadScene(Scene("B"), LoadSceneMode.Additive, activateOnLoad: false);

            await Must(_loader.LoadScene(Scene("C")), "single C cancelling the preload");
            await NotHanging(preload, "cancelled preload");
            Assert.IsFalse(SceneManager.GetSceneByName("GdfTestSceneB").isLoaded, "The cancelled preload must not stay.");
        });

        [UnityTest]
        public IEnumerator D_UnloadPreloaded_LaterLoadsComplete() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive, activateOnLoad: false), "preload B");
            await Must(_loader.UnloadScene(Scene("B")), "unload preloaded B");

            await Must(_loader.LoadScene(Scene("C"), LoadSceneMode.Additive), "additive C after the unload");
            Assert.IsFalse(SceneManager.GetSceneByName("GdfTestSceneB").isLoaded);
        });

        [UnityTest]
        public IEnumerator E_TwoPreloads_BothReturn() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");

            UniTask<LoadResult> first = _loader.LoadScene(Scene("B"), LoadSceneMode.Additive, activateOnLoad: false);
            UniTask<LoadResult> second = _loader.LoadScene(Scene("C"), LoadSceneMode.Additive, activateOnLoad: false);
            (LoadResult b, LoadResult c) = await UniTask.WhenAll(first, second).Timeout(HANG);

            Assert.IsTrue(b.Success, b.Error);
            Assert.IsTrue(c.Success || !string.IsNullOrEmpty(c.Error), "The second preload must succeed or say why it did not.");

            await Must(_loader.ActivateScene(Scene("B")), "activate the first preload");
            Assert.IsTrue(SceneManager.GetSceneByName("GdfTestSceneB").isLoaded);
        });

        [UnityTest]
        public IEnumerator SingleOverInFlightAdditiveOfSameScene_Succeeds() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            UniTask<LoadResult> additive = _loader.LoadScene(Scene("B"), LoadSceneMode.Additive);

            await Must(_loader.LoadScene(Scene("B")), "single B over its own additive load");
            await NotHanging(additive, "superseded additive load");
            Assert.AreEqual("GdfTestSceneB", SceneManager.GetActiveScene().name);
        });

        [UnityTest]
        public IEnumerator UnloadingLastRealScene_IsRefused() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive), "additive B");
            await Must(_loader.UnloadScene(Scene("A")), "unload A");

            LoadResult last = await _loader.UnloadScene(Scene("B")).Timeout(HANG);

            Assert.IsFalse(last.Success, "Unity cannot unload the last scene, so the loader must not claim it did.");
            Assert.IsTrue(SceneManager.GetSceneByName("GdfTestSceneB").isLoaded);
            Assert.AreEqual(ESceneLoadState.Loaded, _loader.GetState(Scene("B")));
        });

        [UnityTest]
        public IEnumerator ParallelUnloads_DoNotRemoveEveryScene() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive), "additive B");

            (LoadResult a, LoadResult b) = await UniTask.WhenAll(_loader.UnloadScene(Scene("A")), _loader.UnloadScene(Scene("B"))).Timeout(HANG);

            Assert.IsFalse(a.Success && b.Success, "Both unloads cannot succeed: one scene must stay loaded.");
            Assert.AreEqual(1, LoadedTestScenes(), "Exactly one test scene must stay loaded.");
        });

        [UnityTest]
        public IEnumerator SceneUnloadedOutsideLoader_IsForgotten() => UniTask.ToCoroutine(async () =>
        {
            await Must(_loader.LoadScene(Scene("A")), "load A");
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive), "additive B");

            await SceneManager.UnloadSceneAsync("GdfTestSceneB").ToUniTask();

            Assert.AreEqual(ESceneLoadState.None, _loader.GetState(Scene("B")));
            LoadResult activate = default;
            Assert.DoesNotThrowAsync(async () => activate = await _loader.ActivateScene(Scene("B")));
            Assert.IsFalse(activate.Success);
            await Must(_loader.LoadScene(Scene("B"), LoadSceneMode.Additive), "load B again");
        });

        [UnityTest]
        public IEnumerator Progress_ReportsOnlyWholePercentChanges() => UniTask.ToCoroutine(async () =>
        {
            List<float> reports = new();
            _progress.ProgressChanged += reports.Add;

            await Must(_loader.LoadScene(Scene("A"), reportProgress: true), "load A with progress");

            for (int i = 1; i < reports.Count; i++)
                Assert.AreNotEqual(Mathf.FloorToInt(reports[i - 1] * 100f), Mathf.FloorToInt(reports[i] * 100f), $"Report {i} repeats the same percent.");
        });

        private static AssetReference Scene(string letter)
        {
#if UNITY_EDITOR
            string[] guids = UnityEditor.AssetDatabase.FindAssets("GdfTestScene" + letter + " t:Scene");
            Assert.AreEqual(1, guids.Length, "Test host scene GdfTestScene" + letter + " is missing.");
            return new AssetReference(guids[0]);
#else
            throw new InvalidOperationException("These tests need the editor's AssetDatabase.");
#endif
        }

        private static async UniTask Must(UniTask<LoadResult> call, string what)
        {
            LoadResult result;
            try
            {
                result = await call.Timeout(HANG);
            }
            catch (TimeoutException)
            {
                Assert.Fail($"{what}: no answer in {HANG.TotalSeconds} s, the scene queue is stuck.");
                return;
            }

            Assert.IsTrue(result.Success, $"{what}: {result.Error}");
        }

        private static async UniTask NotHanging(UniTask<LoadResult> call, string what)
        {
            try
            {
                await call.Timeout(HANG);
            }
            catch (TimeoutException)
            {
                Assert.Fail($"{what}: never returned.");
            }
        }

        private static bool HasHeldTestScene()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.name.StartsWith("GdfTestScene") && !scene.isLoaded)
                    return true;
            }

            return false;
        }

        private static string DescribeScenes()
        {
            System.Text.StringBuilder text = new();
            for (int i = 0; i < SceneManager.sceneCount; i++)
                text.Append(SceneManager.GetSceneAt(i).name).Append(SceneManager.GetSceneAt(i).isLoaded ? "(loaded) " : "(held) ");
            return text.ToString();
        }

        private static int LoadedTestScenes()
        {
            int count = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                if (SceneManager.GetSceneAt(i).name.StartsWith("GdfTestScene") && SceneManager.GetSceneAt(i).isLoaded)
                    count++;
            }

            return count;
        }
    }
}
