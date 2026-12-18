using System;
using RuinaMCP.Mcp;
using UnityEngine;

namespace RuinaMCP.Game
{
    /// <summary>
    /// start_combat's combat_start_wait_for: hold the confirm until a Today's Shy Look face is up, as a player
    /// watching the face would. A client can't react within the half second a face lasts, so the server does the
    /// watching.
    ///
    /// - ShyLookAbno, abnormality battle (PassiveAbility_301011): the face changes in OnFixedUpdateInWaitPhase, which
    ///   runs only in ApplyLibrarianCardPhase. CheckInput leaves that phase in the same call
    ///   (CompleteApplyingLibrarianCardPhase), so confirming while the face is up always starts combat on it.
    /// - ShyLookAbno, Hod's Realization (PassiveAbility_305111): the map changes the face from its own Update every
    ///   second, never to the same face, until OnStartBattle, a few frames after the confirm. Confirming on the
    ///   face's first frames leaves nearly the whole second for that, so it starts on the face too; the result reads
    ///   the face once the map has stopped.
    /// - LookOfTheDay (EmotionCardAbility_shyLook): its face changes every second in the wait phase, and may come up
    ///   the same again. Confirming freezes it at once. To play like a person, there is a 5% chance the confirm comes
    ///   late: just after the wanted face's second runs out, on whatever face comes next.
    /// </summary>
    internal sealed class FaceWait
    {
        public const string ShyLookAbno = "ShyLookAbno";
        public const string LookOfTheDay = "LookOfTheDay";

        public const double SlipChance = 0.05;

        /// <summary>How long into a Realization face the confirm may still come (the face lasts 1 s).</summary>
        private const float RealizationPressWindow = 0.3f;

        private const string Usage =
            "combat_start_wait_for holds start_combat until a face of Today's Shy Look is showing: give exactly one of "
            + "'ShyLookAbno' (the face of the Today's Shy Look enemy, in its abnormality battle or Hod's Realization; the "
            + "enemy's 'face' in the state) or 'LookOfTheDay' (the face on a librarian's Look of the Day abno page; the "
            + "page's 'face' in the state), with the face 0-4 to wait for. Leave it out in any other battle.";

        private static readonly System.Random Rng = new System.Random();

        public readonly string Source;
        public readonly int Face;
        private readonly bool _slip;
        private bool _slipSawFace;
        private float _lastElapsed = -1;

        private FaceWait(string source, int face, bool slip)
        {
            Source = source;
            Face = face;
            _slip = slip;
        }

        /// <summary>Reads the argument; null when it's absent. Throws the usage on anything else that's wrong.</summary>
        public static FaceWait Parse(JsonObject args)
        {
            object value = args["combat_start_wait_for"];
            if (value == null)
            {
                return null;
            }
            var spec = value as JsonObject;
            if (spec == null || spec.Count != 1)
            {
                throw new ToolException(Usage);
            }
            string source = spec.ContainsKey(ShyLookAbno) ? ShyLookAbno : spec.ContainsKey(LookOfTheDay) ? LookOfTheDay : null;
            if (source == null)
            {
                throw new ToolException(Usage);
            }
            int face = Convert.ToInt32(spec[source]);
            return new FaceWait(source, face, source == LookOfTheDay && Rng.NextDouble() < SlipChance);
        }

        /// <summary>Main thread, while pages are assigned: refuses when the battle has nothing this can wait for.</summary>
        public void Check()
        {
            bool enemy = TimedMechanics.ShyLookEnemy() != null;
            bool page = TimedMechanics.LookOfTheDay() != null;
            if (!enemy && !page)
            {
                throw new ToolException("No Today's Shy Look enemy and no Look of the Day page in this battle. " + Usage);
            }
            if (Source == ShyLookAbno && !enemy)
            {
                throw new ToolException("There's no Today's Shy Look enemy here, only a Look of the Day page; use 'LookOfTheDay'. " + Usage);
            }
            if (Source == LookOfTheDay && !page)
            {
                throw new ToolException("No librarian has a Look of the Day page; use 'ShyLookAbno'. " + Usage);
            }
        }

        /// <summary>Main thread, once a frame while pages are assigned: whether to confirm on this frame.</summary>
        public bool Ready()
        {
            if (Source == ShyLookAbno)
            {
                BattleUnitModel shy = TimedMechanics.ShyLookEnemy();
                if (shy == null)
                {
                    throw new ToolException("Today's Shy Look is gone; combat wasn't started.");
                }
                if (TimedMechanics.EnemyFace(shy) != Face)
                {
                    return false;
                }
                ShyLookTodayFinalMapManager map = TimedMechanics.FinalMap(shy);
                return map == null || !TimedMechanics.FinalMapUpdating(map) || TimedMechanics.FinalMapElapsed(map) < RealizationPressWindow;
            }
            EmotionCardAbility_shyLook page = TimedMechanics.LookOfTheDay();
            if (page == null)
            {
                throw new ToolException("The Look of the Day page is gone; combat wasn't started.");
            }
            int face = TimedMechanics.PageFace(page);
            float elapsed = TimedMechanics.PageElapsed(page);
            // The page rolls a face when its timer passes a second and resets it, so a drop is a new roll (perhaps the same face).
            bool rolled = _lastElapsed >= 0 && elapsed < _lastElapsed;
            _lastElapsed = elapsed;
            if (!_slip)
            {
                return face == Face;
            }
            if (_slipSawFace && rolled)
            {
                return true;
            }
            if (face == Face)
            {
                _slipSawFace = true;
            }
            return false;
        }

        /// <summary>The face combat started on, once it can no longer change; null while it still can.</summary>
        public int? FinalFace()
        {
            if (Source == LookOfTheDay)
            {
                EmotionCardAbility_shyLook page = TimedMechanics.LookOfTheDay();
                return page != null ? TimedMechanics.PageFace(page) : -1;
            }
            BattleUnitModel shy = TimedMechanics.ShyLookEnemy();
            if (shy == null)
            {
                return -1;
            }
            ShyLookTodayFinalMapManager map = TimedMechanics.FinalMap(shy);
            if (map != null && TimedMechanics.FinalMapUpdating(map))
            {
                return null;
            }
            return TimedMechanics.EnemyFace(shy);
        }

        public void LogIfMissed(int face)
        {
            if (Source == ShyLookAbno && face != Face)
            {
                Debug.LogWarning(Initializer.LogPrefix + "start_combat waited for Shy Look face " + Face + " but combat started on " + face + ".");
            }
        }
    }
}
