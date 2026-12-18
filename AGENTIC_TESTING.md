# Agentic testing and gameplay

How an agent (or a person driving one) builds a mod, starts Library of Ruina with it, loads a save at the point
the test needs, and plays or checks the game through the [Ruina MCP](RuinaMCP/README.md) server. The same loop
serves two purposes:

- **Testing a mod**, RuinaMCP or any other: rebuild, restart, put the game in the state the change is about, and
  check it on screen and in `Player.log`.
- **Playing the game**: an agent connected to RuinaMCP plays receptions, manages the library and so on, with no
  more information than a player has.

The pieces:

| Piece | Where | What it does |
|---|---|---|
| `install_mod.py` | repository root | Builds a mod and installs it into the game's `Mods` folder. |
| `launch_game/launch_ruina.bat` | this repository | Starts the game through Steam, vanilla or with mods. |
| `launch_game/click_through_mods.ps1` | this repository | Clicks through the two start-up screens that appear before any mod is loaded. |
| `game_saves/install_save.py` | this repository | Replaces the game's save with one of the saves in `game_saves/`. |
| `RuinaMCP/` | this repository | The MCP server inside the game, plus `smoke_test.py` to check it without an agent. |
| A decompiled copy of the game | outside this repository (recommended) | Lets an agent read the game code it patches or drives. See [Recommended outside tools](#recommended-outside-tools). |
| A save data editor | outside this repository (recommended) | Lets an agent read and change a save before installing it. See [Recommended outside tools](#recommended-outside-tools). |
| TestPage and NoLimits mods | Steam Workshop (recommended) | Cheat mods that let a test skip ahead: an invincible key page, and copies of it beyond the usual limits. See [Cheat mods for testing](#cheat-mods-for-testing). |

## The loop

1. **Close the game** if it's running (see [Closing the game](#closing-the-game)). The game loads mod DLLs only at
   start-up, and it keeps its save in memory and writes it back, which would undo a save install.
2. **Build and install** the mod(s) under test:

   ```powershell
   python install_mod.py RuinaMCP --build
   python install_mod.py <OtherMod> --build      # any other mod the test needs
   ```

3. **Install a save** for the point in the game the test needs, if any (see [Save files](#save-files)):

   ```powershell
   python game_saves/install_save.py "game_saves/v2 Beta/Star of the City/SotC2-A/save_slot_1.dat"
   ```

4. **Launch with mods and click through the start-up screens:**

   ```powershell
   powershell -ExecutionPolicy Bypass -File launch_game/click_through_mods.ps1 -Launch -ParkMouse
   ```

5. **Get to the library** through RuinaMCP (see [After launch](#after-launch)).
6. **Test or play.** Drive the game through the MCP tools and read `Player.log`.
7. **Record what you found.** RuinaMCP keeps its open issues in [KNOWN_GAPS.md](RuinaMCP/KNOWN_GAPS.md): add
   what's still open and remove entries once they're fixed *and* tested in game.

## Launching the game

`launch_game/launch_ruina.bat` starts the game through Steam, so DRM, the overlay and playtime work as usual:

```bat
launch_game\launch_ruina.bat           rem vanilla: mods (and so RuinaMCP) are not loaded
launch_game\launch_ruina.bat mods      rem "LOR With Mods" (LibraryOfRuina.exe -mod)
```

Always use `mods` for agentic work. Without it RuinaMCP never starts, and the agent has nothing to connect to.

### The start-up screens

Started with mods, the game shows two screens before any mod code runs, so RuinaMCP can't dismiss them:

1. **The Mods list** (`launch_game/ModSelectionMenu.png`), with an OK button at the bottom right. Until it's
   pressed, no mod loads and the server isn't listening.
2. **An Error Log popup** (`launch_game/ModSelectionMenu2.png`), shown only when the mod loader reports
   something. The usual message, that an assembly with the same name already exists (MonoMod and friends,
   which several mods ship), is harmless.

`launch_game/click_through_mods.ps1` presses both with real OS mouse clicks. It finds the game window, recognises
each screen from the window's own pixels (so another window in front of the game doesn't matter), and clicks
its OK. Coordinates are scaled from 1920×1080, so any 16:9 resolution works.

```powershell
powershell -ExecutionPolicy Bypass -File launch_game/click_through_mods.ps1 [-Launch] [-ParkMouse] [-TimeoutSeconds 180] [-ErrorLogTimeoutSeconds 60]
```

| Parameter | Effect |
|---|---|
| `-Launch` | Runs `launch_ruina.bat mods` first. Without it, the script works on a game that's already starting. |
| `-ParkMouse` | Moves the mouse to the lower-left corner of the game's monitor when done, so the cursor doesn't hover over (and highlight) anything in the game. |
| `-TimeoutSeconds` | How long to wait for the game window and the Mods list. |
| `-ErrorLogTimeoutSeconds` | How long to wait for the Error Log after the Mods list. If none appears, the script assumes there is none. |

It prints each step and ends with `Done.` (exit code 0). A non-zero exit means the window or the Mods list never
appeared.

If the Error Log is still open afterwards, RuinaMCP is already listening by then: the state shows it as a
`popup`, and `answer_popup` with `ok` closes it.

### After launch

Once the Mods list is closed, check `Player.log` for
`[RuinaMCP] Listening on http://127.0.0.1:47470/mcp`, or run `python RuinaMCP/smoke_test.py`. Then, through
the MCP tools:

1. `wait_for_input`. If the Error Log popup is still up, `answer_popup ok`.
2. The opening movie (`scene: opening`, `awaiting: story`): `skip_story`.
3. The title screen: `choose_title_option continue` loads the save.

From there the state's `awaiting`, `hint` and `tools_now` say what the game waits for and which tools act on it.

### Closing the game

- From the game: `choose_menu_option quit` from the game menu (`escape` opens it), or
  `choose_title_option exit` on the title screen. This closes the MCP server with it.
- From the shell: `Stop-Process -Name LibraryOfRuina`. The game doesn't get to write its save back, which is
  what you want right before installing another save. Stop only a game you started.

## Save files

`game_saves/` holds saves at many points of the story. Each folder has a `save_slot_1.dat`, the only file the game
reads, and usually a `save_slot_1.json`, the same save decoded to readable JSON. Folders are named after the
furthest row of the story completed, with suffixes:

- `-B` / `-A`: before / after that row's abnormality battles.
- `-R`: Realizations done.

So `Urban Nightmare/UN2-A` has every Urban Nightmare reception and abnormality battle done, and `UN2-R` adds the
first Realizations. `Impuritas Civitatis` also has saves just before particular endgame fights (each
Reverberation Ensemble stage, the Black Silence, the Distorted Ensemble, a few abnormality battles), and
`Complete` is a finished game. `game_saves/README.docx` lists what each save has completed (it contains
spoilers).

In general the saves have every book, key page and combat page available at that point, and all librarians wear
an empty Assistant Librarian page with no battle symbols. Saves in `v2 Beta` were updated programmatically and
are less tested than the rest.

### Installing a save

```powershell
python game_saves/install_save.py <save file> [--name <file name>] [--save-dir <path>]
```

- Copies the file into the game's save folder
  (`%USERPROFILE%\AppData\LocalLow\Project Moon\LibraryOfRuina`) as `save_slot_1.dat`, whatever the source is
  called. The source is left untouched.
- **Overwrites the current save without a backup.** Keep backups of saves you care about outside the game's
  folder.
- **Close the game first.** A running game writes its in-memory save back and undoes the install.
- `--name` installs under another file name (the game ignores other names, so this is rarely useful).
  `--save-dir` points at another save folder.

Then launch and choose **Continue** on the title screen.

## Checking results

- **The game state**: `get_game_state` / `wait_for_input`, `get_screen` for what can be clicked, and
  `take_screenshot` to compare with what's drawn.
- **The combat log**: `get_combat_log`, and new entries in every state.
- **`Player.log`**: `%USERPROFILE%\AppData\LocalLow\Project Moon\LibraryOfRuina\Player.log`, and
  `Player-prev.log` for the previous session. Each mod prefixes its lines with `[<ModName>]`. RuinaMCP logs
  patching failures, tools without handlers, unreadable states and responses that don't match their
  `outputSchema` there.
- **Without an agent**: `python RuinaMCP/smoke_test.py` prints the state, `--call <tool> '<json args>'` calls one
  tool, and `--autoplay` plays the current reception badly but completely, which exercises the battle tools.

## Playing the game through RuinaMCP

Connect an MCP client (for Claude Code:
`claude mcp add --transport http ruina http://127.0.0.1:47470/mcp`) and ask it to play. Keep these in mind:

- **The agent starts from a blank slate.** The server explains only the interface, not the game's rules or
  strategy. An agent learns those from the tutorials, the manual (`get_manual`), the on-screen text and trial
  and error, as a player does. Keep strategy advice out of the server's instructions and tool descriptions.
- **Wait, don't poll.** Use `wait_for_input` between actions, or subscribe to the `ruina://state` resource.
  `wait_for_input` returns once the screen has settled; a loop of `get_game_state` can catch screens mid-change.
- **Use `changes_only`** on long sessions: the patches are a fraction of the full state.
- **The game keeps running.** RuinaMCP sets the game to run in the background, so it keeps ticking while the
  agent's terminal has focus.
- **Changing the save is part of play.** Spending books, editing decks and losing receptions all change the save.
  Reinstall a save from `game_saves/` to start over.

## Recommended outside tools

These tools and mods live outside this repository, and none is required. They make an agent much more
effective, so set them up if you can and tell the agent where they are.

### A decompiled copy of the game

The game ships no source code, and almost every patch and every RuinaMCP tool names game types and methods by
string. A decompiled copy of the game's main assembly (`Assembly-CSharp.dll`), kept outside this repository,
lets an agent confirm type names, method signatures and IL before writing a patch, and find out what a screen's
buttons really call. [AGENTS.md](AGENTS.md#decompiling-the-game-recommended) explains how to make one.

Agents: it's large. Search it for the type or method at hand rather than reading it through. Never copy
decompiled code into this repository.

### A save data editor

The game's save (`save_slot_1.dat`) isn't plain text. A save data editor that converts it to JSON and back (the
`.json` files next to the saves in `game_saves/` came from one) lets an agent:

- read what a save holds (inventory, librarians, key pages, decks, progress) without starting the game;
- make a save that starts exactly where a test needs, such as a deck built for one fight, a page in the
  inventory, or a reception unlocked;
- check what the game wrote to the save after a test.

Edit a copy and install it with `install_save.py`.

### Cheat mods for testing

Two Workshop mods help a test reach the situation it's about, instead of winning fights to get there. Install them
in the game's `Mods` folder and enable them in the Mods list with the mod under test. They're for testing only:
leave them off when an agent plays the game for real.

- **TestPage** adds an invincible cheat key page. Put it on a librarian to survive any fight while a test looks at
  something else, such as a mechanic, a dialogue or an end-of-battle screen. It also adds a Workshop reception: with
  the Invitation screen's Workshop toggle on, one Book of Rats (`send_invitation` with `workshop=true`) sends a
  fight against a Finn with 1 HP and 1 stagger, which gives a quick win.
- **NoLimits** lifts the game's usual resource limits. For testing, that lets an agent put several copies of the
  TestPage cheat key page into the library, so more than one librarian can wear one. As a side effect, vanilla key
  pages can break their limits too, so a librarian set up with NoLimits on may not be legal in an unmodded game.
