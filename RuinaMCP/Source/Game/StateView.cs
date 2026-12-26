using System;
using System.Collections.Generic;
using RuinaMCP.Mcp;

namespace RuinaMCP.Game
{
    /// <summary>The parts of a battle state an agent can ask for ('include' on the state tools).</summary>
    [Flags]
    internal enum StateSections
    {
        Stage = 1,
        Units = 2,
        Effects = 4,
        Hand = 8,
        Dice = 16,
        Log = 32,
        All = Stage | Units | Effects | Hand | Dice | Log,
    }

    /// <summary>
    /// Which parts of the state to return. More than half of a battle state is rules text (passives, page dice and
    /// effects) that rarely changes, so an agent that has read it can leave it out.
    /// </summary>
    internal sealed class StateView
    {
        public static readonly StateView Full = new StateView(StateSections.All, true);

        private readonly StateSections _sections;

        private StateView(StateSections sections, bool pageText)
        {
            _sections = sections;
            PageText = pageText;
        }

        /// <summary>Whether pages carry their dice and effect text.</summary>
        public bool PageText { get; }

        /// <summary>Names the view: states are compared (changes_only) only with states of the same view.</summary>
        public string Key
        {
            get { return (int)_sections + (PageText ? "+text" : ""); }
        }

        /// <summary>Whether any of these sections is included.</summary>
        public bool Has(StateSections any)
        {
            return (_sections & any) != 0;
        }

        /// <summary>From a tool's 'include' (the schema allows only section names) and 'page_text'.</summary>
        public static StateView Parse(JsonObject args)
        {
            bool pageText = Args.Bool(args, "page_text");
            if (args["include"] == null)
            {
                return new StateView(StateSections.All, pageText);
            }
            StateSections sections = 0;
            foreach (object name in Args.List(args, "include"))
            {
                sections |= (StateSections)Enum.Parse(typeof(StateSections), (string)name, true);
            }
            return new StateView(sections, pageText);
        }
    }
}
