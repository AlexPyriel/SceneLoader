# GDF Scene Loader

Addressables-backed runtime scene transition service for Unity.

Package name: `com.gdf.scene-loader`  
Assembly name: `GDF.SceneLoader`

## Features

- Public API: `ISceneLoaderService`, `ISceneLoadingProgress`, `LoadResult`, and `ESceneLoadState`.
- `LoadSceneMode.Single` transitions are exclusive.
- `LoadSceneMode.Additive` transitions can run in parallel for different scene references.
- `LoadSceneMode.Single` rejects additive loads while the single-scene transition is running.
- Duplicate protection:
  - same scene request joins the already in-flight load or is rejected when the activation policy conflicts;
  - duplicate additive requests for the same scene join the already in-flight load or are rejected when the activation policy conflicts;
  - additive requests return an explicit error while a single-scene transition is running;
- Loads a target scene by Unity Addressables `AssetReference` with configurable `LoadSceneMode`, `activateOnLoad`, and `reportProgress`.
- `LoadScene` can either activate the scene immediately or leave it preloaded for later `ActivateScene`.
- Completing a `LoadSceneMode.Single` transition cleans up previously tracked scene handles.
- `LoadSceneMode.Additive` is supported with per-scene in-progress guards.
- `GetState` reports the externally visible state of a scene reference.
- Manual flow support:
  - `ActivateScene` activates a loaded scene by `AssetReference`;
  - `UnloadScene` releases a loaded scene by reference, including a preloaded scene that was never activated;
  - a second `UnloadScene` for the same scene waits for the first one;
  - unloading the last loaded scene is refused with an error result, because Unity cannot unload it.
- A `LoadSceneMode.Single` transition first releases preloaded scenes, which would otherwise hold Unity's scene queue.
- A scene unloaded outside the loader is forgotten, so it can be loaded again.
- Progress is reported only when it changes by a whole percent.
- Explicit operation result via `LoadResult`.
- `LoadScene` takes a `CancellationToken`: a canceled caller gets a `LoadResult` with `Canceled` at once. Addressables
  cannot stop a load midway, so an additive scene nobody else waits for is unloaded as soon as it has loaded, and a new
  load of it starts afresh; a single-scene load always completes, because the scene it replaces may already be gone.

## Requirements

- Unity `6000.0+`
- `com.unity.addressables` `2.8.1+`
- `com.cysharp.unitask`

## Installation (UPM via Git)

Add the package and its git-hosted dependencies to `Packages/manifest.json`. Package Manager reads only version
numbers from a package's own `dependencies`, so it cannot fetch git-hosted ones by itself; skip lines the project
already has:

```json
"com.gdf.scene-loader": "https://github.com/AlexPyriel/SceneLoader.git#v5.0.0",
"com.cysharp.unitask": "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11"
```

For development tracking (not recommended for production), use `#main` instead of a tag.

You can also install it from Unity Package Manager:

- `Window -> Package Manager -> + -> Add package from git URL...`
- `https://github.com/AlexPyriel/SceneLoader.git#v5.0.0`

## Quick Start

