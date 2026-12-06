# Animation Speed FPS Fix

Mod that makes Ruina's animation timings run at a constant speed regardless of FPS.

https://steamcommunity.com/sharedfiles/filedetails/?id=3848900515

## How It Works

Library of Ruina uses 2 strategies to make animation speed agnostic to FPS: update timers and coroutines. The premise of both is the same, just with different implementations: every frame, calculate the time elapsed from the previous frame and perform game/state updates accordingly.

Update timers:

```cs
elapsed += delta;
if (elapsed <= delayTime) {
    elapsed = 0f;
    UpdateState();
}
```

Coroutines:

```cs
float timestep = 0.02f;
for (float remain = effectTime; remain > 0f; remain -= timestep) {
    UpdateState();
    yield return new WaitForSeconds(timestep);
}
FinalState();
yield break;
```

However both implementations suffer from the same two bugs:

1. Ruina doesn't track the amount of time that the frame update "overshot" and thus some animation states may linger slightly longer than intended. If you're familiar with Super Mario Bros's frame rule, it's essentially "missing the bus", except instead of Mario it's frames and instead of frames it's continuous time.
2. Ruina's state transition code doesn't allow skipping multiple states in a single frame, dragging out fast animations for a long time.

As a result, certain animations (most notably the dice rolling animations and the librarian movement engine) play noticeably slower at low framerates.

Thankfully(?), Ruina copy/pasted the bugged code everywhere, so it's easy (for AI lol) to generalize a code fix. This mod uses 3 strategies to patch this behavior:

1. Fix for bug 1 for update timers that changes `elapsed = 0f;` into `elapsed -= delayTime`
2. Fix for coroutines that wraps the function around a runner that correctly keeps track of elapsed time and force-calls the function several times to fast-forward state transitions, fixing both bugs 1 and 2 for coroutines
3. Bespoke logic for update timer animations with fast transitions, fixing bugs 1 and 2 for update timers

From scanning the codebase, most animation code use update timers and some UI code use coroutines. Also from scanning the codebase, most animations are "slow enough" that solution 1 is "good enough" and is straightforward to apply the fix. The dice rolling animation code, the librarian movement engine (move librarians near each other in a clash, knockback, etc), and the emotion coin animations are "fast enough" to require a Strategy 3 fix, which is much more invasive and likely incompatible with a plethora of existing QoL mods.
