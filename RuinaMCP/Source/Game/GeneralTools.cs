using System;
using System.Collections.Generic;
using System.Globalization;
using RuinaMCP.Mcp;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Handlers for the tools that work outside battles: looking at and clicking the screen, the non-click inputs
    /// (continue, back, Escape), and the library. Names, descriptions and argument schemas are in Api/ruina-mcp.api.json;
    /// arguments arrive checked against them. Battle tools are in Tools.
    /// </summary>
    internal static class GeneralTools
    {
        private const string PenaltyText =
            "The Price of Silence punishes Esc and F1 while its clock runs: every librarian took a quarter of their max HP as damage.";

        public static void Register(McpServer server)
        {
            RegisterScreen(server);
            RegisterInput(server);
            RegisterLibrary(server);
            RegisterFlow(server);
        }

        private static void RegisterFlow(McpServer server)
        {
            server.Bind("choose_title_option", args =>
            {
                string option = Args.Str(args, "option");
                return ToolResult.Json(MainThread.Run(() => Flow.ChooseTitleOption(option)));
            });

            server.Bind("answer_popup", args =>
            {
                string button = Args.Str(args, "button");
                return ToolResult.Json(MainThread.Run(() => Flow.AnswerPopup(button)));
            });

            server.Bind("choose_reception_floor", args =>
            {
                string floor = Args.Str(args, "floor");
                return ToolResult.Json(MainThread.Run(() => Flow.ChooseReceptionFloor(floor)));
            });

            server.Bind("set_reception_librarians", args =>
            {
                var slots = new List<int>();
                foreach (object o in Args.List(args, "slots"))
                {
                    slots.Add(Convert.ToInt32(o, CultureInfo.InvariantCulture));
                }
                return ToolResult.Json(MainThread.Run(() => Flow.SetReceptionLibrarians(slots)));
            });

            server.Bind("choose_menu_option", args =>
            {
                string option = Args.Str(args, "option");
                return ToolResult.Json(MainThread.Run(() => GameWindows.ChooseMenuOption(option)));
            });
            server.Bind("get_options", _ => ToolResult.Json(MainThread.Run(GameWindows.GetOptions)));
            server.Bind("set_options", args => ToolResult.Json(MainThread.Run(() => GameWindows.SetOptions(args))));
            server.Bind("close_options", _ => ToolResult.Json(MainThread.Run(GameWindows.CloseOptions)));
            server.Bind("set_story_playback", args =>
            {
                bool? auto = args.ContainsKey("auto") ? Args.Bool(args, "auto") : (bool?)null;
                bool? fast = args.ContainsKey("fast_forward") ? Args.Bool(args, "fast_forward") : (bool?)null;
                return ToolResult.Json(MainThread.Run(() => GameWindows.SetStoryPlayback(auto, fast)));
            });
            server.Bind("fast_forward_story", _ => ToolResult.Json(MainThread.Poll(StoryTranscript.FastForwardSteps(), 300, true)));
            server.Bind("watch_opening", _ => ToolResult.Json(MainThread.Poll(OpeningMovie.WatchSteps(), 300)));
            server.Bind("get_image", args =>
            {
                string id = Args.Str(args, "image_id");
                byte[] jpeg = ImageStore.Get(id);
                if (jpeg == null)
                {
                    throw new ToolException("No image " + id + ". Images last for this game session (the latest 100).");
                }
                return ToolResult.Text("image " + id).AddImage(jpeg, "image/jpeg");
            });
            server.Bind("open_story_log", _ => ToolResult.Json(MainThread.Run(GameWindows.OpenStoryLog)));
            server.Bind("close_story_log", _ => ToolResult.Json(MainThread.Run(GameWindows.CloseStoryLog)));
            server.Bind("choose_story_option", args =>
            {
                int index = Args.Int(args, "index");
                return ToolResult.Json(MainThread.Run(() => GameWindows.ChooseStoryOption(index)));
            });

            server.Bind("start_reception", _ => ToolResult.Json(MainThread.Run(Flow.StartReception)));
            server.Bind("close_battle_result", _ => ToolResult.Json(MainThread.Run(Flow.CloseBattleResult)));
        }

        private static void RegisterScreen(McpServer server)
        {
            server.Bind("get_screen", args =>
            {
                bool texts = Args.Bool(args, "include_texts");
                return ToolResult.Json(MainThread.Run(() =>
                {
                    using (SceneObjects.Read())
                    {
                        return UiDriver.DescribeScreen(texts);
                    }
                }));
            });

            server.Bind("take_screenshot", args =>
            {
                int width = Args.Int(args, "max_width");
                byte[] jpeg = MainThread.Poll(() => new Step<byte[]>(Screenshot.CaptureJpeg(width)), 10, true);
                return ToolResult.Text("screenshot").AddImage(jpeg, "image/jpeg");
            });

            server.Bind("get_keypage_appearance", args =>
            {
                int id = Args.Int(args, "unit_id");
                (string name, string form, byte[] png) = MainThread.Run(() => UnitAppearance.Capture(id));
                return ToolResult.Text(name + " (unit " + id + ", appearance " + form + ") as drawn now").AddImage(png, "image/png");
            });

            server.Bind("get_librarian_appearance", args =>
            {
                string floor = Args.Str(args, "floor");
                int slot = Args.Int(args, "slot");
                (string name, byte[] png) = MainThread.Run(() => UnitAppearance.CaptureLibrarian(floor, slot));
                return ToolResult.Text(name + " (" + floor + " slot " + slot + ") as the library draws them").AddImage(png, "image/png");
            });

            server.Bind("click", args =>
            {
                int id = Args.Int(args, "id");
                return ToolResult.Json(MainThread.Run(() => UiDriver.ClickElement(id)));
            });

            server.Bind("click_at", args =>
            {
                int x = Args.Int(args, "x");
                int y = Args.Int(args, "y");
                return ToolResult.Json(MainThread.Run(() => UiDriver.ClickAt(x, y)));
            });

            server.Bind("hover", args =>
            {
                int id = Args.Int(args, "id");
                MainThread.Run(() =>
                {
                    UiDriver.Hover(id);
                    return true;
                });
                return ToolResult.Json(new JsonObject { { "ok", true } });
            });

            server.Bind("select_librarian", args =>
            {
                int slot = Args.Int(args, "slot");
                return ToolResult.Json(MainThread.Run(() => ReceptionSetup.SelectLibrarian(slot)));
            });

            server.Bind("set_reception_view", args =>
            {
                string view = Args.Str(args, "view");
                return ToolResult.Json(MainThread.Run(() => ReceptionSetup.SetView(view == "acts")));
            });

            server.Bind("open_reception_editor", args =>
            {
                string tab = Args.Str(args, "tab");
                return ToolResult.Json(MainThread.Run(() => ReceptionSetup.OpenEditor(tab)));
            });

            server.Bind("open_manual", _ => ToolResult.Json(MainThread.Run(() =>
            {
                // F1 opens the manual; The Price of Silence punishes the key while its clock runs.
                bool penalty = TimedMechanics.ApplyKeyPenalty();
                JsonObject result = Manual.Open();
                if (penalty)
                {
                    result["penalty"] = PenaltyText;
                }
                return result;
            })));

            server.Bind("close_manual", _ => ToolResult.Json(MainThread.Run(Manual.Close)));

            server.Bind("get_manual", args =>
            {
                string topic = Args.OptionalStr(args, "topic");
                return ToolResult.Json(MainThread.Run(() => Manual.Read(topic)));
            });

            server.Bind("set_value", args =>
            {
                int id = Args.Int(args, "id");
                double value = Args.Number(args, "value");
                return ToolResult.Json(MainThread.Run(() => UiDriver.SetValue(id, value)));
            });

            server.Bind("type_text", args =>
            {
                int id = Args.Int(args, "id");
                string text = Args.OptionalStr(args, "text") ?? "";
                bool submit = args["submit"] != null && Args.Bool(args, "submit");
                return ToolResult.Json(MainThread.Run(() => UiDriver.TypeText(id, text, submit)));
            });

            server.Bind("scroll", args =>
            {
                int id = Args.Int(args, "id");
                float amount = (float)Args.Number(args, "amount");
                MainThread.Run(() =>
                {
                    UiDriver.Scroll(id, amount);
                    return true;
                });
                return ToolResult.Json(new JsonObject { { "ok", true } });
            });
        }

        private static void RegisterInput(McpServer server)
        {
            server.Bind("continue_tutorial", _ => ToolResult.Json(MainThread.Run(Tutorials.Continue)));
            server.Bind("advance", _ => ToolResult.Json(new JsonObject { { "result", MainThread.Run(InputActions.Advance) } }));
            server.Bind("skip_story", _ => ToolResult.Json(new JsonObject { { "result", MainThread.Run(InputActions.SkipStory) } }));
            server.Bind("back", _ => ToolResult.Json(new JsonObject { { "result", MainThread.Run(InputActions.Back) } }));
            server.Bind("escape", _ => ToolResult.Json(MainThread.Run(() =>
            {
                bool penalty = TimedMechanics.ApplyKeyPenalty();
                var result = new JsonObject { { "result", InputActions.Escape() } };
                if (penalty)
                {
                    result["penalty"] = PenaltyText;
                }
                return result;
            })));

            server.Bind("right_click", args =>
            {
                int id = Args.Int(args, "id");
                return ToolResult.Json(new JsonObject { { "result", MainThread.Run(() => InputActions.RightClick(id)) } });
            });
        }

        private static void RegisterLibrary(McpServer server)
        {
            server.Bind("get_library", _ => ToolResult.Json(MainThread.Run(Library.Overview)));
            server.Bind("get_combat_page", args =>
            {
                string id = Args.Str(args, "card_id");
                return ToolResult.Json(MainThread.Run(() => Library.CombatPage(id)));
            });
            server.Bind("close_burn_result", _ => ToolResult.Json(MainThread.Run(Library.CloseBurnResult)));
            server.Bind("get_receptions", _ => ToolResult.Json(MainThread.Run(Library.Receptions)));
            server.Bind("clear_deck", _ => ToolResult.Json(MainThread.Run(Library.ClearDeck)));

            server.Bind("get_librarian", args =>
            {
                string floor = Args.Str(args, "floor");
                int slot = Args.Int(args, "slot");
                return ToolResult.Json(MainThread.Run(() => Library.Librarian(floor, slot)));
            });

            server.Bind("get_inventory", args =>
            {
                string kind = Args.Str(args, "kind");
                string search = Args.OptionalStr(args, "search");
                bool listedOnly = Args.Bool(args, "listed_only");
                return ToolResult.Json(MainThread.Run(() => Library.Inventory(kind, search, listedOnly)));
            });

            server.Bind("set_page_filters", args => ToolResult.Json(MainThread.Run(() => PageFilters.Set(args))));

            server.Bind("set_key_page_filters", args => ToolResult.Json(MainThread.Run(() => KeyPageFilters.Set(args))));

            server.Bind("get_key_page", args =>
            {
                int id = Args.Int(args, "instance_id");
                return ToolResult.Json(MainThread.Run(() => Library.KeyPage(id)));
            });

            server.Bind("send_invitation", args =>
            {
                string stageId = Args.OptionalStr(args, "stage_id");
                bool hasBooks = args["book_ids"] != null;
                if ((stageId != null) == hasBooks)
                {
                    throw new ToolException("Give either book_ids or, for an endgame reception, stage_id.");
                }
                if (stageId != null)
                {
                    bool dryEndgame = Args.Bool(args, "dry_run");
                    return ToolResult.Json(MainThread.Run(() => Library.SendEndgameInvitation(stageId, dryEndgame)));
                }
                var ids = new List<LorId>();
                foreach (object o in Args.List(args, "book_ids"))
                {
                    ids.Add(Library.ParseId(Convert.ToString(o, CultureInfo.InvariantCulture)));
                }
                bool dry = Args.Bool(args, "dry_run");
                bool workshop = Args.Bool(args, "workshop");
                string workshopStage = Args.OptionalStr(args, "workshop_stage");
                if (workshopStage != null && !workshop)
                {
                    throw new ToolException("workshop_stage picks from the Workshop list; give it with workshop=true.");
                }
                return ToolResult.Json(MainThread.Poll(Library.SendInvitationSteps(ids, dry, workshop, workshopStage), 30));
            });

            server.Bind("start_ensemble_battle", args =>
            {
                string floor = Args.Str(args, "floor");
                return ToolResult.Json(MainThread.Run(() => Library.StartEnsembleBattle(floor)));
            });

            server.Bind("start_endgame_battle", _ => ToolResult.Json(MainThread.Run(Library.StartEndgameBattle)));

            server.Bind("start_abnormality_battle", args =>
            {
                string floor = Args.Str(args, "floor");
                return ToolResult.Json(MainThread.Run(() => Library.StartAbnormalityBattle(floor)));
            });

            server.Bind("start_small_story", args =>
            {
                string floor = Args.Str(args, "floor");
                return ToolResult.Json(MainThread.Run(() => Library.StartSmallStory(floor)));
            });

            server.Bind("forfeit_endgame_reception", _ => ToolResult.Json(MainThread.Run(Library.ForfeitEndgameReception)));

            server.Bind("replay_ensemble_floor", _ => ToolResult.Json(MainThread.Run(Library.ReplayEnsembleFloor)));

            server.Bind("equip_key_page", args =>
            {
                int id = Args.Int(args, "instance_id");
                return ToolResult.Json(MainThread.Poll(Library.EquipKeyPageSteps(id), 30));
            });

            server.Bind("unequip_key_page", _ => ToolResult.Json(MainThread.Run(Library.UnequipKeyPage)));

            server.Bind("empty_key_page_deck", args =>
            {
                int id = Args.Int(args, "instance_id");
                return ToolResult.Json(MainThread.Run(() => Library.EmptyKeyPageDeck(id)));
            });

            server.Bind("bookmark_key_page", args =>
            {
                int id = Args.Int(args, "instance_id");
                bool on = Args.Bool(args, "on");
                return ToolResult.Json(MainThread.Run(() => Library.BookmarkKeyPage(id, on)));
            });

            server.Bind("get_battle_symbols", _ => ToolResult.Json(MainThread.Run(BattleSymbols.List)));

            server.Bind("equip_battle_symbol", args =>
            {
                int id = Args.Int(args, "symbol_id");
                return ToolResult.Json(MainThread.Poll(BattleSymbols.EquipSteps(id), 30));
            });

            server.Bind("show_battle_symbol", args =>
            {
                string slot = Args.Str(args, "slot");
                bool shown = Args.Bool(args, "shown");
                return ToolResult.Json(MainThread.Run(() => BattleSymbols.Show(slot, shown)));
            });

            server.Bind("open_customization", _ => ToolResult.Json(MainThread.Run(Customization.Open)));

            server.Bind("get_customization", args =>
            {
                bool presets = Args.Bool(args, "dialogue_presets");
                return ToolResult.Json(MainThread.Run(() => Customization.Read(presets)));
            });

            server.Bind("set_customization", args => ToolResult.Json(MainThread.Poll(Customization.SetSteps(args), 180)));

            server.Bind("close_customization", args =>
            {
                bool save = Args.Bool(args, "save");
                return ToolResult.Json(MainThread.Run(() => Customization.Close(save)));
            });

            server.Bind("unequip_battle_symbol", args =>
            {
                string slot = Args.Str(args, "slot");
                return ToolResult.Json(MainThread.Run(() => BattleSymbols.Unequip(slot)));
            });

            server.Bind("get_credenza", _ => ToolResult.Json(MainThread.Run(Credenza.Read)));

            server.Bind("set_credenza_tab", args =>
            {
                string tab = Args.Str(args, "tab");
                return ToolResult.Json(MainThread.Run(() => Credenza.SetTab(tab)));
            });

            server.Bind("read_book_story", args =>
            {
                string id = Args.Str(args, "book_id");
                return ToolResult.Json(MainThread.Run(() => Credenza.BookStory(id)));
            });

            server.Bind("start_rematch", args =>
            {
                string floor = Args.Str(args, "floor");
                int level = Args.Int(args, "level");
                bool keterFinal = args["keter_final"] != null && Args.Bool(args, "keter_final");
                return ToolResult.Json(MainThread.Run(() => Credenza.StartRematch(floor, level, keterFinal)));
            });

            server.Bind("play_credenza_story", args =>
            {
                string kind = Args.Str(args, "kind");
                if (kind == "patron")
                {
                    string floor = Args.OptionalStr(args, "floor") ?? throw new ToolException("kind=patron needs floor and episode.");
                    int episode = Args.OptionalInt(args, "episode") ?? throw new ToolException("kind=patron needs floor and episode.");
                    return ToolResult.Json(MainThread.Run(() => Credenza.PlayPatronStory(floor, episode)));
                }
                if (kind == "small")
                {
                    int number = Args.OptionalInt(args, "number") ?? throw new ToolException("kind=small needs number.");
                    return ToolResult.Json(MainThread.Run(() => Credenza.PlaySmallStory(number)));
                }
                if (kind == "chapter")
                {
                    int chapter = Args.OptionalInt(args, "chapter") ?? throw new ToolException("kind=chapter needs chapter and number.");
                    int chapterPart = Args.OptionalInt(args, "number") ?? throw new ToolException("kind=chapter needs chapter and number.");
                    return ToolResult.Json(MainThread.Run(() => Credenza.PlayChapterStory(chapter, chapterPart)));
                }
                string stage = Args.OptionalStr(args, "stage_id") ?? throw new ToolException("kind=main needs stage_id and part.");
                string part = Args.OptionalStr(args, "part") ?? throw new ToolException("kind=main needs stage_id and part.");
                return ToolResult.Json(MainThread.Run(() => Credenza.PlayMainStory(stage, part == "after")));
            });

            server.Bind("play_chapter_story", args =>
            {
                int chapter = Args.Int(args, "chapter");
                int part = Args.Int(args, "part");
                return ToolResult.Json(MainThread.Run(() => Library.PlayChapterStory(chapter, part)));
            });

            server.Bind("open_passive_attribution", args =>
            {
                int? id = Args.OptionalInt(args, "instance_id");
                return ToolResult.Json(MainThread.Run(() => id.HasValue ? PassiveAttribution.Open(id.Value) : PassiveAttribution.OpenForOpenLibrarian()));
            });

            server.Bind("release_key_page_passives", args =>
            {
                int id = Args.Int(args, "instance_id");
                return ToolResult.Json(MainThread.Poll(PassiveAttribution.ReleaseAllSteps(id), 30));
            });

            server.Bind("get_passive_attribution", _ => ToolResult.Json(MainThread.Run(PassiveAttribution.Read)));

            server.Bind("attribution_toggle_book", args =>
            {
                int id = Args.Int(args, "instance_id");
                return ToolResult.Json(MainThread.Poll(PassiveAttribution.ToggleBookSteps(id), 30));
            });

            server.Bind("attribution_toggle_passive", args =>
            {
                int id = Args.Int(args, "donor_instance_id");
                string passive = Args.Str(args, "passive_id");
                return ToolResult.Json(MainThread.Poll(PassiveAttribution.TogglePassiveSteps(id, passive), 30));
            });

            server.Bind("attribution_remove_passive", args =>
            {
                int slot = Args.Int(args, "slot");
                return ToolResult.Json(MainThread.Poll(PassiveAttribution.RemovePassiveSteps(slot), 30));
            });

            server.Bind("set_attribution_filters", args => ToolResult.Json(MainThread.Run(() => AttributionFilters.Set(args))));

            server.Bind("attribution_close", args =>
            {
                bool apply = Args.Bool(args, "apply");
                return ToolResult.Json(MainThread.Run(() => PassiveAttribution.Close(apply)));
            });

            server.Bind("get_saved_decks", _ => ToolResult.Json(MainThread.Run(SavedDecks.List)));

            server.Bind("save_deck", args =>
            {
                int slot = Args.Int(args, "slot");
                string name = Args.OptionalStr(args, "name");
                return ToolResult.Json(MainThread.Run(() => SavedDecks.Save(slot, name)));
            });

            server.Bind("load_saved_deck", args =>
            {
                int slot = Args.Int(args, "slot");
                return ToolResult.Json(MainThread.Run(() => SavedDecks.Load(slot)));
            });

            server.Bind("delete_saved_deck", args =>
            {
                int slot = Args.Int(args, "slot");
                return ToolResult.Json(MainThread.Run(() => SavedDecks.Delete(slot)));
            });

            server.Bind("add_to_deck", args =>
            {
                string card = Args.Str(args, "card_id");
                int count = Args.Int(args, "count");
                // A long search typed a letter a frame, a scroll and a pause per copy: well under the timeout.
                return ToolResult.Json(MainThread.Poll(Library.AddToDeckSteps(card, count), 30));
            });

            server.Bind("remove_from_deck", args =>
            {
                string card = Args.Str(args, "card_id");
                int count = Args.Int(args, "count");
                return ToolResult.Json(MainThread.Poll(Library.RemoveFromDeckSteps(card, count), 30));
            });

            server.Bind("get_book_rewards", args =>
            {
                LorId book = Library.ParseId(Args.Str(args, "book_id"));
                return ToolResult.Json(MainThread.Run(() => Library.BookRewards(book)));
            });

            server.Bind("reset_book_rewards", args =>
            {
                LorId book = Library.ParseId(Args.Str(args, "book_id"));
                return ToolResult.Json(MainThread.Run(() => Library.ResetBookRewards(book)));
            });

            server.Bind("get_guest", args =>
            {
                int index = Args.Int(args, "index");
                return ToolResult.Json(MainThread.Run(() => Library.Guest(index)));
            });

            server.Bind("burn_books", args =>
            {
                var books = new List<(LorId, int)>();
                foreach (object o in Args.List(args, "books"))
                {
                    var book = (JsonObject)o;
                    books.Add((Library.ParseId(Args.Str(book, "id")), Args.Int(book, "count")));
                }
                // One + press every few frames, so the burn list fills up on screen as when a player does it.
                return ToolResult.Json(MainThread.Poll(Library.BurnBooksSteps(books), 60));
            });
        }
    }
}
