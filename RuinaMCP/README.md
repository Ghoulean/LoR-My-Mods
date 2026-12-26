# Ruina MCP (prototype)

Lets an AI agent play Library of Ruina from start to finish. The mod runs an [MCP](https://modelcontextprotocol.io)
server inside the game process. It starts with the game and gives any MCP client (Claude Code, Claude
Desktop, ChatGPT through a bridge, your own agent) the game state and the actions a player could take next:
title screen, story, invitations, reception setup, battles (including abnormality battles), results, book
burning, key pages and deckbuilding.

```
http://127.0.0.1:47470/mcp      (MCP Streamable HTTP, loopback only)
```

Status: **prototype**. Agents have played it in game, but the newest changes are untested there. See
[KNOWN_GAPS.md](KNOWN_GAPS.md).

The agent starts from a blank slate. The server's MCP `instructions`, tool descriptions and hints explain
only the interface: how to read the screen and give input. They say nothing about the game's rules or strategy.
The agent learns those as a player does, from the in-game tutorials, the on-screen text and trial and error.
Every state the server returns names what kind of input the game is waiting for and the tools that give it.
Keep it that way when adding tools: describe what a tool does on screen, not how the game works.

## Quick start

1. Build and install: `python install_mod.py RuinaMCP --build` from the repository root.
2. Start the game with **LOR With Mods** and enable *Ruina MCP* in the mod list. Restart the game if it asks.
3. Check `Player.log` for `[RuinaMCP] Listening on http://127.0.0.1:47470/mcp`.
4. Connect a client:
   - Claude Code: `claude mcp add --transport http ruina http://127.0.0.1:47470/mcp`
   - Clients that only speak stdio (such as Claude Desktop) need a stdio-to-HTTP bridge, for example
     `npx mcp-remote http://127.0.0.1:47470/mcp`.
5. Ask the agent to play ("You're connected to Library of Ruina. Play the game.").

To check the server without an agent, run `python RuinaMCP/smoke_test.py`. It prints the state.
`--autoplay` plays the current reception badly but completely, which exercises every tool.

Set the `RUINA_MCP_PORT` environment variable to use another port.

## Tools

There are two kinds of tool. **Semantic tools** cover what matters for strategy: battles and library
management (reading librarians and inventory, decks, key pages, book burning, invitations), and the screens
every playthrough passes through (title menu, popups, reception setup, results). They take ids, check the same
rules as the game's UI, and return JSON. **Generic UI tools** are the fallback: `get_screen`
lists what can be clicked, and `click` presses it, so no screen is out of reach even if no semantic tool
covers it.

| Tool | When | What it does |
|---|---|---|
| `get_game_state(changes_only, include, page_text)` | any time | Snapshot (see below). `include` and `page_text` return less of a battle (see below). With `changes_only`, only what changed since the last state returned (see below). |
| `wait_for_input(timeout_seconds, changes_only, include, page_text)` | any time | Blocks until the game waits for the agent and the screen has settled, then returns the snapshot. Waits 45 s at most (the default), inside a client's 60 s request timeout. |
| `get_combat_log(battle, last_n)` | any time | One battle's combat log (see below), with its entry count and the battles still in the log. New entries also come with every snapshot. |
| `get_screen(include_texts)` | any time | Every element a mouse click would reach (id, label, component, object name, rectangle) and the visible text. A label is the element's text, else a name from the game object behind it (a battle unit's name and id, a speed die's unit and index, a timeline icon's receptions, a hover tooltip), else the object's name in words. |
| `click(id)` / `click_at(x, y)` | `ui` | A full simulated mouse click on an element or position. |
| `set_value(id, value)` / `type_text(id, text, submit)` | `ui` | Sets a slider (`get_screen` lists it with `slider`: value, min, max; the Options volume bars are 0-100) or replaces a text field's text (`text_input`), as dragging or typing does. |
| `open_manual` / `get_manual(topic)` / `close_manual` | `ui`, not on the title screen | F1: the game manual. `get_manual` lists the topics the manual shows (the game hides some until they're reached), and with a topic returns that page's text. Each topic carries `tools`, the tools that act on what it explains (for example `send_invitation` for Sending General Invitations). The manual's Quit text takes no clicks in the game; `close_manual` or `escape` close it. When the game shows a page by itself as a tutorial, `get_manual` without a topic returns that page as `showing`. |
| `hover(id)` / `scroll(id, amount)` | `ui` | Mouse hover (for tooltips and details) and wheel. |
| `right_click(id)` / `back` | `ui` | The library's right-click: remove the hovered item, or go back. |
| `escape` | any time | Esc: close the top popup or toggle the options menu. While The Price of Silence's clock runs, Esc (and F1, `open_manual`) costs every librarian a quarter of their max HP, as in the game; the result's `penalty` says so. |
| `advance` | `story`, `battle_over`, an `announcement` | "Click to continue": next dialogue line, close the end-of-battle banner, skip the burning animation or opening movie, or move on a library announcement (floor opened, Realization level up, abnormality pages gained). |
| `continue_tutorial` | a tutorial panel or tutorial manual page (`tutorial` in the state) | A click on the game's first-time tutorial: the panel's next step, or the next manual page. When the battle tutorial waits for an action instead (`tutorial.waiting_for`), it says which and refuses; `play_card` does the walk-through's card steps. |
| `fast_forward_story` | `story` | Turns on the story's fast-forward and waits for the segment to end, then returns all of its lines in one result (as `open_story_log` lists them, from the segment's first line). While a story is still loading it refuses and says to call `wait_for_input` first. Stops early at choices, a popup or tutorial, or after 45 s, inside a client's 60 s request timeout (`stopped` says which; fast-forward pauses, and calling again plays on). Where a line brings a new background or changes a character's appearance, it pauses about a second and keeps a screenshot: the line's `image_id`. |
| `watch_opening` | the opening movie (scene `opening`) | Lets the opening movie play to its end (about 108 s), then returns the lyrics its subtitles showed, each with the video time it appeared at, from the start of the movie. Returns after 45 s at most; call again for the rest. The state's `opening.lyric` is the line shown now. The song itself can't be heard. |
| `get_keypage_appearance(unit_id)` | battle, `assign_cards` only | One unit alone as it is drawn now, as a PNG on a transparent background: its current form and pose, with its own effects and particles (the battle's screen filters aren't applied). Shows a mid-battle change of form, which the state gives as a new `appearance` on the unit; the text with the picture names the same `appearance`. |
| `get_librarian_appearance(floor, slot)` | library screens with a librarian list (a floor's screen, a librarian's screen, key page or combat page screen, reception setup), for the librarians that list shows | One librarian alone as the library draws them, as a PNG on a transparent background: key page outfit, customized look and equipped battle symbols, standing. The same figure the screen's list and Librarian Info show, rendered on its own. |
| `get_image(image_id)` | any (in `tools_now` once an image is kept) | An image another tool kept, by id (`fast_forward_story`'s screenshots). Kept in memory for the game session, the latest 100. |
| `skip_story` | `story` | The story's skip button. |
| `set_story_playback(auto, fast_forward)` | `story` | The story screen's Auto and fast-forward buttons, on or off; `story.auto` and `story.fast_forward` show them. |
| `open_story_log` / `close_story_log` | `story` | The conversation log: the lines so far (speaker, title, text; earlier choices as `choice` lines; a `location_changed` entry where the place changes). A speaker the game hides ('???') carries `speaker_identity`, the SHA-256 of their English name (from the line's voice file, else the script's character name), here and in the state's `story`. Lines also carry `effects`, short notes on what the line shows and plays besides its text (sounds, screen effects, backgrounds, characters entering, leaving, shaking or changing appearance), from the episode's effect file; absent when there are none. A character the episode hides is named `??? (<start of their speaker_identity>)` there, and so are names in sound effects. The story waits while it's open, and `advance`/`skip_story` refuse. |
| `choose_story_option(index)` | `story` with `story.choices` | A choice at a story branch (the Black Silence's ending, also replayable from the Credenza: `play_credenza_story` main 60003 after). The choices take input 2 s after they appear. The game asks to confirm in a popup; `no` goes back to the choices, and after `yes` the state is `busy` while the choice plays out. `advance` and `skip_story` refuse at a branch: the game's own skip stops there too. |
| `choose_menu_option(option)` | the game menu (`escape` opens it) | Resume, Manual, Options, Return to Title (in a battle the game warns in a popup first; a reception's battle is lost) or Quit; the state's `menu` lists them with the game's labels. |
| `get_options` / `set_options(...)` / `close_options` | the Options window | Volumes (master, BGM, SFX, voice, 0-100), Reset Volume Settings, and the dropdowns (language, resolution, display mode, texture quality; a greyed-out one is `locked`, as the language is outside the title screen). `close_options` is the window's Confirm and Exit, its only way out: it applies and saves everything shown. |
| `take_screenshot(max_width)` | any time | A JPEG of the game window. |
| `get_library` | library main screens (floors, a floor's librarians) | What those screens show: the top-left banner (chapter title, library level gauge); the tower of floors and their icons; with a floor selected, its level, level-up quests, abnormality and E.G.O pages, and librarian list. |
| `get_librarian(floor, slot)` | screens with a librarian list (a librarian's screen, key page or combat page screen, reception setup), for the librarians that list shows | Key page stats, resistances, passives (with cost), the deck, and equipped battle symbols. |
| `set_key_page_filters(view, chapter, left_list)` | key page screen | The key page list's views through the screen's controls: the centre list's tab (`all`, `enhanced`, `attributed`), its chapter filter (`0` for all) and the left list (`favorites` or `equipped`). Returns them, the centre list's count and the left list's pages; with no arguments it only reads. `get_inventory(kind=key_pages, listed_only=true)` lists the centre list in the screen's order. |
| `get_inventory(kind, search, listed_only)` | per kind: `combat_pages` in a deck editor, `key_pages` in a key page editor, `books` on the Invitation and book-burning screens | Unequipped combat pages (with `exclusive`, and in a deck editor the copies in the deck, the deck limit and whether an exclusive page fits the key page), all key pages (with who wears them, `bookmarked`, and `attribution`: `received` or `given` passives, as the list's Enhanced Pages and Attributed Key Pages filters pick them; during the Ensemble `blocked_by_floor` for a card covered by a won floor's emblem, which the page tools refuse), or books. `search` ignores case, accents and apostrophe style, unlike the game's own search box. Key pages are those the list shows plus those librarians wear. |
| `set_page_filters(clear, search, costs, chapter, rarity, dice, keywords, abilities, dice_count)` | a deck editor | The page list's filters, set through the screen's own controls (search box, cost buttons, chapter filter, `chapter: 0` for all, the Advanced popup's groups) so the screen shows the result. Returns the filters on, every option by its on-screen name, and the number of pages listed; with no arguments it only reads. Refused while the Advanced popup is open. `get_inventory(kind=combat_pages, listed_only=true)` then lists the pages the screen shows, in its order. |
| `get_combat_page(card_id)` | a deck editor | One page as hovering it shows it: dice, effect text, rarity, copies, deck fit, and the keyword panel (`keywords`: each keyword its text uses, with the game's explanation, as `KeywordListUI` builds it). Pages in the page list or the open librarian's deck. |
| `get_key_page(instance_id)` | key page screen (any key page in its list); other librarian-list screens (listed librarians' key pages) | Full key page details, with the deck stored on the page and, for each passive, `received_from` or `given_to` when attribution moved it. Every key page has its own `instance_id`: the game gives all the librarians' default key pages instance 0, so the server gives those negative ids, -(1 + floor × 10 + slot). |
| `get_receptions` | Invitation screen | The story timeline's receptions and its chapter icons' stories (`chapter_stories`): books needed and owned, and whether cleared. Cleared ones add the episode details (acts, guests per act, reward books). Uncleared ones are `???`, as on screen. Urban Plague, Urban Nightmare and Star of the City receptions have `row`: 1 is the grade's bottom row, the first reached. |
| `play_chapter_story(chapter, part)` | Invitation screen | A chapter story from the timeline's chapter icons (`get_receptions`' `chapter_stories`: each grade's chapter icon and the parts it shows; Canard's part 4 is the first abnormality story). The game returns to the Invitation screen when it ends. |
| `send_invitation(book_ids, dry_run, workshop, workshop_stage)` / `send_invitation(stage_id, dry_run)` | Invitation screen | Sends the invitation (same checks and refusal as the send button). With `book_ids`, the books first go on the invitation left to right as a player puts them there (the slot is clicked, the book picked from the list, the slot flips), then it's sent; a dry run or a refusal shows nothing. `dry_run` returns what the table shows for those books: the reception's name once cleared, else `???`. `workshop=true` is the screen's Workshop toggle (shown only when a mod adds receptions): the books make the Workshop reception they're a recipe for, or the game's own when none. When they make several, the game asks in a list: `dry_run` returns it as `workshop_choices` and `workshop_stage` picks one. The endgame receptions (the Reverberation Ensemble and those after it) take no books: `stage_id` (from `get_receptions`) selects one on the timeline and presses its own button ('Greet Uninvited Guests'), and `answer_popup` yes confirms. |
| `start_endgame_battle` | library floors, after the Ensemble | The tower's endgame battle icon (The Black Silence on Keter's floor, or the final stages; `get_library`'s `battle_ready`): the game asks in a popup, and `answer_popup` yes plays any opening story, then opens reception setup (The Black Silence) or starts the battle (the final stages). |
| `start_ensemble_battle(floor)` | library floors, inside the Reverberation Ensemble | A floor's battle '!' icon (the floors `get_library` lists as `battle_ready`): the game asks in a popup, and `answer_popup` yes opens the reception setup. |
| `start_small_story(floor)` | library floors, before the Reverberation Ensemble | A floor's Small Story icon (the floors `get_library` lists as `story_available`; `get_screen` labels it `<floor> \| Small Story`): the floor's next Small Story plays at once. Seen ones replay from the Credenza. |
| `start_abnormality_battle(floor)` | library floors, outside the Reverberation Ensemble | A floor's level-up icon (the floors `get_library` lists as `level_up_ready`): its next abnormality battle, or its Realization once those are done. The game asks in a popup; `answer_popup` yes starts the battle at once with the floor's librarians (no setup screen). |
| `forfeit_endgame_reception` / `replay_ensemble_floor` | a selected floor's panel, inside an endgame reception | The panel's Forfeit Reception button, and (for a floor whose Ensemble battle is won) its button to fight that battle again. Both ask in a popup first. After a midway stop the Forfeit button goes back in instead: `start_endgame_battle`. |
| `equip_key_page(instance_id)` | key page screen | The equip button, for the librarian whose screen is open. As a player does it: the key page list scrolls to the page if it isn't on screen (a short scroll, then a pause), the page is clicked to show its buttons (then a pause), and Equip is pressed; a page that can't be equipped is refused before any of that. On a page someone else wears it only takes it off them, as the button does; call again to equip. In a new game, the first time, it opens the key page tutorial instead (as clicking the page does); after `continue_tutorial`, call again. |
| `unequip_key_page` | key page or combat page screen | The X on the librarian's key page panel: back to their starter key page. |
| `empty_key_page_deck(instance_id)` / `bookmark_key_page(instance_id, on)` | key page screen | A listed key page's Empty Deck and Bookmark buttons. |
| `open_passive_attribution(instance_id)` / `release_key_page_passives(instance_id)` | key page screen | A listed key page's Attribute Passives and Release Passives buttons. `open_passive_attribution` without `instance_id` presses the librarian screen's passive panel instead (Combat Pages or Key Page tab), for the open librarian's key page. |
| `get_passive_attribution` / `attribution_toggle_book(instance_id)` / `attribution_toggle_passive(donor_instance_id, passive_id)` / `attribution_remove_passive(slot)` / `attribution_close(apply)` | Passive Attribution window | Reads the window (slots, cost budget, donor books, the book list), adds or removes donor books, attributes or takes back passives, and Apply/Cancel (confirmed with `answer_popup`). `attribution_toggle_book` scrolls the window's book list to the book if it isn't on screen (a short scroll, then a pause) before clicking it, then pauses. `attribution_toggle_passive` also takes a book from the list that isn't a donor yet: it scrolls to it, pauses, adds it, pauses, attributes the passive and pauses, after checking everything the game would refuse first. |
| `set_attribution_filters(clear, chapter, key_page_search, passive_search, costs, keywords)` | Passive Attribution window | The book list's filters through the window's controls: the chapter filter and the Advanced popup (key page name and passive searches, passive cost buttons, passive keywords). A book stays listed when any of its passives passes the passive filters. With no arguments it only reads; `get_passive_attribution` lists the books. |
| `add_to_deck` / `remove_from_deck(card_id, count)` / `clear_deck` | combat page screen | Deck editing for the librarian whose screen is open, with the game's limits (deck size, copies per floor, melee/ranged-only, page-exclusive). `add_to_deck` first shows the page in the page list, as a player has to see it to click it, and returns once that has played: if the last `get_inventory` search found the page, it types that search in the list's search bar (a letter at a time) and presses Enter; otherwise it erases a search that hides the page and scrolls to it. It then pauses, and pauses again after each copy. A page already on screen goes in at once. Each copy added or removed floats between the list and the deck, as a player's click shows it. `clear_deck` is the Empty Bookshelf button: it empties the deck at once, with no animation. The search bar keeps what was typed, as `set_page_filters` reports. |
| `get_saved_decks` / `save_deck(slot, name)` / `load_saved_deck(slot)` / `delete_saved_deck(slot)` | combat page screen | The 20 saved deck lists: read them, Save Current Setup, Load and Apply, and delete. Overwrite, load and delete confirm with `answer_popup`. |
| `get_battle_symbols` / `equip_battle_symbol(symbol_id)` / `unequip_battle_symbol(slot)` / `show_battle_symbol(slot, shown)` | Librarian Info tab | The open librarian's battle symbols: what's equipped in each slot (with `shown`) and what they own; the symbol picker's equip and Unequip; a slot's eye toggle, which shows or hides the symbol on the librarian (its effect applies either way). `equip_battle_symbol` plays out as a player's clicks: the slot's picker opens, pages down to the symbol if it isn't in view, the symbol is clicked and the picker closes, with short pauses between. The tools save at once; changes made by clicking are saved by the game when the tab is left. |
| `open_customization` / `get_customization(dialogue_presets)` / `set_customization(...)` / `close_customization(save)` | Librarian Info tab, while its Customize button isn't greyed out; then the Customize Librarian window | Customize Librarian, through the window's own preview: name, title prefix and suffix, hair and face styles (numbered from 1, as the window numbers them), hair, eye and skin colours, height (140-220), outfit (Appearance Projection) or a Workshop mod's outfit (`workshop_outfit`, from `workshop_outfit_options`) with its Option A/B, and the five battle lines (a preset's id or text picks the preset; other text is a custom line). Every argument is checked before any is applied. `set_customization` then plays the changes out as a player's clicks, in the window's order (name and title, battle lines, hair, face, clothes; a section with nothing to change is skipped): text is typed a letter at a time, a name from the game's name list is picked from it, the paged lists step with their arrows, the battle-line and outfit lists scroll, and each colour is picked as hue, then saturation, then value. Nothing is kept until `close_customization(save=true)`, the window's Apply; the game then shows its 'changes have been saved' popup. Patron librarians can change only title, outfit and appearance, as in the game. |
| `get_credenza` / `set_credenza_tab(tab)` / `read_book_story(book_id)` | Credenza | The current tab's contents (patron episodes and Small Stories, the Main Story timeline (with `row` for chapters 4 to 6, as in `get_receptions`), rematch levels, the Books tab's chapters, episodes and key pages), the tab switch, and a key page's story from the Books tab. |
| `start_rematch(floor, level, keter_final)` / `play_credenza_story(kind, ...)` | Credenza | Clicks a rematch level (confirmed with `answer_popup`), or plays a patron episode, Small Story, the story before or after a Main Story reception, or a chapter story (`kind=chapter`, from the Main Story tab's `chapter_stories`). |
| `get_book_rewards(book_id)` | book-burning screen | The reward table the screen shows for an owned book: key pages and combat pages left of each total. |
| `reset_book_rewards(book_id)` | book-burning screen | The Reset Rewards button for that book; the game confirms in a popup (`answer_popup`). |
| `burn_books(books)` | book-burning screen | Presses each book's + to put 1-20 books on the screen's burn list (replacing what was queued there, `library.burn_list`), letting the screen show each for a moment, and presses Burn Books: burns them on the floor selected there and lists the pages obtained. The game plays the burning animation (`advance` skips it), then shows its result screen as `library.burn_result`. A new game's first burn takes one book, and its + opens the burning tutorial: the first call only lists the book; after `continue_tutorial`, call again to burn. |
| `close_burn_result` | book-burning result screen | Its Confirm button, back to the book-burning screen. |
| `choose_title_option(option)` | title screen | Presses Continue, New Game, Settings (the Options window: `get_options`, `set_options`, `close_options`) or Credits. Exit closes the game, and this server with it. The state's `title_menu` lists every button with the game's label; `available: false` marks a greyed-out button (Continue with no save). |
| `answer_popup(button)` | a popup is open | Presses `ok`, `yes` or `no` on the game's alarm/confirmation popup, shown as `popup` (text and buttons) in the state. |
| `select_librarian(slot)` | librarian screens and reception setup | Clicks a librarian in the right-hand list: they become `open_librarian`, and the key page and combat page screens switch to them. |
| `set_reception_view(view)` / `open_reception_editor(tab)` | reception setup | The floor/acts toggle, and the edit panel on the selected librarian's key page or combat pages (or `close`). |
| `choose_reception_floor(floor)` | reception setup | Clicks a floor button. |
| `set_reception_librarians(slots)` | reception setup | Clicks the participation toggles until exactly these librarians take part, within the act's limit. `library.reception.librarians` also lists those who can't take part, as `locked` (padlocked in this act) or `dead`; they're refused. |
| `get_guest(index)` | reception setup | One guest's key page (stats, resistances, passives) and deck, as the guest panel shows; not for `???` guests. |
| `start_reception` | reception setup | The start button. |
| `close_battle_result` | result screen | The button back to the library. The result is in the state as `library.battle_result`. |
| `roll_speed_dice(include, page_text)` | `roll_speed_dice` | Stops the speed dice (Space). Returns the snapshot once card assignment opens. Like a gamepad press, it also hides the quotes beside the portraits after 2 s; a mouse player hides them by passing the cursor over them, which never happens here. |
| `play_card(librarian_id, die, page_handle, target_id, target_die)` | `assign_cards` | Puts a page on a die, aimed at a target die, shown as a player's clicks (about 0.8 s) before returning: hover and click the librarian's die (the arrows aimed at it, then the hand), hover and click the page (it shows at the top, with the dotted preview arrow; the hand's E.G.O toggle is flipped first if needed), move to the target die and hover it (the target's page shows too), then double-click it: the first click places the page, the second selects the die so its arrows stay up until the next play or combat. During the battle tutorial, or if a step can't be shown, the page goes on directly. Works for hand pages, personal E.G.O and floor E.G.O. The result's `clash` says whether the page clashes (the target die's page aims back at this die), as `page.clash` in the state; it's absent for instant pages and where the reception hides the enemies' targets. `redirected_from` (`unit_id`, `unit_die`) is there when the play pulled the target die into the clash: the die it aimed at before. |
| `remove_card(librarian_id, die)` | `assign_cards` | Returns a die's page to the hand, shown as a player's clicks (about 0.45 s): hover and click the die (the librarian's hand opens; skipped if it's already open on that die), right-click it, and the page slides back into the hand. An enemy die the page had pulled into a clash goes back to its own target. |
| `switch_clash_target(enemy_id, die)` | `assign_cards` | Tab on an enemy die that two or more librarian dice aim at and could take the clash of (faster than it): the clash moves to the next of them. Shown as hovering and clicking the die (the switch-target indicator lights up; skipped if it's already selected) and then Tab (about 0.55 s). Returns `target_id`/`target_die`, the librarian die it now clashes with, and `cycle`, the order Tab goes through. Refused when the indicator wouldn't light up. |
| `auto_assign_cards` / `clear_all_cards` | `assign_cards` | The game's own P / Backspace. |
| `start_combat(combat_start_wait_for)` | `assign_cards` | Starts the scene's combat. `combat_start_wait_for` (optional, exactly one of `ShyLookAbno` or `LookOfTheDay`, each a face 0-4) first waits until that Today's Shy Look face is showing, since faces change faster than a client can react: `ShyLookAbno` is the enemy's face (its abnormality battle or Hod's Realization) and always starts combat on it; `LookOfTheDay` is the face on a librarian's Look of the Day abno page, and imitates a person's reflexes: 5% of the time the confirm comes just late, on the page's next face. Refused, with the usage, in a battle without the one named. The result's `face_at_combat_start` says which face combat started on. Quotes said during combat (on a kill, on dying, on an ally's death) fade 3 s after the clash or attack they came in ends, instead of staying up until the next roll. |
| `set_quick_mode(on)` | any battle | The Quick Mode toggle; `battle.quick_mode` shows its state. |
| `choose_emotion_card(index, target_id?)` | `choose_emotion_card` | Picks an abnormality page, after 0.3 s for the panel to finish fading in. Pages that apply to one librarian need `target_id` (chosen 0.6 s after the page), or a later `choose_emotion_target`. |
| `choose_emotion_target(librarian_id)` | `choose_emotion_target` | Chooses the librarian who gets that page, at least 0.6 s after the page was picked. |
| `choose_floor_ego(index)` | `choose_floor_ego` | Picks a floor E.G.O page, after 0.3 s for the panel to finish fading in. |

**Library tools work only where the game shows that information or has that button.** Each edit tool stands
for a button on one screen, and each read tool for what a screen shows; each refuses unless its screen is open.
The read tools are listed in the table above. For the edit tools:
- The deck tools need the librarian's combat page screen, or the reception setup's edit panel on its combat
  page tab.
- `equip_key_page` needs the key page screen, or that panel's key page tab.
- `burn_books` needs the book-burning screen. `send_invitation` needs the Invitation screen.

Like the game, the deck and key page tools act on the librarian whose screen is open, shown as
`library.open_librarian` in the state. `tools_now` offers each library tool only while its screen is open,
and `library.inventory_kinds` lists the `get_inventory` kinds the open screen shows. Edits save the game afterwards, as the screens do when you leave them.

In the read tools, librarians are addressed as `(floor, slot)` (`Malkuth`, slot 0 = the patron librarian),
key pages by `instance_id`, and combat pages and books by `id` (plain numbers in vanilla).

Tool errors come back as MCP tool results with `isError: true` and a message the agent can act on, for
example "not enough light", "cannot target die 2 of unit 7. Valid target units for this page: [6, 7]", or
"awaiting is 'busy'".

### The snapshot

```jsonc
{
  "scene": "battle",                 // battle | library | story | title | video | loading
  "awaiting": "assign_cards",        // what the game is waiting for (see below)
  "story": { "speaker": "...", "speaker_title": "...", "text": "...", "location": "...", "still_typing": false, "auto": false, "fast_forward": false },   // while dialogue is shown; "choices" at a branch
  "popup": { "text": "...", "buttons": ["yes", "no"] },   // while the game's alarm/confirmation popup is up; answer_popup
  "title_menu": [ { "option": "continue", "label": "Continue" }, ... ],   // on the title screen
  "overlay": "menu",   // while a game window (menu, options, manual, credits, conversation_log, passive_attribution, customize_librarian) covers the screen
  "menu": [ { "option": "resume", "label": "Resume Game" }, ... ],   // while the game menu is open
  "library": { "screen": "BattleSetting", "selected_floor": "Malkuth", "screen_hint": "...",   // selected_floor only where a floor is shown
               "reception": { /* on the setup screen: stage name, this act's guests ("???" where the game hides one),
                                 act "1/3", acts (each act's librarian limit, cleared/current/upcoming), floors_allowed, floor buttons, the floor's librarians with selected/locked,
                                 librarians_selected "2/3" */ },
               "battle_result": { /* on the result screen: won, books obtained (or lost), each floor's librarians,
                                     who fell, Battle Symbols gained */ } },
  "hint": "Assign pages with play_card ...",
  "tools_now": ["get_game_state", "take_screenshot", "play_card", ...],
  "battle": {
    "stage_id": "...", "wave": 1, "scene_number": 2, "phase": "ApplyLibrarianCardPhase",
    "map": { "name": "The 8 o’Clock Circus", "id": "InvitationMap_Circus", "kind": "reception" },   // kind: floor | reception | abnormality | ego (brought by an E.G.O page)
    "music": { "name": "Enemy theme 1", "id": "...", "side": "enemies" },   // side: librarians | enemies | scripted (set by the fight itself); null: none playing
    "time_left": -1,                 // seconds left on The Price of Silence's / the Time page's clock while pages are assigned; -1: none
    "floor": { "sephirah": "Malkuth", "emotion_level": 1, "floor_ego_pages": [ ... ] },
    "choice": { ... },               // only while an emotion / E.G.O pick is open
    "librarians": [{
      "id": 3, "name": "...", "appearance": "...",   // the game's name for the form drawn now; get_keypage_appearance shows it
      "hp": 54, "max_hp": 60, "stagger": 40, "max_stagger": 40, "staggered": false,
      "light_available": 3, "light_reserved": 1, "light_max": 4,   // the light pips: lit, dimmed, total
      "emotion_level": 1, "emotion_coins": 2, "emotion_coins_needed": 3,
      "resistances": { "slash": { "hp": "Normal", "stagger": "Weak" }, "penetrate": { ... }, "hit": { ... } },
      "speed_dice": [{ "die": 0, "speed": 5, "broken": false,
                       "aimed_at_by": [{ "unit_id": 7, "unit_die": 0 }],   // enemy dice also have "can_switch_clash"
                       "page": { "handle": 12, "name": "...", "target_id": 7, "target_die": 0, "clash": true, ... } }],
      "status_effects": [{ "name": "Strength", "stack": 1, "desc": "..." }],
      "abnormality_pages": [{ "name": "...", "desc": "...", ... }],   // Today's Shy Look's page adds "face" (0-4)
      "passives": [{ "name": "...", "desc": "..." }],
      "hand": [{ "handle": 15, "id": "...", "name": "...", "cost": 1, "range": "Near",
                 "dice": [{ "type": "slash", "min": 4, "max": 8, "effect": "..." }],
                 "effect": "...", "playable": true, "target_ids": [6, 7] }]
    }],
    "enemies": [ /* same shape, with "hand_count" instead of light and hand */ ]
  },
  "combat_log_since_last_state": [ /* combat log entries not returned before */ ]
}
```

**Only some parts.** More than half of a battle state is rules text that rarely changes. `get_game_state`,
`wait_for_input` and `roll_speed_dice` take `include`, a list of the parts to return (default: all), and
`page_text` (default true); `false` leaves out pages' dice and effect text.

| Part | What it holds |
|---|---|
| `stage` | stage, wave, scene, phase, Quick Mode, map, music, the floor's name and emotion level |
| `units` | `appearance`, HP, stagger, emotion, light, enemies' `hand_count`, resistances |
| `effects` | status effects, passives, abnormality pages, Today's Shy Look's `face` |
| `hand` | librarians' pages and light, enemies' `hand_count`, floor E.G.O pages |
| `dice` | speed dice: speed, page, target, `clash`, `aimed_at_by`, `can_switch_clash` |
| `log` | new combat log entries |

Every state keeps each unit's id, name, slot and `dead`, plus `time_left`, an open `choice` and the end banner.
Without `log`, new entries aren't marked as delivered: the next state that includes the log has them (the
newest 150, about two or three scenes; `get_combat_log` has the rest). Outside battle only `log` makes a difference.

**Only the changes.** `get_game_state`, `wait_for_input` and `roll_speed_dice` remember the last state they returned
for each combination of `include` and `page_text`, and compare only with that one.
With `changes_only: true`, the first two return `scene` and `awaiting` plus `changes`: a JSON Merge Patch (RFC 7396)
against that state. Members that changed are given, `null` marks one that is gone or became null (a merge patch
can't tell them apart), and unchanged ones are left out. Lists whose items carry `id` (units), `handle` (pages) or
`die` (speed dice) are patched item by item, as `{"items": [...]}`: changed items as their key plus the changed
members, new items whole, `{key, "removed": true}` for items that are gone, and `"order"` when the order changed.
`unchanged: true` means nothing changed; `combat_log_since_last_state` is always whole; with nothing to compare
with, the whole state comes back with `full: true`. In a test battle the patches were about a fifth of the full
states (the combat log, already incremental, comes on top).

**Told instead of polling.** The state is also a resource, `ruina://state` (`resources/read` returns what
`get_game_state` does, without touching the `changes_only` baseline). A client that subscribes to it
(`resources/subscribe`) and keeps the `GET /mcp` event stream open gets `notifications/resources/updated` each
time the game settles into a new wait for the agent, at the moment `wait_for_input` would return, with
`_meta.awaiting` and `_meta.scene`. Nothing is sent while the game is busy or stays in the same wait. `initialize`
hands out an `Mcp-Session-Id`, and subscriptions and streams belong to it: a notification goes to one stream of
each subscribed session, and `DELETE /mcp` ends the session. Sessions only scope this. A request with no session
id, or with one from before the game restarted, is served all the same instead of the spec's 404, so clients
that don't re-initialize keep working. The server speaks protocol revisions up to 2025-06-18, where this is how
resource notifications work. Revision 2026-07-28 replaces `resources/subscribe` with `subscriptions/listen`,
which this server doesn't offer yet.

The battle state holds what the unit panel and the arrows show, no more. `clash` follows the arrow UI's rule:
the target die's page aims back at this die. Area pages list their other targets in `also_targets`. `aimed_at_by`
is the same arrows from the other end: every die whose page aims at this one (`area: true` for an area page's
other targets), so an enemy die that aims at a librarian's die without `clash` is an attack nothing answers.
`can_switch_clash` says whether `switch_clash_target` works on an enemy's die. Where the reception hides the
enemies' targets, librarians' dice have no `aimed_at_by` and enemies' dice no `can_switch_clash`. Enemy
resistances come from the same text as the panel's.

The game has no display names for its maps and tracks, so `name` in `map` and `music` is this mod's own label
(`BattleSceneryNames`) and `id` the game's: the prefab's or audio file's name. One without a label, such as a mod's,
has its `id` as its name. `music` is what's playing, which isn't always the track the map lists. Both are read
when the state is asked for (`BattleScenery`), and the combat log doesn't note when they change: compare states, or use
`changes_only`. A map an E.G.O page brings up only during combat is usually gone by the next state.

The **combat log** records what a player sees play out during combat: `clash` and `one_sided` (who used which
page on whom), `mass_attack` (who used which mass page, `kind` summation or individual, and each of its
`targets` with the `defending_page` it meets, null if undefended; the hits follow as `hit` entries),
`clash_dice` (both dice and the winner), `hit` (a die that landed and its value), and
`hp_damage` / `stagger_damage` (amount, source, what's left; `refilled` when a passive refilled an emptied stagger gauge), and `dialogue` (lines shown in the battle: the
box by a unit's profile, with its `speaker`, and lines floating over the field, with no speaker). Every entry says where it happened: `battle` (a
number that counts up from the first battle of the session, one per reception or abnormality battle),
`stage_id` and `stage`, `act` (wave) and `scene`. `get_combat_log` returns one battle at a time and reports
`total_entries` and `truncated`, so a cut-off result is visible. The game keeps no log of its own, so read-only
Harmony hooks collect it (see Design). The log keeps the newest 3000 entries.

`awaiting` is one of the following:

- `busy`: loading, animating, between screens, typing out text, or a story effect that ignores clicks (Xiao's change after act 1). Call `wait_for_input`.
- `roll_speed_dice`, `assign_cards`, `choose_emotion_card`, `choose_emotion_target`, `choose_floor_ego`: battle
  decisions, each with its own tool.
- `story`: dialogue (in the story scene or mid-battle), or the opening movie at launch (scene `opening`).
  `advance` or `skip_story`; story choices are buttons. During the opening, `opening.lyric` is the subtitle shown
  and `watch_opening` returns all of them.
- `battle_over`: an end banner waits for a click; `battle.end_banner` says which (`kind` final or floor) and whether it's a `victory`. `advance` closes it; the result screens are then `ui`. Some wins show no banner (Keter's Realization stages).
- Hand pages carry `markings`: the icons on the page's face (card bufs), such as Keter's Realization's mark on Angela's E.G.O pages not yet used in the run. A mark has its `icon` id, and `desc` when the game gives it text (shown on hover). The game shows no names for marks, so neither does the state.
- Whatever `awaiting` says, a first-time tutorial on screen is in `tutorial` and a library announcement in
  `announcement`; the hint then names the tool that moves it on. While one of those or a popup covers the screen,
  the game takes no other input, and neither does the server: only read-only tools, the raw mouse tools and the
  tool that moves it on (`continue_tutorial`, `close_manual`, `advance`, `answer_popup`) run, and `tools_now`
  lists only those.
  While the banner is still animating, awaiting is `busy`.
- `ui`: any menu or popup. `get_screen` and `click`, plus the library tools on library screens.

## Design

```
 MCP client ──HTTP POST /mcp──► HttpServer (TcpListener thread per connection)
                                    │
                                McpServer (JSON-RPC: initialize, tools/list, tools/call, ping)
                                    │  ◄── Api/ruina-mcp.api.json (instructions, tools, input schemas)
                                    │  SchemaValidator: check arguments, fill in defaults
                                    │  tool handler (bound by name), still on the HTTP thread
                                    ▼
                                MainThread.Poll(step)  ──queue──►  Unity Update / end-of-frame
                                                                     │ step() each frame until it returns
                                                                     ▼
                    StateReader / BattleActions / Library / UiDriver / InputActions (game code)
```

**The server runs inside the game.** The mod opens a loopback HTTP listener at startup, so there is
nothing else to install or launch. The Streamable HTTP transport fits: every POST gets one JSON reply,
and a `GET /mcp` opens a Server-Sent Events stream that carries only notifications (see below). stdio is not an
option for the server: the game's stdin/stdout aren't the client's. The HTTP server sits on a raw
`TcpListener` rather than `HttpListener`, because Mono's `HttpListener` differs between Unity builds,
and MCP needs only Content-Length request/response plus one stream that runs until the connection closes. JSON is a small hand-written reader and writer:
the game ships no general JSON library. `Source/Mcp` has no Unity types, so you can test it outside
the game.

**The API is data, not code.** `Source/Api/ruina-mcp.api.json` holds the server instructions and every
tool's name, description, annotations and `inputSchema`, in the shape MCP's `tools/list` returns, so any
MCP tooling can read it as is. The csproj embeds it in the DLL, so nothing extra ships. Code only binds a
handler to each tool name (`server.Bind("click", args => ...)` in `Game/Tools.cs` and
`Game/GeneralTools.cs`). Before a handler runs, `SchemaValidator` checks the arguments against the schema
and fills in `default` values. Bad arguments come back as tool errors the agent can read ("Argument
'books[1].count' must be at least 1."). Unknown arguments are refused, so a misspelled optional argument
isn't silently ignored. The validator covers the JSON Schema keywords the file uses: `type`, `properties`,
`required`, `additionalProperties`, `items`, `enum`, `minimum`/`maximum`, `minLength`,
`minItems`/`maxItems` and `default`. It is lenient where clients often are: numeric strings count as
numbers, and numbers as strings, since ids are often sent unquoted. At startup the log names any tool
with no handler or handler with no entry, and any schema keyword the validator doesn't check.

To change the interface, edit the JSON. Only a new tool or a new argument needs code. Responses are
built in code and described by each tool's `outputSchema` in the same file. Shared pieces sit in the file's
top-level `$defs` and are referenced as `{"$ref": "#/$defs/name"}`; each served schema carries its own `$defs`
with the pieces it uses. Results come back as `structuredContent` too, and the server checks each one against
its schema: a mismatch (a schema that disagrees with the code) is logged in `Player.log` once. Schemas list the
fields a response can have and leave room for more, so adding a field to a response doesn't break clients.

**All game access is on Unity's main thread.** Nothing in the game is thread-safe. Each tool call queues
a step function that the dispatcher (`MainThread`, a hidden `MonoBehaviour`) calls once per frame until
it returns a result. One call can therefore span many frames: `wait_for_input` waits out combat,
`start_combat` waits out the game's 1.5 s input lock after the dice roll, `play_card`, `remove_card` and `switch_clash_target` show a player's clicks
(`BattleClicks`), and `choose_emotion_card` and `choose_floor_ego` let their panel show before they pick. Tools that stand for
a player's clicks (`play_card`, `remove_card`, `switch_clash_target`, `burn_books`, `add_to_deck`, `remove_from_deck`, `equip_key_page`, `equip_battle_symbol`, `set_customization`, `send_invitation`, the attribution toggles, `attribution_remove_passive`, `release_key_page_passives`) time
their scrolls and pauses in real time, not frames, so they look the same at any frame rate; the timings are
in `UiAnimation`. Screenshots run at end
of frame. The mod sets `Application.runInBackground` so the game keeps ticking while the agent's terminal has
focus.
Reads search the scene through `SceneObjects`, which walks the loaded scenes once per read instead of calling
`FindObjectsOfType` (which visits every loaded asset too), so a state read costs about a millisecond.

**Actions go through the same code the UI uses, with the same checks.** For example, `play_card` checks
what `BattleDiceCardUI.GetClickableState` and `SpeedDiceUI.OnClickSpeedDice` check: light (refunding the
page already on the die), emotion level, the page's own conditions, E.G.O cool-down, `IsTargetableUnit`,
and blocked dice. It then calls `SetCurrentOrder` and `cardSlotDetail.AddCard` like the UI does. So
redirected clashes, card scripts' `OnApplyCard`/`OnReleaseCard` and light bookkeeping behave as in vanilla.
"Start combat" and "stop the dice" call `StageController.CheckInput(true)`, which is what the Space key
does. Emotion picks call the `LevelUpUI` handlers that the buttons call. Library actions follow the
handlers behind their buttons: `burn_books` presses each book's + (`UIBookPanel.AddFeedingBook_Floor`, a moment apart) and calls `UIBookPanel.ButtonDownFeedBook`,
`add_to_deck` brings the page into view in `UIInvenCardListScroll` (its search bar, then its scroll bar) before `AddCardInDeckFromInventory`,
`send_invitation` is the send button's checks plus `ConfirmSendInvitation`, `equip_key_page` is
`UIInvenEquipPageSlot`'s equip sequence. HarmonyX's `AccessTools` reads a few private fields, such as the
input-delay flag and whether dialogue is still typing.

**Harmony patches only listen.** The combat log needs to see each clash, die and damage event, and the game
has no log to read them from (its `BattleLogManager` is an empty stub). So `CombatLog` adds prefixes and
postfixes to `BattleParryingManager.StartParrying` / `GetDecisionResult`,
`BattleOneSidePlayManager.StartOneSidePlay`, `BattleDiceBehavior.GiveDamage` and
`BattleUnitModel.TakeDamage` / `TakeBreakDamage`. They read their arguments and results and never change
them. Each is patched separately: one that fails to patch after a game update is logged and leaves a gap in
the log, and an exception inside a hook is caught and logged, so the battle can't break.

**A state that can't be read reports "wait", not a crash.** Some game objects are half-built for a moment
while scenes and screens change. If reading the state throws, `wait_for_input` keeps waiting, and
`get_game_state` returns the error "call wait_for_input". The exception goes to `Player.log` once per
distinct message, so real bugs stay visible.

**Clicks are real UI events, not faked mouse input.** The game's buttons are `UICustomSelectable`s that react
to `EventTrigger` entries (pointer click, submit), so `click` sends the same event sequence the
`StandaloneInputModule` sends for a mouse click: enter, down, up, click. `get_screen` lists only elements a
click would reach: it raycasts at each candidate and keeps it only if the top hit routes the event to it, so
elements covered by a popup or a transparent overlay aren't offered. Faking `UnityEngine.Input` itself isn't
possible: the mouse-button getters are native calls with no IL to patch, and the key getters are small enough
for Mono to inline. So the inputs the game reads straight from `Input` in `Update` (click-to-continue,
right-click back, Esc) are separate tools (`advance`, `back`, `escape`) that call the handler the `Update`
would call, with the same guards.

**The agent sees what a player sees.** It gets no enemy hands. Stages that hide enemy page details or
targets from the player (`IsHideEnemyDiceAbilityInfo`, `IsVisibleEnemyTarget`) hide them from the agent
too.

**Pages are referenced by handles.** Two copies of a page share an id, and hand order shifts as you play,
so each card object gets a session-unique integer `handle` (a `ConditionalWeakTable`). Units use the
game's own unique `BattleUnitModel.id`.

### Security

The listener binds to `127.0.0.1` only and rejects requests whose `Origin` isn't localhost (DNS-rebinding
guard). There is no authentication, so any program on this PC can drive the game while the mod is
enabled. Disable the mod when you aren't using it.

## Known gaps

Missing tools, incomplete coverage, open design decisions, items on watch, and vanilla behaviour that looks
like a bug: see [KNOWN_GAPS.md](KNOWN_GAPS.md).
