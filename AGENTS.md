# AGENTS.md

Guidance for agents working in this repository.

This is a monorepo of small, independent mods for **Library of Ruina** (Steam app ID `1256670`). Each top-level
folder is one mod, and each mod is built, deployed and uploaded to the Steam Workshop on its own.

## Repository layout

```
<repo root>/
├── AGENTS.md
├── .editorconfig              # code style for every mod
├── .gitattributes
├── .gitignore
├── Directory.Build.props      # shared build settings (target framework, GameDir, HarmonyX, core game references)
├── Directory.Build.targets    # shared build targets
└── <ModName>/
    ├── StageModInfo.xml       # mod manifest the game reads (ID, title, description, version)
    ├── Assemblies/            # build output, loaded by the game; committed so the folder is ready to ship
    ├── Resource/              # (optional) images and other files loaded at runtime
    ├── Source/
    │   ├── <ModName>.csproj   # only the extra game assemblies this mod references
    │   └── *.cs
    ├── preview.jpg            # (optional) Workshop preview image, under 1 MB
    ├── workshop.vdf.example   # template for the SteamCMD Workshop item file (committed)
    └── workshop.vdf           # your filled-in copy (git-ignored, never committed)
```

What the game loads from a mod folder: `StageModInfo.xml`, `Assemblies/` and anything the code reads at runtime
(such as `Resource/`). The rest (`Source/`, the `.vdf` files, notes) is for development only.

## Required tooling

| Tool | Why |
|---|---|
| Windows | The game and its mod loader are Windows builds. |
| **Library of Ruina** (Steam) | The mods compile against the game's own assemblies, and you need the game to test. |
| **.NET SDK** 6.0 or newer | Builds the SDK-style projects. The projects target `net472`; the SDK downloads the .NET Framework reference assemblies by itself, so no separate targeting pack is needed. |
| Git | Version control. |

NuGet restores **HarmonyX 2.9.0** on the first build. Nothing else needs to be installed by hand.

### Game install location

The build reads the game's assemblies from `<GameDir>\LibraryOfRuina_Data\Managed`. `GameDir` defaults to the
standard Steam location:

```
C:\Program Files (x86)\Steam\steamapps\common\Library Of Ruina
```

If the game is somewhere else (another drive or Steam library), find the folder with Steam → right-click
Library of Ruina → **Manage → Browse local files**. Then use one of these:

- Set a `GameDir` environment variable to that folder.
- Pass it to each build: `dotnet build ... -p:GameDir="D:\SteamLibrary\steamapps\common\Library Of Ruina"`.
- Create `Directory.Build.user.props` at the repository root (it is git-ignored):

  ```xml
  <Project>
    <PropertyGroup>
      <GameDir>D:\SteamLibrary\steamapps\common\Library Of Ruina</GameDir>
    </PropertyGroup>
  </Project>
  ```

Never commit a machine-specific path.

## Optional tooling

