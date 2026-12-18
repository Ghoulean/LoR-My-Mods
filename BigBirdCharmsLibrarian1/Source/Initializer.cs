using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BigBirdCharmsLibrarian1
{
    public class Initializer : ModInitializer
    {
        public const string HarmonyId = "ghoulean.bigbirdcharmslibrarian1";
        public const string LogPrefix = "[BigBirdCharmsLibrarian1] ";

        public override void OnInitializeMod()
        {
            try
            {
                new Harmony(HarmonyId).PatchAll(Assembly.GetExecutingAssembly());
                Debug.Log(LogPrefix + "Patched.");
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + "Failed to patch: " + e);
            }
        }
    }
}
