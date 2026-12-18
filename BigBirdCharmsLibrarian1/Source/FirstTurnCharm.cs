using HarmonyLib;
using UnityEngine;

namespace BigBirdCharmsLibrarian1
{
    internal static class FirstTurnCharm
    {
        [HarmonyPatch(typeof(PassiveAbility_805111), "GiveCharmBuf")]
        private static class RealizationCharmPatch
        {
            private static bool Prefix()
            {
                if (Singleton<StageController>.Instance.RoundTurn != 1)
                {
                    return true;
                }

                BattleUnitModel target = BattleObjectManager.instance.GetAliveList(Faction.Player)
                    .Find(unit => !unit.UnitData.unitData.isSephirah);
                if (target == null)
                {
                    Debug.Log(Initializer.LogPrefix + "Turn 1: no non-Sephirah librarian to charm.");
                    return false;
                }

                target.bufListDetail.AddBuf(new BattleUnitBuf_Final_BigBird_Charm());
                Debug.Log(Initializer.LogPrefix + "Turn 1: charmed slot " + (target.index + 1) + ".");
                return false;
            }
        }
    }
}
