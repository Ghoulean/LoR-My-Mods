# Ruina MCP: known gaps

What the server can't do, does imperfectly, or deliberately leaves out, as of 2026-12-19. Each entry says what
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
instant pages. Every result is checked against its tool's `outputSchema`, and a mismatch is logged ("doesn't
match its outputSchema" in `Player.log`); none is logged. The API file, validator and dispatcher were tested
with a throwaway harness that isn't in the repository, since it has no test projects.

**Not tested in game:**
- `set_customization workshop_outfit`: choosing a Workshop mod's outfit. Needs a Workshop mod that adds an
  outfit; the base game has none. The refusals are tested.

**Safeguards that probably can't fire:**
- The shown clicks' fallbacks (BattleClicks): when a step can't be shown, the tool acts directly and logs
  "play_card: could not show the clicks", "remove_card: could not show the clicks" or "switch_clash_target: the
  switch-target indicator wasn't up" in `Player.log`. The tools first check everything the game's click handlers
  check, so no known state leads there.
- `play_card`'s `placed: false` (the page is no longer on the die after the play, so there's no `clash` either) and
  its "The game adjusted the target" note. BattlePlayingCardSlotDetail.AddCard runs the page script's OnApplyCard
  before it stores the page on the die with the target it was given, and afterwards only reserves the light and
  redirects the target die. The base game's OnApplyCard scripts touch neither dice nor targets. Both stay for mods.
- `close_battle_result`'s "still opening" refusal: the phase turns BattleResult only once the transition ends.
- `equip_key_page`'s check that the old wearer let go of the page. The one known case (a page worn on a floor
  whose Ensemble battle is won) is refused earlier, as the game covers that card with the floor's emblem.
- `fast_forward_story`'s `covered` stop, for a popup or tutorial opening while a story plays. In the base game
  nothing opens one then: the story effect files have no popup or tutorial effect, the game's alarm popup and
  tutorials are raised by library and battle screens, and the story's only popup is its choice window, whose
  confirmation opens after a `choices` stop. It stays for mods. Its other stops are tested (end of segment, story
  choices, the 45 s limit), as is the refusal when a popup is already open.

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
- **Tools that stand for a player's clicks show them.** A UI action takes effect within one frame, so done
  directly the game would never draw what a player sees along the way. The tools the README lists as showing a
  player's clicks (`play_card`, `remove_card`, `switch_clash_target`, the library's deck, key page, symbol and
  customization tools, `burn_books`, `send_invitation`, the Passive Attribution tools) scroll lists to what they
  act on, hover and click it, and pause so each step is drawn, timed in real time (UiAnimation, BattleClicks) so
  they look the same at any frame rate. Read tools such as `get_key_page` take any item without scrolling.
  Calls made back to back still show every step, but a game animation that outlasts a step can be cut short by
  the next one: a donor book's add animation in the Passive Attribution window ends at the next click
  (PassiveAttribution.SettleBookAnimations), since the window redraws its donor list on each click and an
  unfinished add animation would otherwise replay every time. Planned: one server flag to turn all of this off
  where no one is watching.

## On watch

Seen once, not reproduced. Look again if they come up in another run.

- **A key page's deck lost when moving the page to another librarian.** Once, `equip_key_page` (unequip from the
  old owner, then equip) left the page with an empty deck, the target librarian reporting 9/9 while still
  wearing their starter page. The game's own equip button keeps the deck, and so did `equip_key_page` on every
  other attempt.
- **Credenza rematches skip reception setup.** "Will you enter the book of …? Yes" goes straight into battle
  with the floor's first librarians. Probably the game's own behaviour, not confirmed.

## Vanilla behaviour, not bugs

The server reports these as the game does them. They look like bugs to an agent.

- **Index Proselytes has no post-battle story.** Its stage names story 5_6_2, which doesn't exist (The Index's
  group in Chapter 5 has one episode), so the Credenza's Post-Battle button does nothing. `get_credenza` reports
  `has_end_story: false` and `play_credenza_story` refuses, checking the game's story data rather than the stage's entry.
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
- **The game's clear-all (Backspace) can leave pages on dice.** A librarian's speed dice UIs are never removed
  (SpeedDiceSetter.SetSpeedDicesBeforeRoll only adds), so after a scene with more dice than the current one
  (Dead Silence's extra die, or Hod's Realization in Laetitia's phase), StageController.SetUnequipCardAll throws
  ArgumentOutOfRangeException in SpeedDiceUI.DeselectCard and stops partway. `clear_all_cards` then removes the
  remaining pages die by die and logs "clear_all_cards: the game's clear-all threw" in `Player.log`.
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
