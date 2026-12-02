using System;
using HarmonyLib;
using UnityEngine;

namespace GameSpeedFpsFix
{
    /// <summary>
    /// Emotion coins, all battles.
    ///
    /// <c>BattleEmotionCoinUI.Update</c>: repeating timer (one coin per unit every delayTime, 0.2 s by default).
    /// Vanilla is <c>elapsed += uiDelta; if (elapsed &gt;= delayTime) { elapsed = 0f; CheckGeneration(); }</c>,
    /// which fires at most once per frame and throws away the overshoot.
    ///
    /// This is the catch-up variant of <see cref="TimerCarry"/>: it subtracts one period per fire, which
    /// keeps the overshoot, and calls <c>CheckGeneration</c> as many times as there are whole periods due,
    /// up to <see cref="MaxFiresPerFrame"/>. Below 1 / delayTime fps (5 fps by default) the coin queues then
    /// drain on schedule, where plain carrying still limits them to one coin per unit per frame.
    ///
    /// Vanilla Update does nothing besides the timer, so CheckGeneration is called directly and Update is
    /// not called a second time. Caveat: coins a unit gets in the same frame start at the same place and
    /// moment, so they fly on top of each other. Each one still counts when it lands.
    /// </summary>
    [HarmonyPatch(typeof(BattleEmotionCoinUI), "Update")]
    internal static class BattleEmotionCoinUIPatch
    {
        /// <summary>
        /// Upper bound on coin rounds per frame (5 covers 1 fps at the default 0.2 s). Debt beyond that, from a
        /// hitch or loading screen (the clock is unscaled), is dropped so that coins don't burst out together.
        /// </summary>
        private const int MaxFiresPerFrame = 5;

        private static readonly Action<BattleEmotionCoinUI> CheckGeneration =
            AccessTools.MethodDelegate<Action<BattleEmotionCoinUI>>(AccessTools.Method(typeof(BattleEmotionCoinUI), "CheckGeneration"));

        [HarmonyPrefix]
        private static bool Prefix(BattleEmotionCoinUI __instance, ref float ___elapsed, float ___delayTime, bool __runOriginal)
        {
            if (!__runOriginal)
            {
                return false; // HarmonyX still runs this after another mod's prefix skipped Update; leave it to that mod
            }
            if (CheckGeneration == null)
            {
                return true; // vanilla
            }

            ___elapsed += TimeManager.GetUIDeltaTime();
            if (___elapsed < ___delayTime)
            {
                return false;
            }
            if (___delayTime <= 0f)
            {
                // Degenerate period: keep vanilla's one-per-frame behaviour instead of spinning.
                ___elapsed = 0f;
                CheckGeneration(__instance);
                return false;
            }

            int fires = 0;
            while (___elapsed >= ___delayTime && fires < MaxFiresPerFrame)
            {
                ___elapsed -= ___delayTime;
                fires++;
                CheckGeneration(__instance);
            }
            if (___elapsed >= ___delayTime)
            {
                ___elapsed %= ___delayTime;
            }
            return false;
        }
    }
}