1. Resolve the target `AssetReference` in your application layer.
2. Register the package: `SceneLoaderVContainerInstaller` on VContainer, or the bindings from [Using with Zenject / Reflex](#using-with-zenject--reflex).
3. Call `LoadScene`.

```csharp
using Cysharp.Threading.Tasks;
using GDF.SceneLoader;
using UnityEngine.AddressableAssets;

public sealed class GameFlow
{
    private readonly ISceneLoaderService _sceneLoader;
    private readonly AssetReference _gameplayScene;
    private readonly AssetReference _hudScene;

    public GameFlow(ISceneLoaderService sceneLoader, AssetReference gameplayScene, AssetReference hudScene)
    {
        _sceneLoader = sceneLoader;
        _gameplayScene = gameplayScene;
        _hudScene = hudScene;
    }

    public UniTask<LoadResult> LoadGameplay()
    {
        return _sceneLoader.LoadScene(_gameplayScene, reportProgress: true);
    }

    public UniTask<LoadResult> LoadHudOverlay()
    {
        return _sceneLoader.LoadScene(
            _hudScene,
            loadSceneMode: UnityEngine.SceneManagement.LoadSceneMode.Additive,
            activateOnLoad: false,
            reportProgress: false);
    }
}
```

For a manual activation flow, load the target scene from the loading scene and activate it only when the
loading screen is ready to go away:

```csharp
await _sceneLoader.LoadScene(
    gameplaySceneReference,
    loadSceneMode: UnityEngine.SceneManagement.LoadSceneMode.Additive,
    activateOnLoad: false,
    reportProgress: true);
await _sceneLoader.ActivateScene(gameplaySceneReference);
await _sceneLoader.UnloadScene(loadingSceneReference);
```

Use `reportProgress: true` only for the load that should own the shared `ISceneLoadingProgress` channel during a
transition. For example, a loading scene can be shown first with `reportProgress: false`, while the later additive
target-scene load reports the progress that drives the visible loading bar.

Pass a token to stop waiting for a load that no longer matters, such as an overlay of a screen that was closed:

```csharp
LoadResult result = await _sceneLoader.LoadScene(_hudScene, LoadSceneMode.Additive, cancellationToken: destroyCancellationToken);
if (result.Canceled)
{
    return;
}
```

`GetState` is useful when the outer flow needs to make a decision before calling into the loader:

```csharp
if (_sceneLoader.GetState(gameplaySceneReference) == ESceneLoadState.Loading)
{
    return;
}
```

## Upgrading from 4.x

- Calls of `LoadScene` without a token do not change.
- A class that implements `ISceneLoaderService`, such as a test fake, adds the parameter
  `CancellationToken cancellationToken = default` to its `LoadScene`.

## Tests

EditMode tests run in any project that lists the package in `testables`. Play Mode tests load real Addressables
scenes and compile only with the `GDF_PACKAGE_TEST_HOST` scripting define, in a dedicated test project that provides
the test scenes.

## Assembly Definition Notes

`GDF.SceneLoader` uses `autoReferenced: true`.

In most cases, no explicit `.asmdef` reference is required.

## DI Policy

The package exposes `ISceneLoadingProgress` for scene loading progress updates. The implementations
(`SceneLoaderService`, `AddressableSceneLoader`, `UnitySceneActivationState`, `SceneLoadingProgress`) and the seams
they depend on (`IAddressableSceneLoader`, `ISceneActivationState`, `ISceneLoadingProgressReporter`) are public, so
any DI container can wire them and a project can replace the Addressables loader. Load execution and state tracking
stay internal.

Scene reference resolution stays in the host project. Resolve scene keys or enums to `AssetReference` in the outer flow,
then pass the resolved reference into the package API.

### VContainer

Use the VContainer installer when your project uses VContainer. UPM installs are enabled automatically when the
`jp.hadashikick.vcontainer` package is present. Source-based or asset-based installs require the
`SCENE_LOADER_VCONTAINER` scripting define and a `VContainer` assembly in the project:

```csharp
new SceneLoader.Installers.VContainer.SceneLoaderVContainerInstaller().Install(builder);
```

## Using with Zenject / Reflex

The package ships only a VContainer installer. Other containers bind the public types directly; one
`SceneLoadingProgress` instance serves both the read side (`ISceneLoadingProgress`) and the loader's sink.

Zenject (`MonoInstaller` or `Installer`):

```csharp
using GDF.SceneLoader.Internal;
using GDF.SceneLoader.Internal.Loading;

Container.BindInterfacesTo<SceneLoadingProgress>().AsSingle();
Container.Bind<IAddressableSceneLoader>().To<AddressableSceneLoader>().AsSingle();
Container.Bind<ISceneActivationState>().To<UnitySceneActivationState>().AsSingle();
Container.Bind<ISceneLoaderService>().To<SceneLoaderService>().AsSingle();
```

Reflex (`IInstaller`):

```csharp
using GDF.SceneLoader.Internal;
using GDF.SceneLoader.Internal.Loading;

builder.AddSingleton(typeof(SceneLoadingProgress), typeof(ISceneLoadingProgress), typeof(ISceneLoadingProgressReporter));
builder.AddSingleton(typeof(AddressableSceneLoader), typeof(IAddressableSceneLoader));
builder.AddSingleton(typeof(UnitySceneActivationState), typeof(ISceneActivationState));
builder.AddSingleton(typeof(SceneLoaderService), typeof(ISceneLoaderService));
```

## License

MIT. See `LICENSE.md`.