| Tool | Why |
|---|---|
| **A .NET decompiler** (strongly recommended): [ILSpy](https://github.com/icsharpcode/ILSpy), its command-line tool `ilspycmd` (`dotnet tool install -g ilspycmd`), [dnSpyEx](https://github.com/dnSpyEx/dnSpy), or JetBrains [dotPeek](https://www.jetbrains.com/decompiler/) (free) | The game ships no source, and nearly every patch targets game code. See below. |
| **SteamCMD** | Uploads mods to the Steam Workshop from the command line. Only needed by the mod's publisher. See [Uploading to the Workshop](#uploading-to-the-workshop). |
| An IDE: Visual Studio, JetBrains Rider, or VS Code with the C# Dev Kit | Editing and debugging. All of them read `.editorconfig`. |

### Decompiling the game (recommended)

Harmony patches name game types and methods by string and change their IL, so you need to read the code you
are patching. Decompile the game's main assembly into a folder **outside this repository**:

```powershell
ilspycmd -p -o <output folder outside the repo> "<GameDir>\LibraryOfRuina_Data\Managed\Assembly-CSharp.dll"
```

- `-p` writes a browsable project with one file per type. Search it with grep or open it in an IDE.
- With a GUI decompiler, export the assembly as a project instead. In ILSpy: **File → Save Code**. In dotPeek:
  right-click the assembly → **Export to Project**. In dnSpyEx: **File → Export to Project**.
- Decompile other assemblies in `Managed\` the same way when you need them (for example `UnityEngine.UI.dll`).
- Decompile again after a game update. Patches that name methods by string fail quietly when the game renames them.
- **Do not commit decompiled game code** to this repository. It belongs to the game's developer.

Agents: if the user has pointed you at a decompiled copy, search it before writing or changing a patch. Confirm
the exact type name, method name, signature and (for transpilers) IL shape. Don't guess.

## Building

Build one mod:

```powershell
dotnet build <ModName>\Source\<ModName>.csproj
```

Build every mod:

```powershell
Get-ChildItem */Source/*.csproj | ForEach-Object { dotnet build $_.FullName }
```

The output goes straight into `<ModName>\Assemblies\`: the mod's DLL and PDB, plus `0Harmony.dll`,
`Mono.Cecil.dll`, `MonoMod.RuntimeDetour.dll` and `MonoMod.Utils.dll`. Each mod ships its own HarmonyX.
The version matches what other popular Library of Ruina mods ship, so the copies don't conflict at runtime.

When a source change will be released, rebuild and commit the updated `Assemblies/` with it, so the folder in
Git always matches the source. PDB files are git-ignored.

## Testing in game

1. Copy the mod folder to `<GameDir>\LibraryOfRuina_Data\Mods\<FolderName>\`. Only `StageModInfo.xml`,
   `Assemblies/`, any runtime resources (`Resource/`) and the preview image are needed.
   `python install_mod.py <ModName> [--build] [--game-dir <path>]` does this: it builds if asked, finds the
   game the same way the build does, installs under the folder name from `contentfolder` in the mod's
   `workshop.vdf` if there is one, and replaces the deployed folder so stale files aren't uploaded.
2. Start the game with the **"LOR With Mods"** launch option, and enable the mod in the in-game mod list.
3. Read the log at `%USERPROFILE%\AppData\LocalLow\Project Moon\LibraryOfRuina\Player.log`. The previous
   session's log is `Player-prev.log`. Each mod prefixes its log lines with `[<ModName>]`.

The game loads DLLs at startup, so restart it after every rebuild.

For testing or playing through the Ruina MCP server (scripted launch, swapping in saves, the agent loop), see
[AGENTIC_TESTING.md](AGENTIC_TESTING.md).

## Uploading to the Workshop

Uploads use SteamCMD's `workshop_build_item`, driven by a small `.vdf` item file in each mod folder.

1. Copy `workshop.vdf.example` to `workshop.vdf` in the same folder, and replace every `<placeholder>`.
   - `publishedfileid`: the number after `?id=` in the item's Workshop URL, or `0` to create a new item.
     For a new item, SteamCMD writes the new ID back into the file, so later uploads update the same item.
   - `contentfolder`: point it at the **deployed copy** in the game's `Mods` folder, not at the repository
     folder. Otherwise `Source/` and `workshop.vdf` (which holds your local paths) are uploaded too.
   - Write backslashes as `\\` and quotes as `\"`.
   - To update only the files, delete the `title`, `description`, `previewfile` and `visibility` lines.
     Fields you leave out keep their current values on the Workshop.
2. Log in once: `steamcmd +login <steam_username> +quit`. The account must own the game.
3. Upload:

   ```powershell
   steamcmd +login <steam_username> +workshop_build_item "<absolute path to>\workshop.vdf" +quit
   ```

   A successful run ends with `Success.`

`workshop.vdf` is git-ignored: it holds local paths and publisher-specific IDs. Keep `workshop.vdf.example`
structurally in sync with it, with placeholders in place of the values. SteamCMD can't set Workshop tags. Set
them on the item's Workshop page.

## Code conventions

- Follow `.editorconfig` at the repository root: 4-space indents, Allman braces, braces on every `if`/loop
  body, block bodies for named methods (`=>` only for lambdas), explicit access modifiers, `_camelCase` private
  fields. `dotnet build` reports these rules as `IDE` warnings; a change should not add any.
- Comments explain *why*: which vanilla behaviour a patch replaces and what would break without it.
- Harmony IDs use the form `ghoulean.<modname>` (lowercase), defined as `Initializer.HarmonyId`.
- Catch and log patching failures (with the mod's `[<ModName>]` prefix) instead of letting them escape
  `OnInitializeMod`, so a patch broken by a game update fails visibly in `Player.log` and doesn't take other mods down.
- Keep mods independent. Shared build settings belong in `Directory.Build.props`/`.targets`. Don't add code
  that one mod's project references from another's.
- Bump `<Version>` in `StageModInfo.xml` when releasing a change.

## Adding a new mod

1. Create `<ModName>/` with `StageModInfo.xml` (copy one from an existing mod and change the `Workshop` fields),
   `Source/<ModName>.csproj` and `Source/Initializer.cs` (a class deriving from `ModInitializer`).
2. The csproj needs only `<Project Sdk="Microsoft.NET.Sdk">` plus any game assemblies beyond `Assembly-CSharp`
   and `UnityEngine.CoreModule`. Reference them from `$(ManagedDir)` with `<Private>false</Private>`.
3. Add a `workshop.vdf.example`.
4. Build, test in game, and commit the source together with `Assemblies/`.
