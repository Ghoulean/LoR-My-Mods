# Ruina MCP: known gaps

What the server can't do, does imperfectly, or deliberately leaves out, as of 2026-12-17. Each entry says what
an agent sees, the workaround if there is one, and what would close the gap. Remove an entry once it's fixed and
tested in game; the README documents what works.

Sections:
- [Testing status](#testing-status)
- [Gaps](#gaps)
- [Design decisions](#design-decisions)
- [On watch](#on-watch)
- [Vanilla behaviour, not bugs](#vanilla-behaviour-not-bugs)
- [Possible additions](#possible-additions)
- [Compatibility](#compatibility)

## Testing status

Every tool has been used in game except where listed below. Coverage comes from agent playthroughs (two new
games from the opening through Keter's Realization, and saves through the Reverberation Ensemble, the endgame
Keter Realization and the final reception), plus targeted checks of each tool against the screen. The MCP/HTTP
layer, the `ruina://state` resource and `outputSchema`/`structuredContent` were checked with the official MCP
Python SDK client and Python's `jsonschema`. `smoke_test.py --autoplay` exercises the battle tools but skips
instant pages. The API file, validator and dispatcher were tested with a throwaway harness that isn't in the
repository, since it has no test projects.

**Not tested in game:**
- `fast_forward_story`'s early stops: at story choices, under a popup or tutorial, and at its 45 s limit. A full
  segment to its end is tested.
- `speaker_identity` from the script's character name, for lines whose voice file has no Latin name
  (ch7_Black_ep1_____1, ch8_Yesod_ep5_____1-03). Names from voice files are tested.
- `set_customization workshop_outfit`: choosing a Workshop mod's outfit. No loaded mod adds one; the refusals
  are tested.
- `clear_all_cards`'s fallback. The game's own clear-all (StageController.SetUnequipCardAll) once threw
  ArgumentOutOfRangeException in SpeedDiceUI.DeselectCard (Hod's Realization, Laetitia's phase: a librarian had
  fewer dice than dice UIs); the tool then removes the pages die by die. That state hasn't come up again.
- The timeline `row` (`get_receptions`, `get_credenza`) on a save that hasn't cleared every row. The rows count
  hidden icons too, so the numbers shouldn't shift as rows unlock; only the Complete save has been checked.
- `outputSchema` conformance for tools not used yet. Nothing used so far is logged as a mismatch ("doesn't match
  its outputSchema" in `Player.log`).

**Safeguards that probably can't fire:**
- `close_battle_result`'s "still opening" refusal: the phase turns BattleResult only once the transition ends.
- `equip_key_page`'s check that the old wearer let go of the page. The one known case (a page worn on a floor
  whose Ensemble battle is won) is refused earlier, as the game covers that card with the floor's emblem.

## Gaps

- **Labels from prefab names.** `get_screen` takes a label from the element's text, then per-screen rules,
  then the object's name in words. Those last are the game's prefab names: usually descriptive ('Prefix List
  Up Button'), not always (Customize Librarian's style slots read '1' to '5', with arrows paging through the
  rest, and its colour picker markers read 'Left'). Semantic tools cover every such screen: `set_customization`
  sets each style by number up to the game's own counts (`look_counts`) and each colour directly. Workaround for
  a vague label: `take_screenshot`.
- **Workshop invitations: the toggle isn't pressed or reported.** `send_invitation workshop=true` sends a Workshop
  mod's reception, and `workshop_choices` / `workshop_stage` pick from the game's list when the books make several.
  The tool doesn't press the on-screen toggle, and the state doesn't report whether it's on. The picker's dimmed
  "No Resolved Books 0/0" area isn't reported.
- **`get_screen` costs about a quarter second on busy screens.** It raycasts sample points over every clickable
  candidate: about 250 ms of main-thread time on the library's tower, 30 ms in a battle. A visible hitch when
  called; it isn't polled.
- **Screens that read settled before they take input.** `wait_for_input` returns once the state stops changing.
  A screen that ignores input for a moment after it looks settled needs a `busy` rule, as the title menu
  (UITitleController.isStartBlockButton) and the library's screen change animation (UIBgScreenChangeAnim) have.
  No other case is known; a tool refused, or a click that does nothing, right after `wait_for_input` would be one.
- **Story effects are notes, not pictures.** Each line's `effects` come from the episode's effect file
  (StoryManager.effectDefinition): sounds, screen filters, background changes, characters entering, leaving or
  shaking, emotion marks and body sprite changes. What an illustration or a changed sprite looks like isn't in the
  data: `fast_forward_story` keeps a screenshot of those lines (`image_id`, `get_image`); when advancing line by
  line, `take_screenshot` shows them. Not reported: music, facial expressions (116 sprite names, many misspelt),
  and the few effects the game hard-codes for particular lines in Chapters 1, 6, 7 and 1000 (StoryManager.ClickEvent
  and ChangeDialog). Background names are the game's own: places, episode-numbered illustrations
  (ch8_Malkuth_ep5_1) and some Korean words.
- **Battle appearance changes aren't described.** When a unit changes form mid-battle (Malkuth's Realization:
  Angela's five phases, PassiveAbility_105010's ChangeEgoSkin and SetCustomName), the state's `name` follows the
  new name and the combat log keeps the librarians' remarks on it, but nothing notes the change itself; the new
  look is seen through `get_keypage_appearance` (the unit alone) or `take_screenshot`.
- **The opening movie is lyrics only.** `opening.lyric` and `watch_opening` give the song's translated
  subtitles (GameOpeningController's timed list). The video is reachable only through `take_screenshot`, and the
  song itself not at all. Any key or click skips the movie, `watch_opening` included: it then returns the lines
  shown up to that point.

## Design decisions

- **No call waits longer than 45 s.** MCP clients commonly give up on a request after 60 s (the SDKs' default),
  and the game plays on while the result is thrown away. `wait_for_input` takes at most 45 s; `fast_forward_story`
  and `watch_opening` return after 45 s with what they have, and a second call carries on.
- **The state shows what a player sees.** No reasons the game doesn't show (pages report only `playable`, the
  title menu only `available`), no names or explanations for marks the game shows as a bare icon (`markings`
  give `icon`, plus `desc` only when the game shows one on hover). Where the server itself refuses something,
  its error says why.
- **No tool does what the screen wouldn't take.** While a tutorial panel, a tutorial manual page, a library
  announcement or a popup covers the screen, the game takes input only for it, so every tool but the read-only
  ones, the raw mouse tools (the game's own raycast decides) and the one that answers it is refused
  (ScreenGate, through McpServer.Gate). `tools_now` lists only the tools the gate lets through. Tutorial steps that the game starts on a click the tools don't make are
  started by the tools that stand in for the click: `burn_books` on a new game's first burn (one book, and its +
  opens the burning tutorial), `equip_key_page` on the first key page click (its tutorial, then Equip). Every
  other forced tutorial (each PlayHistory tutorial flag the game checks) is a panel, manual page or popup opened
  when a screen opens. Not forced by the game, so not enforced: the first burn itself (the game only highlights
  Burn Books; Invitation stays clickable), the battle walk-through (the start button offers to quit it), and the
  reception setup's wave-button highlight.
- **Scene searches walk the scene hierarchy, once per read.** Object.FindObjectsOfType goes through every loaded
  object, assets included (about 430,000 in the library, 18 ms a call whatever the type), and
  SingletonBehavior.Instance calls it on every access while the game holds no instance. SceneObjects walks the
  loaded scenes' active hierarchies instead (about 9,500 components, under 1 ms), once per read (a snapshot, a
  gate check, get_screen), keeping each type's list for the read; actions walk afresh on each call. A state read
  costs about 1 ms of main-thread time. `wait_for_input` and the state watcher look at the game every 0.1 s.
- **Saves happen where the game's own screens save.** Library edits set the screens' "changed" flags and save
  when the screen closes or the UI phase changes; reception setup edits aren't saved by themselves (see Vanilla
  behaviour).
- **Give animations time.** Most UI actions take effect within one frame, so the game never draws what a player
  would see along the way: deck edits, key page changes, participation toggles and the like just appear done.
  `burn_books` is the exception: it presses each book's + with 5 frames between presses, then plays the burning
  animation and result screen. Lists aren't scrolled either: `equip_key_page` and `get_key_page` take any key
  page, where a player scrolls the key page list to it first. Decided: in the future, put all such animations
  (and scrolling to what's acted on) behind one server flag, so they can be shown for demonstrations and
  skipped otherwise.

## On watch

Seen once, not reproduced. Look again if they come up in another run.

- **A key page's deck lost when moving the page to another librarian.** In one run `equip_key_page` (unequip
  from the old owner, then equip) left the page with an empty deck, the target librarian reporting 9/9 while
  still wearing their starter page. The game's own equip button keeps the deck; two later attempts kept it too.
- **Credenza rematches skip reception setup.** "Will you enter the book of …? Yes" goes straight into battle
  with the floor's first librarians. Probably the game's own behaviour, not confirmed.

## Vanilla behaviour, not bugs

- **Index Proselytes has no post-battle story.** Its stage names story 5_6_2, which doesn't exist (The Index's
  group in Chapter 5 has one episode), so the Credenza's Post-Battle button does nothing. `get_credenza` reports
  `has_end_story: false` and `play_credenza_story` refuses, checking the game's story data rather than the stage's entry.
The server reports these as the game does them. They look like bugs to an agent.

- **Quitting with a library edit screen open loses its edits.** The Esc menu's Quit (UIEscPanel.OnClickEvent,
  which `choose_menu_option quit` calls too), closing the window and Alt+F4 all go straight to
  Application.Quit, and the game saves nothing on quit (GlobalGameManager.OnApplicationQuit is empty), so the
  open screen's unsaved edits are lost for a player too. Leave the screen (e.g. click another menu) before
  quitting.
- **Reception setup edits aren't saved until the next save.** Its key page slots clear the panel's save flag
  instead of setting it (UISettingInvenEquipPageSlot), and its deck list saves only on a UI phase change, so
  changes stay in memory until the next save, at the latest the reception's end (StageController.GameOver).
- **Saved decks can be renamed only when saving.** The game's saved deck list has no rename; `save_deck`'s
  `name` names a deck as it's saved.
- **Black Swan leaves every librarian Fatal after its mass attack.** In Hod's Realization, while the Fourth
  Brother lives, Black Swan's attacks set their target's resistances to Fatal for the hit
  (PassiveAbility_305511.BeforeGiveDamage, restored in AfterGiveDamage). Single-target hits are restored; after
  its mass attack (Shriek of Broken Dreams) every librarian stays Fatal for the rest of the fight, so even
  TestPage cheat key pages (immune to everything) take damage. Killing Black Swan (160 HP) before its mass attack
  avoids it.
- **A staggered unit is Fatal whatever its key page** (BattleUnitModel.GetResistHP). In Hod's Realization's Shy
  Look phase, a lost clash against some of her pages destroys the librarian's stagger
  (DiceCardAbility_hod_final_shylooktoday_6).
- **The Time abno page's clock runs about 10% slower than wall time** (EmotionCardAbility_silence1: 30 s on it
  take about 33.5 s, since it adds the wait phase's fixed-update deltas). `time_left` reads the game's own count.
- **Reopening the Passive Attribution filter popup shifts its cost buttons up one.** Its Open redraws the
  buttons from the applied costs as if they were button indexes (UIPassiveDetailFilterPanel.UpdateFilterSlots):
  pick cost 2, close the popup, reopen it, and 3 is lit; the next change applies 3. `set_attribution_filters`
  reports a `note` while the lit buttons and the applied costs differ; setting `costs` again puts them back in
  step.
- **Light restored at full light is lost.** Restoring clamps at `light_max`, which includes light reserved by
  pages already on dice.
- **An instant page replaces the page on the die it's played on.** `play_card` needs a `die` even for instant
  pages, as the game does; the result says when a page went back to the hand.
- **Mass attacks resolve first.** Every librarian's mass attack resolves before any enemy's, and all of them
  before the clashes (StageController.CheckFarAreaPlayPhase), whatever the speed dice.
- **Instant kills don't appear in the combat log.** The game's own log leaves them out too; the page shows on
  the enemy's speed dice beforehand.
- **An invisible key page panel keeps catching clicks.** After clicking a key page on the Key Page tab and
  switching tabs, its action buttons and detail rows stay hit-testable though nothing is drawn, on later
  screens too (on reception setup they cover the Hod, Yesod and Netzach floor buttons, for a real mouse as
  well). `get_screen` lists what a click would reach, so it lists them and leaves out the covered buttons;
  `choose_reception_floor` still works. Possible addition: flag such elements as not drawn.
- **Burn list + buttons ignore clicks during the first-burn tutorial** once one book is listed
  (UIBookPanel.AddFeedingBook_Floor); their labels end in '| disabled'.
- **The Manual's Quit text takes no clicks**: the content page covers it. `close_manual` or `escape` close it.
- **Keter's Realization**: a stage win shows no end banner (KeterFinalMapManager.SetPhaseWinEffect plays
  instead), so `battle.end_banner` is absent; the next stage's story and battle follow with no setup screen
  (EndBattlePhase_creature).
- **The Ensemble's result screen** carries a one-button popup ("The rewards … can only be redeemed once.")
  over `battle_result`; `answer_popup` ok, then `close_battle_result`.
- **The Purple Tear starts each battle in a random stance** (PassiveAbility_250127.InitPurple), so a deck in
  only one stance can leave her with no pages.
- **Garbled names on purpose**: Distorted Yan's key page ("얀샋ㄷ요무’s Page") is named so in the game's own
  English text.

## Possible additions

- Game speed control. Deferred: maybe for debugging, rejected for real game runs, and it needs an additional
  mod in any case.
- MCP protocol revision 2026-07-28. The server negotiates 2025-06-18 at most, so clients on the newer revision
  fall back to it. Supporting the new one means at least `subscriptions/listen` in place of
  `resources/subscribe` for the `ruina://state` notifications.

## Compatibility

- Assumes a vanilla game. Mods that replace the battle UI, or patch the same `LevelUpUI` / `StageController`
  code, may confuse the `awaiting` detection.
- Combat log hooks are patched one at a time. One that fails after a game update is logged in `Player.log`,
  and that kind of event is missing from the log.
