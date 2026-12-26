using System;
using System.Collections;
using System.Collections.Generic;
using BattleCharacterProfile;
using HarmonyLib;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// Fades the quotes units say mid-combat (on a kill, on dying, on an ally's death) once they've been read, after
    /// combat started through start_combat.
    ///
    /// The quotes go in the box beside a unit's portrait (BattleCharacterProfileUI.DisplayDlg) and have no timer: a
    /// mouse player hides one by passing the cursor over it (OnExitDlgArea), and the game hides them all only when the
    /// next scene's speed dice are stopped with a gamepad (BattleUnitInfoManagerUI.HideAllDialogueWithDelay, which
    /// roll_speed_dice also calls). With no cursor moving, a quote said mid-combat stayed up through the rest of the
    /// scene and the next card assignment. Here each one waits for the clash or attack that's playing to end, stays
    /// ClashEndHoldSeconds more, and fades as the cursor would fade it (OnClickDlgArea).
    /// </summary>
    internal static class CombatQuotes
    {
        private const float ClashEndHoldSeconds = 3f;

        /// <summary>Set by start_combat; cleared when the next scene starts (the quotes then are the scene's opening ones).</summary>
        private static bool _armed;

        private static readonly Dictionary<BattleCharacterProfileUI, Coroutine> Pending =
            new Dictionary<BattleCharacterProfileUI, Coroutine>();

        public static void Install(Harmony harmony, Action<string> log)
        {
            try
            {
                harmony.Patch(AccessTools.Method(typeof(BattleCharacterProfileUI), "DisplayDlg"),
                    postfix: new HarmonyMethod(typeof(CombatQuotes), nameof(OnDisplay)));
            }
            catch (Exception e)
            {
                log("start_combat: could not hook BattleCharacterProfileUI.DisplayDlg; quotes said mid-combat stay up "
                    + "until the next speed dice roll. " + e.Message);
            }
        }

        /// <summary>start_combat: quotes from here until the next scene starts fade by themselves.</summary>
        public static void Arm()
        {
            _armed = true;
        }

        private static void OnDisplay(BattleCharacterProfileUI __instance)
        {
            try
            {
                if (Pending.TryGetValue(__instance, out Coroutine old))
                {
                    if (old != null)
                    {
                        __instance.StopCoroutine(old);
                    }
                    Pending.Remove(__instance);
                }
                if (!_armed)
                {
                    return;
                }
                if (BeforeCombat(GameAccess.Stage.Phase))
                {
                    _armed = false;
                    return;
                }
                if (__instance.gameObject.activeInHierarchy)
                {
                    Pending[__instance] = __instance.StartCoroutine(FadeAfterClash(__instance));
                }
            }
            catch (Exception e)
            {
                Initializer.Log("start_combat: could not time a quote's fade: " + e.Message);
            }
        }

        private static IEnumerator FadeAfterClash(BattleCharacterProfileUI profile)
        {
            while (InAction(GameAccess.Stage.Phase))
            {
                yield return null;
            }
            yield return new WaitForSecondsRealtime(ClashEndHoldSeconds);
            Pending.Remove(profile);
            // Does nothing if the quote has already faded (it checks the box's alpha).
            profile.OnClickDlgArea();
        }

        /// <summary>A clash, a one-sided attack or a mass attack playing out.</summary>
        private static bool InAction(StageController.StagePhase phase)
        {
            return phase == StageController.StagePhase.ExecuteParrying
                || phase == StageController.StagePhase.ExecuteOneSideAction
                || phase == StageController.StagePhase.ExecuteFarAreaPlay;
        }

        /// <summary>The next scene's start, up to card assignment: combat is over.</summary>
        private static bool BeforeCombat(StageController.StagePhase phase)
        {
            return phase == StageController.StagePhase.RoundStartPhase_UI
                || phase == StageController.StagePhase.RoundStartPhase_System
                || phase == StageController.StagePhase.DrawCardPhase
                || phase == StageController.StagePhase.SortUnitPhase
                || phase == StageController.StagePhase.ApplyEnemyCardPhase
                || phase == StageController.StagePhase.ApplyLibrarianCardPhase;
        }
    }
}
