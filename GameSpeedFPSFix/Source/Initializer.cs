using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace GameSpeedFpsFix
{
    public class Initializer : ModInitializer
    {
        public const string HarmonyId = "ghoulean.gamespeedfpsfix";

        public override void OnInitializeMod()
        {
            Harmony harmony = new Harmony(HarmonyId);
            int patched = AccessTools.GetTypesFromAssembly(Assembly.GetExecutingAssembly())
                .Where(type => type.IsDefined(typeof(HarmonyPatch), false))
                .Count(type => TryPatch(harmony, type));
            Log.Info("Applied " + patched + " patch classes (clash timers, card and effect timers, WaitForSeconds coroutines).");
            Log.TimeSettings("Startup.");
        }

        /// <summary>
        /// Patches one class. Each card or effect has its own patch class, so a target missing after a game
        /// update only disables that one fix.
        /// </summary>
        private static bool TryPatch(Harmony harmony, Type type)
        {
            try
            {
                harmony.CreateClassProcessor(type).Patch();
                return true;
            }
            catch (Exception e)
            {
                Log.Error("Failed to apply " + type.Name + ": " + e);
                return false;
            }
        }
    }
}
