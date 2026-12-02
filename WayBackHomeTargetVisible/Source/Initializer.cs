using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace WayBackHomeTargetVisible
{
    public class Initializer : ModInitializer
    {
        public const string HarmonyId = "ghoulean.waybackhometargetvisible";
        public const string LogPrefix = "[WayBackHomeTargetVisible] ";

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
