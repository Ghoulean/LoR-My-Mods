using System;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Handlers for the battle and game-state tools. Names, descriptions, argument schemas and the server instructions
    /// are in Api/ruina-mcp.api.json; arguments arrive checked against them. Each handler runs on an HTTP thread and
    /// does its game work through MainThread.
    /// </summary>
    internal static class Tools
    {
        public static void Register(McpServer server)
        {
            GeneralTools.Register(server);

            server.Bind("get_game_state", args => ToolResult.Json(StateChanges.Deliver(MainThread.Run(StateReader.Snapshot), Args.Bool(args, "changes_only"))));
            server.Bind("wait_for_input", args => WaitForInput(Args.Number(args, "timeout_seconds"), Args.Bool(args, "changes_only")));

            server.Bind("get_combat_log", args =>
            {
                int? battle = Args.OptionalInt(args, "battle");
                int n = Args.Int(args, "last_n");
                return ToolResult.Json(MainThread.Run(() => CombatLog.ForBattle(battle, n)));
            });

            server.Bind("roll_speed_dice", _ => RollSpeedDice());

            server.Bind("play_card", args => ToolResult.Json(MainThread.Poll(BattleActions.PlayCardSteps(
                Args.Int(args, "librarian_id"), Args.Int(args, "die"), Args.Int(args, "page_handle"),
                Args.Int(args, "target_id"), Args.Int(args, "target_die")), 10)));

            server.Bind("remove_card", args => ToolResult.Json(MainThread.Run(() => BattleActions.RemoveCard(
                Args.Int(args, "librarian_id"), Args.Int(args, "die")))));

            server.Bind("auto_assign_cards", _ => ToolResult.Json(MainThread.Run(BattleActions.AutoAssign)));
            server.Bind("clear_all_cards", _ => ToolResult.Json(MainThread.Run(BattleActions.ClearAll)));
            server.Bind("start_combat", args => StartCombat(FaceWait.Parse(args)));
            server.Bind("set_quick_mode", args =>
            {
                bool on = Args.Bool(args, "on");
                return ToolResult.Json(MainThread.Run(() => BattleActions.SetQuickMode(on)));
            });
            server.Bind("choose_emotion_card", args => ChooseEmotionCard(Args.Int(args, "index"), Args.OptionalInt(args, "target_id")));

            server.Bind("choose_emotion_target", args =>
            {
                int id = Args.Int(args, "librarian_id");
                MainThread.Run(() =>
                {
                    BattleActions.ChooseEmotionTarget(id);
                    return true;
                });
                return ToolResult.Json(new JsonObject { { "ok", true }, { "next", "call wait_for_input" } });
            });

            server.Bind("choose_floor_ego", args =>
            {
                int index = Args.Int(args, "index");
                MainThread.Run(() =>
                {
                    BattleActions.ChooseFloorEgo(index);
                    return true;
                });
                return ToolResult.Json(new JsonObject { { "ok", true }, { "next", "call wait_for_input" } });
            });
        }

        /// <summary>How long the game must stay in one wait before it counts as settled (screens open in steps).</summary>
        internal const float SteadySeconds = 0.4f;

        /// <summary>What must stay the same for SteadySeconds: the scene, what the game waits for, and the UI phase.</summary>
        internal static string SettleKey(string awaiting)
        {
            return GameAccess.SceneName() + "|" + awaiting + "|" + (UI.UIController.Instance != null ? UI.UIController.Instance.CurrentUIPhase.ToString() : "");
        }

        private static ToolResult WaitForInput(double timeoutSeconds, bool changesOnly)
        {
            float start = -1;
            float steadySince = -1;
            float lastCheck = -1;
            string lastKey = null;
            JsonObject state = MainThread.Poll(() =>
            {
                float now = Time.realtimeSinceStartup;
                if (start < 0)
                {
                    start = now;
                }
                bool timedOut = now - start > timeoutSeconds;
                // Reading the state costs main-thread time; checking every frame stuttered animations and dialogue.
                if (!timedOut && lastCheck >= 0 && now - lastCheck < CheckInterval)
                {
                    return Step<JsonObject>.Wait;
                }
                lastCheck = now;
                using (SceneObjects.Read())
                {
                    return WaitStep(now, timedOut, ref steadySince, ref lastKey);
                }
            }, timeoutSeconds + 10);
            return ToolResult.Json(StateChanges.Deliver(state, changesOnly));
        }

        /// <summary>How often wait_for_input and the state watcher look at the game, in seconds.</summary>
        public const float CheckInterval = 0.1f;

        /// <summary>One look at the game for wait_for_input: the state once it has settled, or Wait.</summary>
        private static Step<JsonObject> WaitStep(float now, bool timedOut, ref float steadySince, ref string lastKey)
        {
            string awaiting = StateReader.CurrentAwaiting(out _);
            if (!timedOut)
            {
                if (awaiting == "busy")
                {
                    lastKey = null;
                    return Step<JsonObject>.Wait;
                }
                // Screens open in several steps; only report once the state has stopped changing.
                string key = SettleKey(awaiting);
                if (key != lastKey)
                {
                    lastKey = key;
                    steadySince = now;
                    return Step<JsonObject>.Wait;
                }
                if (now - steadySince < SteadySeconds)
                {
                    return Step<JsonObject>.Wait;
                }
            }
            JsonObject s = StateReader.TrySnapshot();
            if (s == null)
            {
                if (!timedOut)
                {
                    // Half-built mid-transition: same as busy.
                    lastKey = null;
                    return Step<JsonObject>.Wait;
                }
                s = StateReader.Snapshot();
            }
            if (timedOut)
            {
                s["timed_out"] = true;
            }
            return new Step<JsonObject>(s);
        }

        private static ToolResult RollSpeedDice()
        {
            MainThread.Run(() =>
            {
                BattleActions.Require(Awaiting.RollSpeedDice);
                return true;
            });
            bool quotesHidden = false;
            JsonObject state = MainThread.Poll(() =>
            {
                Awaiting a = GameAccess.GetAwaiting();
                if (a == Awaiting.RollSpeedDice)
                {
                    BattleActions.PressConfirm();
                    return Step<JsonObject>.Wait;
                }
                if (!quotesHidden)
                {
                    // Quotes beside the portraits have no timer: a mouse player hides them by passing the cursor over
                    // them (BattleCharacterProfileUI.OnExitDlgArea), which never happens here. Stopping the dice with a
                    // gamepad hides them all after 2s (StageController.CheckInput); do the same.
                    quotesHidden = true;
                    BattleManagerUI ui = SceneObjects.Singleton<BattleManagerUI>();
                    if (ui != null && ui.ui_unitListInfoSummary != null)
                    {
                        ui.ui_unitListInfoSummary.HideAllDialogueWithDelay();
                    }
                }
                // Dice settle through SortUnitPhase and ApplyEnemyCardPhase before card assignment opens.
                JsonObject s = a == Awaiting.Busy ? null : StateReader.TrySnapshot();
                return s == null ? Step<JsonObject>.Wait : new Step<JsonObject>(s);
            }, 20);
            // A whole state, which also becomes the baseline for the next changes_only state.
            return ToolResult.Json(StateChanges.Deliver(state, false));
        }

        /// <summary>How long start_combat waits for a combat_start_wait_for face before giving up.</summary>
        private const float FaceWaitSeconds = 20f;

        private static ToolResult StartCombat(FaceWait faceWait)
        {
            MainThread.Run(() =>
            {
                BattleActions.Require(Awaiting.AssignCards);
                string tutorial = Tutorials.BlocksCombatStart();
                if (tutorial != null)
                {
                    throw new ToolException(tutorial);
                }
                faceWait?.Check();
                return true;
            });
            bool pressed = false;
            float faceWaitStart = -1;
            MainThread.Poll(() =>
            {
                if (GameAccess.Stage.Phase != StageController.StagePhase.ApplyLibrarianCardPhase)
                {
                    return new Step<bool>(true);
                }
                if (GameAccess.GetAwaiting() != Awaiting.AssignCards)
                {
                    throw new ToolException("Combat could not start: awaiting changed to '"
                        + StateReader.AwaitingName(GameAccess.GetAwaiting()) + "'.");
                }
                // The game ignores the start key for 1.5s after the dice roll and while the camera returns.
                if (!BattleActions.CanStartCombatThisFrame())
                {
                    return Step<bool>.Wait;
                }
                if (faceWait != null)
                {
                    float now = Time.realtimeSinceStartup;
                    if (faceWaitStart < 0)
                    {
                        faceWaitStart = now;
                    }
                    if (!faceWait.Ready())
                    {
                        if (now - faceWaitStart > FaceWaitSeconds)
                        {
                            throw new ToolException("Face " + faceWait.Face + " didn't come up within " + FaceWaitSeconds
                                + " s; combat wasn't started.");
                        }
                        return Step<bool>.Wait;
                    }
                }
                BattleActions.PressConfirm();
                pressed = GameAccess.Stage.Phase != StageController.StagePhase.ApplyLibrarianCardPhase;
                return Step<bool>.Wait;
            }, faceWait != null ? FaceWaitSeconds + 15 : 15);
            var result = new JsonObject { { "ok", true }, { "next", "call wait_for_input" } };
            if (faceWait == null)
            {
                return ToolResult.Json(result);
            }
            if (!pressed)
            {
                // A clock (The Price of Silence, the Time page) ran out and the game started combat by itself.
                result["note"] = "Combat started by itself (a clock ran out) before face " + faceWait.Face + " came up.";
            }
            // The Realization's face can still change until the battle really starts; wait for that to read it.
            int face = MainThread.Poll(() =>
            {
                int? f = faceWait.FinalFace();
                return f.HasValue ? new Step<int>(f.Value) : Step<int>.Wait;
            }, 10);
            if (face >= 0)
            {
                result["face_at_combat_start"] = face;
                if (pressed)
                {
                    faceWait.LogIfMissed(face);
                }
            }
            return ToolResult.Json(result);
        }

        private static ToolResult ChooseEmotionCard(int index, int? targetId)
        {
            EmotionCardXmlInfo card = MainThread.Run(() =>
            {
                if (targetId.HasValue)
                {
                    BattleUnitModel t = GameAccess.FindUnit(targetId.Value);
                    if (t == null || t.faction != Faction.Player || t.IsDead())
                    {
                        throw new ToolException("No living librarian with id " + targetId.Value + ".");
                    }
                }
                return BattleActions.ChooseEmotionCard(index);
            });
            var result = new JsonObject { { "ok", true }, { "picked", StateReader.EmotionCardJson(card)["name"] } };
            if (card.TargetType != EmotionTargetType.SelectOne)
            {
                result["next"] = "call wait_for_input";
                return ToolResult.Json(result);
            }
            if (!targetId.HasValue)
            {
                result["next"] = "this page applies to one librarian: call wait_for_input, then choose_emotion_target";
                return ToolResult.Json(result);
            }
            // The librarian selectors open 0.1s after the pick (LevelUpUI.OnSelectRoutine); wait for them.
            MainThread.Poll(() =>
            {
                if (GameAccess.GetAwaiting() != Awaiting.EmotionTarget)
                {
                    return Step<bool>.Wait;
                }
                BattleActions.ChooseEmotionTarget(targetId.Value);
                return new Step<bool>(true);
            }, 10);
            result["target_id"] = targetId.Value;
            result["next"] = "call wait_for_input";
            return ToolResult.Json(result);
        }
    }
}
