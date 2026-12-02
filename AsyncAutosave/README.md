# Async Autosave

https://steamcommunity.com/sharedfiles/filedetails/?id=3846636519

I got sick of autosave causing 0.3 second full-game freezes every time it kicks in. It makes deckbuilding unpleasant because basically anything would cause autosave to kick in and cause a freeze.

This happens because Library of Ruina autosaves on the synchronous path of the game. Disk read/writes are generally expensive operations, further exacerbated because saves are often ~2.5 MB (vanilla) and the game does a read-after-write verification to ensure the save's correctness.

This mod overwrites the autosave so that it runs on a background thread instead of blocking on the main thread. There's some logic here to make the autosave thread-safe (only 1 worker at any given time, ensure autosave worker doesn't try to process an older version of the game state) but to be honest the autosave kicks in so often that these thread safety protections probably don't matter in 99% of cases.
