using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using LOR_DiceSystem;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// A record of what happened during combat: which pages clashed or attacked one-sided, each clash's dice and
    /// winner, each die that hit, and the HP and stagger damage dealt. A player watches this play out on screen;
    /// the agent can't, and the state snapshots before and after a scene only show the totals.
    ///
    /// The game has no usable log of its own (BattleLogManager is an empty stub), so this listens with Harmony
    /// postfixes/prefixes that only read: they never change arguments, results or game state. Each hook is
    /// patched separately, and a hook that fails to patch (a game update renamed something) or throws is logged
    /// and skipped, so the worst case is a log with gaps. Patches run on the main thread, as do all readers.
    /// </summary>
    internal static class CombatLog
    {
        private const int Capacity = 3000;

        private static readonly List<JsonObject> Entries = new List<JsonObject>();
        private static int _nextSeq = 1;
        private static int _deliveredSeq;
        private static int _battle;
        private static StageModel _battleStage;

        public static void Install(Harmony harmony, Action<string> log)
        {
            Patch(harmony, log, typeof(BattleParryingManager), "StartParrying", nameof(OnStartParrying), true);
            Patch(harmony, log, typeof(BattleOneSidePlayManager), "StartOneSidePlay", nameof(OnStartOneSide), true);
            // Mass attacks run through their own manager, not clashes or one-sided plays; without this their hits
            // appear with no page that caused them. A postfix, because StartFarAreaPlay builds the victim list.
            Patch(harmony, log, typeof(BattleFarAreaPlayManager), "StartFarAreaPlay", nameof(OnStartMassAttack), false);
            Patch(harmony, log, typeof(BattleParryingManager), "GetDecisionResult", nameof(OnDecision), false);
            Patch(harmony, log, typeof(BattleDiceBehavior), "GiveDamage", nameof(OnGiveDamage), true);
            Patch(harmony, log, typeof(BattleUnitModel), "TakeDamage", nameof(BeforeTakeDamage), true);
            Patch(harmony, log, typeof(BattleUnitModel), "TakeDamage", nameof(AfterTakeDamage), false);
            Patch(harmony, log, typeof(BattleUnitModel), "TakeBreakDamage", nameof(BeforeTakeBreakDamage), true);
            Patch(harmony, log, typeof(BattleUnitModel), "TakeBreakDamage", nameof(AfterTakeBreakDamage), false);
            // Battle dialogue fades out after a few seconds, so a snapshot would rarely catch it; the log keeps it.
            Patch(harmony, log, typeof(BattleCharacterProfile.BattleCharacterProfileUI), "DisplayDlg", nameof(OnProfileDialogue), true);
            Patch(harmony, log, typeof(CreatureDlgEffectUI), "Init", nameof(OnFloatingDialogue), true);
        }

        /// <summary>Entries not yet returned by a previous call, oldest first (at most max).</summary>
        public static List<object> TakeNew(int max, out bool truncated)
        {
            var list = new List<object>();
            int first = Entries.FindIndex(e => (int)e["seq"] > _deliveredSeq);
            truncated = false;
            if (first >= 0)
            {
                int count = Entries.Count - first;
                if (count > max)
                {
                    truncated = true;
                    first = Entries.Count - max;
                }
                for (int i = first; i < Entries.Count; i++)
                {
                    list.Add(Entries[i]);
                }
            }
            _deliveredSeq = _nextSeq - 1;
            return list;
        }

        /// <summary>
        /// The newest entries of one battle (default: the latest), with how many there are in all, so a cut-off
        /// result says so.
        /// </summary>
        public static JsonObject ForBattle(int? battle, int lastN)
        {
            int which = battle ?? _battle;
            List<JsonObject> all = Entries.FindAll(e => (int)e["battle"] == which);
            // An explicit battle that left no entries is either unknown or dropped from the full log; say so rather
            // than answer with an empty battle.
            if (battle.HasValue && all.Count == 0)
            {
                throw new ToolException("Battle " + which + " has no entries in the log (battles are numbered from 1 this "
                    + "session, and the oldest drop out after " + Capacity + " entries). battles_in_log in a call without "
                    + "'battle' lists what's there.");
            }
            var entries = new List<object>();
            for (int i = Math.Max(0, all.Count - lastN); i < all.Count; i++)
            {
                entries.Add(all[i]);
            }
            var battles = new List<object>();
            var seen = new HashSet<int>();
            foreach (JsonObject e in Entries)
            {
                int b = (int)e["battle"];
                if (seen.Add(b))
                {
                    battles.Add(new JsonObject { { "battle", b }, { "stage_id", e["stage_id"] }, { "stage", e["stage"] }, { "entries", Entries.FindAll(x => (int)x["battle"] == b).Count } });
                }
            }
            return new JsonObject
            {
                { "battle", which },
                { "total_entries", all.Count },
                { "returned", entries.Count },
                { "truncated", entries.Count < all.Count },
                { "entries", entries },
                { "battles_in_log", battles },
            };
        }

        private static void Patch(Harmony harmony, Action<string> log, Type type, string method, string hook, bool prefix)
        {
            try
            {
                MethodInfo target = AccessTools.Method(type, method) ?? throw new MissingMethodException(type.Name, method);
                var patch = new HarmonyMethod(typeof(CombatLog), hook);
                harmony.Patch(target, prefix ? patch : null, prefix ? null : patch);
            }
            catch (Exception e)
            {
                log("Combat log: could not hook " + type.Name + "." + method + "; that part of the log will be missing. " + e.Message);
            }
        }

        private static void Add(JsonObject entry)
        {
            StageController stage = Singleton<StageController>.Instance;
            StageModel model = stage?.GetStageModel();
            if (model != _battleStage || _battle == 0)
            {
                // Each reception or abnormality battle gets a fresh StageModel.
                _battleStage = model;
                _battle++;
            }
            var e = new JsonObject
            {
                { "seq", _nextSeq++ },
                { "battle", _battle },
                { "stage_id", model != null ? GameAccess.IdText(model.ClassInfo.id) : null },
                { "stage", model != null ? Singleton<StageNameXmlList>.Instance.GetName(model.ClassInfo) : null },
                { "act", stage != null ? stage.CurrentWave : 0 }, // StageController.CurrentWave counts from 1
                { "scene", stage != null ? stage.RoundTurn : 0 },
            };
            foreach (KeyValuePair<string, object> kv in entry)
            {
                e[kv.Key] = kv.Value;
            }
            Entries.Add(e);
            if (Entries.Count > Capacity)
            {
                Entries.RemoveRange(0, Entries.Count - Capacity);
            }
        }

        private static void Guard(Action action)
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                // A logging hook must never break combat.
                Debug.LogWarning(Initializer.LogPrefix + "Combat log entry skipped: " + e.Message);
            }
        }

        private static JsonObject Unit(BattleUnitModel u)
        {
            return u == null ? null : new JsonObject { { "id", u.id }, { "name", StateReader.UnitName(u) } };
        }

        private static string PageName(BattlePlayingCardDataInUnitModel card)
        {
            return card?.card != null ? StateReader.Clean(card.card.GetName()) : null;
        }

        private static JsonObject Die(BattleDiceBehavior die, int value)
        {
            if (die == null)
            {
                return null;
            }
            return new JsonObject { { "type", StateReader.DieTypeName(die.Type, die.Detail) }, { "value", value } };
        }

        // ---------- hooks ----------

        private static void OnStartParrying(BattlePlayingCardDataInUnitModel cardEnemy, BattlePlayingCardDataInUnitModel cardLibrarian)
        {
            Guard(() => Add(new JsonObject
            {
                { "event", "clash" },
                { "librarian", Unit(cardLibrarian?.owner) },
                { "librarian_page", PageName(cardLibrarian) },
                { "enemy", Unit(cardEnemy?.owner) },
                { "enemy_page", PageName(cardEnemy) },
            }));
        }

        /// <summary>The dialogue box by a unit's profile (BattleCharacterProfileUI.DisplayDlg).</summary>
        private static void OnProfileDialogue(BattleCharacterProfile.BattleCharacterProfileUI __instance, string str)
        {
            Guard(() =>
            {
                if (string.IsNullOrEmpty(str) || !GameAccess.InBattleScene())
                {
                    return;
                }
                AddDialogue(Unit(__instance.UnitModel), str);
            });
        }

        /// <summary>Lines floating over the battlefield (CreatureDlgManagerUI's effects, for abnormalities and stages).</summary>
        private static void OnFloatingDialogue(string str)
        {
            Guard(() =>
            {
                if (string.IsNullOrEmpty(str) || !GameAccess.InBattleScene())
                {
                    return;
                }
                AddDialogue(null, str);
            });
        }

        /// <summary>
        /// Logs a line unless it's the same line just logged in this scene: some stages put one line up twice
        /// at once (seen with Scorched Girl's floating lines), and the player sees it once.
        /// </summary>
        private static void AddDialogue(JsonObject speaker, string str)
        {
            string text = StateReader.Clean(str);
            StageController stage = Singleton<StageController>.Instance;
            // Compare letters and digits only: the game's text carries zero-width spaces and spacing that vary between
            // two showings of the same line.
            var normalized = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                if (char.IsLetterOrDigit(c))
                {
                    normalized.Append(c);
                }
            }
            string key = (speaker != null ? speaker["id"].ToString() : "-") + "|" + normalized + "|" + (stage != null ? stage.RoundTurn : 0);
            if (key == _lastDialogueKey)
            {
                return;
            }
            _lastDialogueKey = key;
            Add(new JsonObject { { "event", "dialogue" }, { "speaker", speaker }, { "text", text } });
        }

        private static string _lastDialogueKey;

        private static void OnStartOneSide(BattlePlayingCardDataInUnitModel card)
        {
            Guard(() => Add(new JsonObject
            {
                { "event", "one_sided" },
                { "attacker", Unit(card?.owner) },
                { "page", PageName(card) },
                { "target", Unit(card?.target) },
            }));
        }

        /// <summary>
        /// A mass attack: who used which page, and each character it hits with the page that character defends
        /// with (null: undefended). Summation pages pit their die against the defenders' summed dice; individual
        /// ones clash each defender separately.
        /// </summary>
        private static void OnStartMassAttack(BattleFarAreaPlayManager __instance, BattlePlayingCardDataInUnitModel card)
        {
            Guard(() =>
            {
                var targets = new List<object>();
                if (__instance.victims != null)
                {
                    foreach (BattleFarAreaPlayManager.VictimInfo victim in __instance.victims)
                    {
                        targets.Add(new JsonObject
                        {
                            { "unit", Unit(victim.unitModel) },
                            { "defending_page", PageName(victim.playingCard) },
                        });
                    }
                }
                CardRange? range = card?.card?.GetSpec().Ranged;
                Add(new JsonObject
                {
                    { "event", "mass_attack" },
                    { "attacker", Unit(card?.owner) },
                    { "page", PageName(card) },
                    { "kind", range == CardRange.FarArea ? "summation" : range == CardRange.FarAreaEach ? "individual" : null },
                    { "targets", targets },
                });
            });
        }

        private static void OnDecision(BattleParryingManager.ParryingTeam teamA, BattleParryingManager.ParryingTeam teamB, BattleParryingManager.ParryingDecisionResult __result)
        {
            // GetDecisionResult(_teamEnemy, _teamLibrarian): teamA is the enemy side.
            Guard(() =>
            {
                string winner = __result == BattleParryingManager.ParryingDecisionResult.WinEnemy ? "enemy"
                    : __result == BattleParryingManager.ParryingDecisionResult.WinLibrarian ? "librarian" : "draw";
                Add(new JsonObject
                {
                    { "event", "clash_dice" },
                    { "librarian_die", teamB.DiceExists() ? Die(teamB.playingCard.currentBehavior, teamB.diceValue) : null },
                    { "enemy_die", teamA.DiceExists() ? Die(teamA.playingCard.currentBehavior, teamA.diceValue) : null },
                    { "winner", winner },
                });
            });
        }

        private static void OnGiveDamage(BattleDiceBehavior __instance, BattleUnitModel target)
        {
            Guard(() => Add(new JsonObject
            {
                { "event", "hit" },
                { "attacker", Unit(__instance.owner) },
                { "die", Die(__instance, __instance.DiceResultValue) },
                { "target", Unit(target) },
            }));
        }

        private static void BeforeTakeDamage(BattleUnitModel __instance, out float __state)
        {
            __state = __instance.hp;
        }

        private static void AfterTakeDamage(BattleUnitModel __instance, float __state, DamageType type, BattleUnitModel attacker)
        {
            Guard(() =>
            {
                int amount = (int)Math.Round(__state - __instance.hp);
                if (amount == 0)
                {
                    return;
                }
                var e = new JsonObject
                {
                    { "event", "hp_damage" },
                    { "unit", Unit(__instance) },
                    { "amount", amount },
                    { "source", type.ToString().ToLowerInvariant() },
                    { "hp_left", (int)Math.Ceiling(__instance.hp) },
                };
                if (attacker != null)
                {
                    e["attacker"] = Unit(attacker);
                }
                if (__instance.IsDead())
                {
                    e["died"] = true;
                }
                Add(e);
            });
        }

        private static void BeforeTakeBreakDamage(BattleUnitModel __instance, out int __state)
        {
            __state = __instance.breakDetail != null ? __instance.breakDetail.breakGauge : 0;
        }

        private static void AfterTakeBreakDamage(BattleUnitModel __instance, int __state, DamageType type, BattleUnitModel attacker)
        {
            Guard(() =>
            {
                int left = __instance.breakDetail != null ? __instance.breakDetail.breakGauge : 0;
                if (left == __state)
                {
                    return;
                }
                // A gauge that ends higher than it started was emptied and refilled within the call: a passive's
                // OnBreakGageZero (BattleUnitBreakDetail.DestroyBreakPoint) or IsStraighten keeps the unit standing.
                // Without this the entry showed a negative amount.
                bool refilled = left > __state;
                var e = new JsonObject
                {
                    { "event", "stagger_damage" },
                    { "unit", Unit(__instance) },
                    { "amount", refilled ? __state : __state - left },
                    { "source", type.ToString().ToLowerInvariant() },
                    { "stagger_left", left },
                };
                if (refilled)
                {
                    e["refilled"] = true;
                }
                if (attacker != null)
                {
                    e["attacker"] = Unit(attacker);
                }
                Add(e);
            });
        }
    }
}
