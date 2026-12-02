# Animation → card map

The animations whose timing this mod fixes, and the cards that use them. Names come from
`Localize/en`. IDs are from `StaticInfo/Card`.

- **Realization:** cards from that Sephirah's Realization battle (`CardInfo_creature_final_*`).
- **E.G.O:** a librarian E.G.O page (`CardInfo_ego`).

## Clashes (original mod)

| Animation | Mod file | Cards | Comments |
|---|---|---|---|
| `RencounterManager` clash state machine | `RencounterManager/StateClock.cs`, `RencounterManager/CatchUp.cs`, `RencounterManager/Patches.cs` | Every clash and one-sided attack | in directory under `RencounterManager` otherwise good |
| `RencounterManager.MoveRoutine` (attack choreography) | `RencounterManager/MoveRoutine.cs` | Every clash and one-sided attack. Most visible on multi-hit pages such as Furioso (702010). | Rename back to `MoveRoutine.cs` and in directory under `RencounterManager` |
| `TwistedArgaliaDeadAction` (custom move inside `MoveRoutine`) | `RolandArgaliaFinalFight.cs` | 707098, the scene after defeating Argalia (no English name) | rename to `RolandArgaliaFinalFight.cs` |

## Mass attacks

| Animation | Mod file | Cards | Comments |
|---|---|---|---|
| `FarAreaEffect_CryingChild_EyeLaser` | `InconsolableGrief.cs` | Inconsolable Grief (508001) | rename to `InconsolableGrief.cs` |
| `FarAreaEffect_EGO_Alriune_Second` | `FaintAroma.cs` | Magnificent End (9904415, Netzach's Realization); Faint Aroma (910024, E.G.O) | rename to `FaintAroma.cs` |
| `FarAreaEffect_EGO_Freischutz_2ndBullet` | `InevitableBullet.cs` | Inevitable Bullet (9902502, Yesod's Realization; 920005, E.G.O); Request (1100005) |  rename to `InevitableBullet.cs` |
| `FarAreaEffect_EGO_Freischutz_5thBullet` | `FloodingBullets.cs` | Ruthless Bullets (9902504, Yesod's Realization); Flooding Bullets (9902506, Yesod's Realization; 920002, E.G.O) | rename to `FloodingBullets.cs` |
| `FarAreaEffect_EGO_ScorchedGirl_Charge` | `FourthMatchFlame.cs` | Fourth Match Flame (9901101, Malkuth's Realization; 910001, E.G.O); The Will to Stand up Straight (9910011, Keter's Realization) |  rename to `FourthMatchFlame.cs` |
| `FarAreaEffect_LiuSection1_Liu1_Atk2` | `RagingStormLove.cs` | Raging Storm: Love (606001) | rename to `RagingStormLove.cs` |
| `FarAreaEffect_LiuSection2_Lowell_Atk` | `RagingStormHarm.cs` | Raging Storm: Harm (601014) |  rename to `RagingStormHarm.cs` |
| `FarAreaEffect_Mirae` | `LifeInsurance.cs` | Life Insurance (614006) | rename to `LifeInsurance.cs` |
| `FarAreaEffect_Ozma_Special` | `FadedMemories.cs` | Powder of Life (970411; 9907411, Chesed's Realization); Agony of the Deprived (970415; 9907415, Chesed's Realization); Grief of the Deprived (970416; 9907416, Chesed's Realization); Those who are Faithful and Trustworthy (9910017, Keter's Realization); Faded Memories (910039, E.G.O) | rename to `FadedMemories.cs` |
| `FarAreaEffect_Pluto`, `FarAreaEffect_Pluto_2` | `DelugeOfBrachialQuietuses.cs` | Deluge of Brachial Quietuses (705013, 703918, 707906) |  rename to `DelugeOfBrachialQuietuses.cs` |
| `FarAreaEffect_SnowWhiteStrongVine` | `GreenStem.cs` | Crumbling Life (9901505, Malkuth's Realization); Green Stem (910005, E.G.O) |  rename to `GreenStem.cs` |
| `FarAreaEffect_EGO_BigBird_Darkness` | `Lamp.cs` | Darkness (9908114, Binah's Realization); Lamp (910041, E.G.O); Surveillance (9908521, Binah's Realization) | rename to `Lamp.cs` |
| `FarAreaEffect_RedHoodWolfHowl` | `FarAreaEffect_RedHoodWolfHowl.cs` | None found (not referenced in code or card data) | rename to `FarAreaEffect_RedHoodWolfHowl.cs` |

## Other battle effects

| Animation | Mod file | Cards | Comments |
|---|---|---|---|
| `FarAreaeffect_Gloria.MotionChanger` | `Eradication.cs` | Eradication (605001); the routine has no callers in the game |  rename to `Eradication.cs` |
| `CreatureBattleEffect_TeddyHeart` | `NostalgicEmbraceOfOldDays.cs` | Nostalgic Embrace of the Old Days (900403, Happy Teddy Bear) |  rename to `NostalgicEmbraceOfOldDays.cs` |
| `BattleEmotionCoinUI` (emotion coin emission) | `BattleEmotionCoinUI.cs` | None (all battles) |  rename to `BattleEmotionCoinUI.cs` |
| `BattleActionTypoUI.NewActionTextRoutine` (dice ability text) | `BattleActionTypoUI/NewActionTextRoutine.cs` | None (all clashes) | rename to `NewActionTextRoutine.cs`, in directory under `BattleActionTypoUI` |
| `BattleUnitDiceActionUI.ActionTextRoutine` | `BattleUnitDiceActionUI/ActionTextRoutine.cs` | None (no callers in the game) | in directory under `BattleUnitDiceActionUI` rename to `ActionTextRoutine.cs` |
| `CreatureDlgEffectUI`, `AbnormalityDlgEffect`, `AbnormalityFlavorTextEffect` (text animation) | `CreatureDlgEffectUI.cs`, `AbnormalityDlgEffect.cs`, `AbnormalityFlavorTextEffect.cs` | None (abnormality battle dialogue) |  rename to `<animation name>.cs` |
| `BattleAttackEffectTester` | `BattleAttackEffectTester.cs` | None (debug script) | rename to `BattleAttackEffectTester.cs` |

## Maps

| Animation | Mod file | Map | Comments |
|---|---|---|---|
| `PorccubusMapManager` | `PorccubusMapManager.cs` | Porccubus | rename to `PorccubusMapManager.cs` |
| `ShyLookTodayMapManager` | `ShyLookTodayMapManager.cs` | Today's Shy Look | rename to `ShyLookTodayMapManager.cs` |
| `ShyLookTodayFinalMapManager` | `ShyLookTodayFinalMapManager.cs` | Today's Shy Look (Hod's Realization) | rename to `ShyLookTodayFinalMapManager.cs` |
| `KeterFinalMapManager` | `KeterFinalMapManager.cs` | Keter's Realization | rename to `KeterFinalMapManager.cs` |
| `TipherethMapManager` | `TipherethMapManager.cs` | None found (not referenced in code) | rename to `TipherethMapManager.cs` |

## Story and UI

None of these are tied to a card.

Comment: leave these untouched for now

| Animation | Mod file | Where | Comments |
|---|---|---|---|
| `StoryManager` fast-forward | `TimerCarry.cs` | Story scenes |  |
| `UIItemSlot.Coroutine_FadeOut` | `WaitCarry.cs` | Item slot fade-out |  |
| `UIMainPanel.ZoomInEffect` | `WaitCarry.cs` | Main menu zoom (no callers in the game) |  |
| `UIBattleResultFloorSlot`, `UIBattleResultEnemySlotList`, `UIBattleResultSephirahListPanel`, `UILoseBookPanel`, `UIResultRewardDropBookList`, `UIRewardAlarmCardList` reveal routines | `WaitCarry.cs` | Battle result and reward screens |  |
| `UIBattleSettingPanel` floor and wave reveal | `WaitCarry.cs` | Battle setup |  |
| `UIGachaResultPopup.StartCardAnim` | `WaitCarry.cs` | Book burning results |  |
| `UIReviewStorySephirahSlot`, `UISephirahStoryPanel` reveal | `WaitCarry.cs` | Story review |  |
| `UIPassiveSuccessionList`, `UIPassiveSuccessionBookListPanel`, `UIPassiveSuccessionCenterPanel`, `UIPassiveSuccessionEquipBookList` reveal | `WaitCarry.cs` | Passive attribution screen |  |

Comment: retain TimerCarry.cs and WaitCarry.cs , core logic remains there. patching logic is in the renamed file