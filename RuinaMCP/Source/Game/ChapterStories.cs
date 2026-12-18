using System.Collections.Generic;
using HarmonyLib;
using RuinaMCP.Mcp;
using UI;

namespace RuinaMCP.Game
{
    /// <summary>
    /// The chapter icons on the story timeline (UIStoryProgressPanel.chapterIconList), one per grade, on both the
    /// Credenza's Main Story tab and the Invitation screen. Canard's shows part icons (UIStoryProgressIconSlot.IconLevels,
    /// Episodes I to IV): parts 1 to 3 play its chapter stories ("1_1_{part}", OnClickStoryButton(int)); the fourth,
    /// shown once the first abnormality battle has happened (SetChapterStoryIcon), plays the first abnormality story
    /// ("999_1_1", OnClickStoryButtonAbnormality). Later grades show one 'Recall Story' button for "{grade}_1_1",
    /// listed as part 1.
    /// </summary>
    internal static class ChapterStories
    {
        private static readonly AccessTools.FieldRef<UIStoryProgressPanel, List<UIStoryProgressIconSlot>> ChapterIcons =
            AccessTools.FieldRefAccess<UIStoryProgressPanel, List<UIStoryProgressIconSlot>>("chapterIconList");

        /// <summary>The part icon that plays the first abnormality story instead of a chapter story.</summary>
        private const int AbnormalityPart = 4;

        public static List<object> List(UIStoryProgressPanel timeline)
        {
            var list = new List<object>();
            foreach (UIStoryProgressIconSlot icon in Shown(timeline))
            {
                int chapter = (int)icon.CurrentGrade;
                var parts = new List<object>();
                for (int i = 0; i < icon.IconLevels.Length; i++)
                {
                    if (HasRecallButton(icon) ? i > 0 : !PartShown(icon, i))
                    {
                        continue;
                    }
                    var part = new JsonObject { { "part", i + 1 } };
                    if (i + 1 == AbnormalityPart)
                    {
                        part["kind"] = "abnormality";
                    }
                    parts.Add(part);
                }
                list.Add(new JsonObject
                {
                    { "chapter", chapter },
                    { "name", StateReader.Clean(TextDataModel.GetText("ui_maintitle_citystate_" + chapter, System.Array.Empty<object>())) },
                    { "parts", parts },
                });
            }
            return list;
        }

        /// <summary>
        /// Presses a part icon (UIStoryProgressIconSlot.OnPointerClickStoryLevelIcon), which plays its story and, when
        /// it ends, returns to the screen it came from.
        /// </summary>
        public static string Play(UIStoryProgressPanel timeline, int chapter, int part)
        {
            foreach (UIStoryProgressIconSlot icon in Shown(timeline))
            {
                if ((int)icon.CurrentGrade != chapter)
                {
                    continue;
                }
                int index = part - 1;
                string name = StateReader.Clean(TextDataModel.GetText("ui_maintitle_citystate_" + chapter, System.Array.Empty<object>()));
                if (HasRecallButton(icon))
                {
                    if (part != 1)
                    {
                        throw new ToolException("Chapter " + chapter + " has one story, part 1. See chapter_stories.");
                    }
                    icon.OnClickStoryButton();
                    return name;
                }
                if (index < 0 || index >= icon.IconLevels.Length || !PartShown(icon, index))
                {
                    throw new ToolException("Chapter " + chapter + "'s icon shows no part " + part + ". See chapter_stories.");
                }
                // Pressing the part that is already selected only deselects it; the story's end callback also needs a
                // selected part (it rescales iconset_Level[currentSelectedLevelIndex]).
                if (icon.currentSelectedLevelIndex == index)
                {
                    icon.currentSelectedLevelIndex = -1;
                }
                icon.OnPointerClickStoryLevelIcon(index);
                return part == AbnormalityPart ? name + " (abnormality story)" : name + " (part " + part + ")";
            }
            throw new ToolException("The timeline shows no chapter " + chapter + ". See chapter_stories.");
        }

        private static IEnumerable<UIStoryProgressIconSlot> Shown(UIStoryProgressPanel timeline)
        {
            List<UIStoryProgressIconSlot> icons = timeline != null ? ChapterIcons(timeline) : null;
            if (icons == null)
            {
                yield break;
            }
            foreach (UIStoryProgressIconSlot icon in icons)
            {
                if (icon != null && icon.gameObject.activeInHierarchy && icon.IconLevels != null)
                {
                    yield return icon;
                }
            }
        }

        /// <summary>
        /// Urban Myth and later: the open icon shows one 'Recall Story' button (ChapterStoryButton, OnClickStoryButton())
        /// for the grade's one chapter story, and their part icons' container ([Rect]LevelIcons) is off. Canard's is
        /// the other way round: its button is off and its part icons (Episodes I to IV) show.
        /// </summary>
        private static bool HasRecallButton(UIStoryProgressIconSlot icon)
        {
            return icon.ChapterStoryButton != null && icon.ChapterStoryButton.gameObject.activeSelf;
        }

        private static bool PartShown(UIStoryProgressIconSlot icon, int index)
        {
            return icon.IconLevels[index].root != null && icon.IconLevels[index].root.transform.parent.gameObject.activeSelf && icon.IconLevels[index].root.activeSelf;
        }
    }
}
