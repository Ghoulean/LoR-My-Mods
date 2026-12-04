using System;
using HarmonyLib;
using UnityEngine;

namespace WayBackHomeTargetVisible
{
    internal static class TrackerSync
    {
        private static readonly AccessTools.FieldRef<EmotionCardAbility_waybackhome2, int> StackRef =
            AccessTools.FieldRefAccess<EmotionCardAbility_waybackhome2, int>("stack");

        [HarmonyPatch(typeof(EmotionCardAbilityBase), nameof(EmotionCardAbilityBase.OnSelectEmotion))]
        private static class OnSelectEmotionPatch
        {
            private static void Postfix(EmotionCardAbilityBase __instance)
            {
                if (__instance is EmotionCardAbility_waybackhome2)
                {
                    SyncAll();
                }
            }
        }

        [HarmonyPatch(typeof(EmotionCardAbility_waybackhome2), nameof(EmotionCardAbility_waybackhome2.OnRoundStartOnce))]
        private static class OnRoundStartOncePatch
        {
            private static void Postfix()
            {
                SyncAll();
            }
        }

        [HarmonyPatch(typeof(EmotionCardAbility_waybackhome2), nameof(EmotionCardAbility_waybackhome2.OnParryingStart))]
        private static class OnParryingStartPatch
        {
            private static void Postfix()
            {
                SyncAll();
            }
        }

        [HarmonyPatch(typeof(EmotionCardAbility_waybackhome2), nameof(EmotionCardAbility_waybackhome2.OnStartOneSideAction))]
        private static class OnStartOneSideActionPatch
        {
            private static void Postfix()
            {
                SyncAll();
            }
        }

        private static void SyncAll()
        {
            try
            {
                foreach (BattleUnitModel unit in BattleObjectManager.instance.GetAliveList())
                {
                    Sync(unit);
                }
            }
            catch (Exception e)
            {
                Debug.LogError(Initializer.LogPrefix + "Failed to update the Home counter: " + e);
            }
        }

        private static void Sync(BattleUnitModel unit)
        {
            EmotionCardAbility_waybackhome2 ability = FindAbility(unit);
            if (ability == null)
            {
                return;
            }

            int stack = StackRef(ability);
            BattleUnitBuf tracker = unit.bufListDetail.GetActivatedBufList().Find(x => x is BattleUnitBuf_WayBackHomeTracker);
            if (tracker == null)
            {
                tracker = new BattleUnitBuf_WayBackHomeTracker { stack = stack };
                unit.bufListDetail.AddBuf(tracker);
            }
            else if (tracker.stack == stack)
            {
                return;
            }
            tracker.stack = stack;

            if (unit.view != null && unit.view.unitBottomStatUI != null)
            {
                unit.view.unitBottomStatUI.SetBufs(null);
            }
        }

        private static EmotionCardAbility_waybackhome2 FindAbility(BattleUnitModel unit)
        {
            foreach (BattleEmotionCardModel card in unit.emotionDetail.PassiveList)
            {
                foreach (EmotionCardAbilityBase ability in card.AbilityList)
                {
                    if (ability is EmotionCardAbility_waybackhome2 home)
                    {
                        return home;
                    }
                }
            }
            return null;
        }
    }
}
