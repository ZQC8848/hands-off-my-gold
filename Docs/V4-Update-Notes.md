# Hands Off My Gold! (别动我的钱！) — V4 Update Notes

> Date: 2026-11-13 | Build: tag `v4` on `main` (V3 was commit `781b65a8`, 2026-11-08)
> Device: PICO Swan, passthrough MR, controllers.
> The project was called *Call Me Merlin* up to V3. It has been renamed because the game is no longer about gesture spell casting; the new name says what the player is doing.

## Summary

V3 had the room-generated track, the train, the coin stations and the coin heap, but no enemies and no reason to keep playing. V4 closes the loop: a level can now be played from start to finish, the coins you save are spent in a shop, and the next level starts on a new track.

**Core loop in this build**

1. Look at the train. The track grows out of the floor along a route planned from the real room, and the train departs.
2. Two coin stations pour coins into the wagon. Minions break through the real walls from a desert town outside, cross the room, jump on the wagon and steal coins.
3. Defend with a wand held in either hand (fireball, charged beam), or grab, throw and punch minions with the free hand. Dropped coins can be picked up and thrown back.
4. At the finish gate no new enemies spawn. When the remaining ones have left, the mercenaries cheer, the old track is dismantled section by section, and a portal rises from the floor.
5. Walk through the portal into the night market: the same town at night, laid out on the real room, with the real furniture replaced by crates, stalls and barrels. Spend the coins from the wagon on mercenaries and wands.
6. Walk back out. A new track grows from the train along a different route, and the next level starts.

## What changed since V3

### Enemies and allies (new)

- **Six enemy types**, told apart by their hats: thief (jumps on the wagon and takes one coin), scavenger (only picks coins off the floor), brute (takes three, has a health bar), sprinter, bomber, and a goose that carries a minion in.
- **Pathfinding on the real room.** Minions walk around scanned furniture, jump onto tables, and jump on and off the moving wagon.
- **They come through the walls.** Entrances are computed from the actual damage on each wall; minions come out of the town's doors, windows and roofs and enter through the holes.
- **Mercenaries** (mage, collector, charger) fight for the player. They are now bought in the shop, one payment, no wages. The V3 plan of bribing a beaten mercenary and paying wages at each station was dropped.
- **Enemies never attack the player.** The player has no health bar; the only way to lose is to have the wagon emptied.

### Player input (changed)

- **Hand-gesture spell casting was replaced with controllers and wands.** A wand is held with grip; trigger fires a fireball, holding it charges a beam (1.2 s charge, haptics grow with the charge). A released wand floats in place and shows an outline through obstacles so it can be found again.
- **A second wand (wind)** knocks minions down in a cone. It is sold in the shop.
- **Bare hands** grab, throw and punch minions and pick up coins. Both hands work the same way.

### The world outside the walls (new)

- The space behind a broken wall is a low-poly **desert town**, centred on the room and placed on the real floor height.
- The **train driver** is a character with a uniform and cap, who reacts to the run (for example, looks back when a thief boards).

### Level end, shop and next level (new)

- **Fixed-length level.** The train speed is derived from the track length, so every room gives the same pacing.
- **Level wrap-up**: spawning stops at the finish, the level ends when the last enemy is gone (20 s limit), then a cheer and the portal.
- **Portal placement** samples the room for a spot with free space in front of and behind the door.
- **Night market.** Through the door frame the player sees real night (different light, fog and ambient) while the town seen through the wall holes stays in daylight. The worlds switch when the doorway fills the view, so there is no pop when stepping through. From inside the market, looking back through the door shows the real room with its broken walls.
- **Buying.** Each item sits in a red sphere bound by chains with a price lock. Hold a hand inside it to pay: coins fly from the wagon's total to the merchant, the chains and sphere shrink away, and the mercenary hops off the counter or the wand floats free. Prices are fixed for one visit and rise on the next; sold items are not restocked during a visit.
- **Coin HUD** in the top-left of the view, shown from the finish until 5 s after leaving the market.
- **New track every level.** The old track is taken apart from the start, keeping a stub under the train. The next route is planned on a background thread while the player is shopping (about 0.5 s on Swan), and the new track grows from the train when the player returns.

### Animation and polish

- Four extra idle and five extra victory animations for minions, retargeted from Mixamo.
- The station bucket visibly holds coins before pouring and is empty afterwards.
- The run only starts once the player has looked at the train, so nothing happens behind the player's back.

## Performance on Swan

Frame time measured on device with the night market in (build `dcc0f965`, development build):

| Situation | Frame time |
|---|---|
| In the room, walls broken, town visible | 12.7–14.0 ms |
| Portal open (both times of day drawn) | 13.1–14.1 ms |
| Inside the night market | 11.1 ms |

The room is above the 11.1 ms needed for 90 Hz. I have not profiled where the extra time goes yet. APK size is 137 MB (V3: 135 MB).

## Known issues and what is not done

- **Not in yet:** the five-level run structure with a final settlement, saving between sessions, the big enemy wave at stations, and placing bought items by hand.
- **Coins:** the wagon is refilled to its starting amount at each new level instead of carrying over what was left.
- **Balance is untuned.** Enemy numbers, prices (mercenary 20, wand 30) and level length are first guesses.
- **Objects the room scan did not label** are invisible in the night market (only labelled furniture gets a stand-in).
- **Things behind the door frame that belong to the room** are lit as "this side", so a room object seen through the door from the market can look slightly too dark.
- Tested in one room only.

## Next (until the final submission on Nov 29)

1. Five-level structure, settlement and persistent wallet.
2. Station waves and a difficulty curve across levels.
3. Frame time in the room back to 11.1 ms.
4. A second and third test room; balance pass.
