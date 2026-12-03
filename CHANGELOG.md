# Changelog

## [5.0.0] - 2026-12-03

Breaking release: `LoadScene` takes a cancellation token.

### Added

- `LoadResult.Canceled`: the caller canceled the load through its token.

### Changed (breaking)

- `ISceneLoaderService.LoadScene` takes an optional `CancellationToken` as its last parameter; a class that implements
  the interface (a test fake) adds it. A canceled caller gets its result at once. An additive scene nobody else waits
  for is unloaded as soon as Addressables finishes loading it, and a new load of it starts afresh; a single-scene load
  always completes, because the scene it replaces may already be gone.

## [4.0.1] - 2026-11-30

Patch release: the 4.0.0 changelog section opens with its summary. No code changes.

### Changed

- The 4.0.0 section of this changelog starts with a one-line summary of that release.
- README install examples point to the patch tags.

## [4.0.0] - 2026-11-30

Breaking release: the namespace becomes `GDF.SceneLoader`; code that uses the package changes one `using`.

### Changed (breaking)

- Namespaces carry the `GDF.` prefix: `SceneLoader` → `GDF.SceneLoader` (with `.Internal` and
  `.Installers.VContainer`). Replace `using SceneLoader;` with `using GDF.SceneLoader;`. Assembly names do not change.

## [3.0.0] - 2026-11-29

Breaking only for projects that implement `ISceneActivationState` themselves.

### Changed

- `ISceneActivationState` has `Exists`, `IsActivated` and `CountLoadedScenes`.
- `UnloadScene` of the last loaded scene returns an error result.

### Fixed

- A preloaded scene (`activateOnLoad: false`) no longer blocks later loads and unloads: a `Single` transition and
  `UnloadScene` activate it first, then unload it.
- `UnloadScene` reports success only after the scene is gone; concurrent unloads of one scene share one operation.
- A scene unloaded outside the loader is no longer reported as loaded.
- `Dispose` no longer waits forever behind a preloaded scene.
- Scene loading no longer allocates on every frame.
- The services start under Medium and High managed code stripping: their constructors are marked `[Preserve]`,
  so VContainer can still create them after the Unity linker runs.

## [2.0.0] - 2026-11-06

Breaking release for projects on Zenject or Reflex. VContainer projects upgrade with no code changes.

### Changed

- `SceneLoaderService`, `AddressableSceneLoader`, `UnitySceneActivationState` and `SceneLoadingProgress` are
  `public sealed` with public constructors.
- `IAddressableSceneLoader`, `ISceneActivationState` and `ISceneLoadingProgressReporter` are public, so a project can
  replace the Addressables loader or the active-scene probe.

### Removed

- Zenject installer (`SceneLoaderZenjectInstaller`) and Reflex installer (`SceneLoaderReflexInstaller`). The README
  section "Using with Zenject / Reflex" shows the replacement bindings.

## [1.0.0] - 2026-05-26

- Initial public release of the package.
- Low-level scene loading API exposed through `ISceneLoaderService`.
- Scene state queries exposed through `ESceneLoadState`.
- Scene loading progress exposed through `ISceneLoadingProgress`.
- Scene loading results exposed through `LoadResult`.
- DI installers for VContainer, Zenject/Extenject, and Reflex.
- Additive scene loads, single-scene transitions, explicit progress reporting, activation control, and request cancellation.
