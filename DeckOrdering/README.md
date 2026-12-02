# Deck Ordering

https://steamcommunity.com/sharedfiles/filedetails/?id=3844615472

Mod that suppresses deck ordering in deck editor and suppresses initial deck shuffle on combat start. Also lets users pick the opening stance on Purple Tear

For fixed decks I had to add a custom storage entry in the save data to store the order of the deck separately. There's no way to edit Angela's fixed deck atm because I couldn't figure out the UX for it.

Speaking of UX, I spent like 95% of the time getting the deck editor UI drag-and-drop functionality working 'cuz I'm precious like that.

A side effect of this mod is that the unsorted, user-defined deck order shows up in the pre-battle screen. I guess the game just naively reads the deck's order from the save in this case.

I chose to Harmony patch the deck shuffling code instead of discarding and re-drawing the initial opening hand because 1. I wanted a mod that functionally suppressed shuffling instead of doing some kind of sleight of hand and 2. I didn't know how to make this approach interact with draw-on-turn-1 passives like Battle Ready and Skim Prescript
