# Aetherfall: The Living Codex

A turn-based tabletop dungeon crawler for Windows, made in Unity 6.7 LTS (URP).

## Play

Install **Aetherfall** from [Nwah Launcher](https://github.com/DunchCraft/Nwah-Launcher/releases/latest), or download
`Aetherfall-Windows.zip` from the [latest release](https://github.com/DunchCraft/Dunch-RPG-Dungeon/releases/latest),
extract it and run `Aetherfall.exe`. Saves live outside the game folder, so updating keeps them.

## What is in this repository

The source code, scenes, prefabs, project settings, tools and the models made by the scripts in `Tools/BlenderForge`.

**Not included:** art from purchased Unity Asset Store packs, Mixamo animations and the UI art. Those licences let the
art ship inside the built game but not be shared as files. A fresh clone therefore does not build a complete game.
The releases are built on the author's machine, which has the art.

## Publish an update

Close the Unity editor, then run in PowerShell from the project folder:

```powershell
powershell -ExecutionPolicy Bypass -File Tools\Release\publish.ps1 -Notes "What changed"
```

It raises the version, builds the Windows player, zips it, commits and pushes the source, and creates a GitHub release.
Nwah Launcher offers the update to players the next time it syncs. Pass `-Version 1.0.0` to choose the number.

Keep the release asset named `Aetherfall-Windows.zip` and do not publish a release without it: the launcher installs
that file from the newest release.
