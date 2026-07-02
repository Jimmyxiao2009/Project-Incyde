# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

律栖 (Incyde) — a UWP local music player targeting Windows 10 Mobile (Lumia 950). Minimum SDK 10586, target SDK 22621.

## Build

Open `Incyde.sln` in Visual Studio 2017+. Select ARM platform for device deployment, x86 for emulator/desktop testing. No CLI build tooling; use VS or MSBuild directly:

```
msbuild Incyde\Incyde.csproj /p:Configuration=Debug /p:Platform=ARM
```

No test framework is set up. No linter configured.

## Architecture

MVVM with a service layer. Services are singletons on `App`:

```
App.Cache → App.Metadata → App.CoverArt → App.Library → App.Playback → App.Player (shared VM)
```

`App.Player` is a shared `PlayerViewModel` instance used by both `BrowserPage` (mini player bar) and `PlayerPage` (full player). Do not create new `PlayerViewModel` instances in pages.

## Key Constraints

- **Min SDK 10586**: No `StackPanel.Spacing`, no `x:Bind` function binding, no C# 7 tuples/`out var`. Use C# 6 features only.
- **Thread safety**: `MediaPlayer` events fire on background threads. `ViewModelBase.NotifyOnUI` dispatches all PropertyChanged to UI thread automatically.
- **File access**: UWP sandboxed. Libraries persist via `FutureAccessList` tokens stored in `LocalSettings`. `LibraryService.LoadSavedLibrariesAsync()` restores them on launch.
- **XAML binding types**: `x:Bind` requires exact type matches — use `Visibility` properties (not `bool`) for visibility bindings, `bool?` for `RadioButton.IsChecked`.
- **Theme resources**: Use `{ThemeResource ...}` (not `{StaticResource ...}`) for brushes defined in `ThemeDictionaries` so they respond to light/dark switching.

## Conventions

- Language: zh-CN for UI strings, English for code identifiers
- No NuGet beyond `Microsoft.NETCore.UniversalWindowsPlatform` (6.2.8)
- One-layer folder scanning: library root → immediate subfolders as groups, no deeper recursion
- Cover art priority: embedded thumbnail → local image file (cover/folder/album.jpg) → online (not yet wired)
- `.incyde` hidden folder per directory for cache storage
