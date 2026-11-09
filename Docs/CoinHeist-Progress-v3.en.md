# Call Me Merlin MR: Coin Mine Cart — Progress Report v3

> Date: 2026-11-09 | Branch: `feature/pico-swan` | Latest commit: `781b65a8` (11-08)
> This is the English edition of `CoinHeist-Progress-v3.md`. The document has two parts: **Part 1 is the updated game design** (kept in sync with `CoinHeist-GameDesign.md` and revised to match what has been implemented); **Part 2 is the project progress**.
> Images: `video-*` come from a Swan on-device screen recording (`ScreenRecording_2026.11.09-09.39.47-AM.mp4`, pulled from the headset with adb); `unity-*` are Unity editor renders; `concept-*` are design concepts generated with Codex. All are in [progress-v3/](progress-v3/).

## Part 1: Game Design (updated 2026-11-09)

### 1. One-Sentence Overview

At the start of a run, the game generates a rail track from your real room: it goes around cabinets and, where needed, puts up bridge piers to cross a desk. A mine cart loaded with coins rolls slowly along the track toward the end. A horde of greedy party minions smash through the real walls, jump onto the cart and steal coins. You knock them off with hand-gesture magic; a mercenary that has been beaten down can be bought off with coins, so it defects and guards the cart for you. When the cart reaches the end, you keep whatever coins are left on it and spend them on items in the meta shop; if the cart is emptied along the way, you lose.

### 2. Decisions Made

| Topic | Decision | Source |
|---|---|---|
| Genre | Single-player MR escort tower defense, referencing the wall-breaking feel of Quest 3 *First Encounters* and the escort mode of Overwatch | User, 2026-11-05 |
| Object to protect | A coin mine cart moving along a procedural rail track | User, 2026-11-05 |
| Starting coins | **The cart starts empty**; coins are tipped into the cart at the two coin-loading stations along the way | User, 2026-11-06 |
| Stations | Start and finish use the same black-and-white checkered gate; there are 2 coin-loading stations in between, each a tall gantry with a tipping bucket, **both spanning the track**; the lowest point of the bucket is above the highest point of the train, and once the train stops the bucket tips automatically to pour in coins | User, 2026-11-06 |
| Track rules | Whole room, openings allowed, raising allowed for bridges, slope ≤ 25°, centerline ≥ 1.2 m from walls, start and finish at opposite ends of the room | User, 2026-11-08 |
| Coin presentation | The coins in the cart are a procedural coin heap (coins only); when hovered, a coin floats up and grows; a hand pinch picks it up; a minion steals 1 coin at a time; a dropped coin bounces a few times and is then absorbed, and if the cart is full it is still absorbed | User, 2026-11-08 |
| End condition | The run is settled as soon as the cart reaches the finish; all coins left on the cart are kept | User, 2026-11-05 |
| Failure condition | The run fails immediately when the coins on the cart are stolen to zero | User, 2026-11-05 |
| Mid-route stations | Used to create difficulty peaks: the train stops for a **fixed duration** while a big wave of minions arrives (like the flag waves in Plants vs. Zombies) | User, 2026-11-05 |
| Track | Variable height, so it can cross desks and other furniture; bridge piers **stand directly on top of the furniture** | User, 2026-11-05 |
| Safe zone | **None.** Any minion that reaches the vicinity of the cart can jump on, bridges included | User, 2026-11-05 |
| Enemy goal | Only steal coins; **do not attack the player** | User, 2026-11-05 |
| Defense method | No defense towers; instead, recruit minions by paying coins | User, 2026-11-05 |
| Recruit trigger | A + C combined: only "mercenary" minions can be recruited, and only after being beaten down | User, 2026-11-05 |
| Ally upkeep | Wages are paid periodically; an ally that is not paid enters the Lose animation state (strike) | User, 2026-11-05 |
| Meta layer | Coins carried out are spent on extra items in the meta shop | User, 2026-11-05 |
| Run length | About 5 minutes | User, 2026-11-05 |
| Rail art | Low-poly modules made in-house | User, 2026-11-05 |
| Character art | Pack_PartyCharacters (30 hats + a default character) | User, 2026-11-05 |
| Before the first station | The cart is empty, so no thieves appear; this stretch is a tutorial. The first wave arrives when the first coin-loading station pours its coins | User, 2026-11-09 |
| Minion types | A "scavenger" (only picks up coins from the ground) is added to the original 9 categories; "steals 1 coin" applies to the ordinary thief only, the brute still steals 3 and is visibly larger | User, 2026-11-09 |
| Friend or foe | An ally's body is recolored to a uniform **blue** and has a blue ring under its feet; the hat tells you its category | User, 2026-11-09 |
| Health bars | Only the brute and mercenaries have health bars; other minions rely on hit feedback | User, 2026-11-09 |
| Platform | PICO Swan, passthrough MR, target 90 Hz | Already in place |

### 3. Core Loop

```
Meta shop (buy items)
  → Start of run: scan the room → generate the track → player confirms (can drag to adjust)
  → Departure: the empty cart leaves the start gate and moves along the track
      ├─ Between stations: scattered small groups of minions; pick up coins, recruit
      ├─ Mid-route station (also a coin-loading station): slow into the station → fixed-duration stop → bucket tips coins + big wave of minions → pay wages → depart
      └─ Cart sway: curves and downhill sections shake coins loose, and you have to rush over to pick them up
  → Reach the finish: coins on the cart × settlement multiplier → carried back to the meta layer
  → Coins on the cart reach zero mid-route: failure; all of this run's coins are lost (meta-shop items are kept)
```

The tension comes from three places (coins are loaded onto the cart from the stations, so the cart holds little money early on and gets more valuable later): recruiting and wages are paid from the money on the cart, which directly reduces what you can take away in the end; before a station's big wave arrives, you have to judge whether you have enough allies and enough money; and the less money on the cart, the closer you are to failure.

### 4. Structure of a Run

#### 4.1 Time and Cart Speed

A run targets about 5 minutes. **The duration is fixed and the cart speed varies with track length.** This way the pacing of every run is the same no matter how big the room is:

```
cart speed = total track length / (300 s − total station stop time)
```

For example, with a 15 m track and two stations that each stop for 25 seconds, the travel time is 250 seconds and the cart speed is about 6 cm/s, which the player can keep up with just by walking.

#### 4.2 The Track Is the Progress Bar

Before departure, the whole track, the station flags and the finish are already in the scene. The player can see from the start where the hard fights will be, so no separate progress UI is needed.

#### 4.3 Pacing

| Phase | Content |
|---|---|
| Start to station 1 | **Tutorial stretch**: the cart is empty and there is nothing to steal, so no thieves appear. The player practices drawing magic circles, casting and wall-breaking; a few target minions that do not steal can be placed |
| About 5 seconds before entering a station | The cart slows down, a horn sounds, the station flag rises, and the holes in the wall light up to show where minions will appear |
| Station 1 stop (25 seconds) | The bucket pours coins and the **first wave** of minions arrives; the cart stops completely; 2–3 new holes are smashed in the walls and a big wave of minions rushes in from all directions at once; wages are paid on arrival |
| Station 1 to station 2 | Both the frequency and the variety of scattered minions increase |
| Station 2 stop (25 seconds) | An even bigger wave |
| Station 2 to the finish | Final sprint; a small extra wave is added when the last 10% of the route begins |
| Reach the finish | Settlement |

**The stop duration is fixed**: when time is up the cart departs, and any minions not yet defeated keep chasing it. Minions not cleared between stations carry their pressure into the next stretch.

#### 4.4 Station Placement

The mid-route stations are the two coin-loading stations, placed in proportion to the track length, by default at 40% and 75%, at least 1.5 m apart. The positions are searched for both stations together, and every station must satisfy the following:

- It is on a ground segment, not on a bridge;
- The four posts of the gantry do not land on furniture or obstacles, the gantry width spans the whole track (the lateral offset of the track centerline stays within the inner half-width − 0.28 m), and it does not touch the walls;
- The surroundings are relatively open, leaving room for a big wave of minions to rush in.

The start gate and the finish gate are placed on straight segments at the two ends of the track, and must pass the same checks.

**Coin-loading station sequence**: the train stops under the tipping bucket → the bucket and its lever tip over together (about 0.7 s) → coins are thrown into the wagon one by one (20 per station, about 1.6 s) → the bucket tips back (about 0.9 s) → the train waits about 2.5 s more and departs. (Currently the stop is only long enough to pour the coins, about 6 s; when the big wave is built, it will become a fixed 25 s per §4.3, with the pouring taking place within it.) Each coin follows a parabola aimed at a random point of the wagon opening; about 15% are deliberately aimed at the wagon rim, so they bounce out or land on the floor, which means most coins get loaded and a few are scattered outside (target: more than 80% end up in the cart).

![Coin-loading station design concept (generated with Codex, modeled from this)](progress-v3/concept-coin-loading-station-v2.jpg)

### 5. Mine Cart and Coins

#### 5.1 The Mine Cart

- It starts empty, and each of the two coin-loading stations pours in 20 coins (meta items can add more). The wagon contains a coin heap that grows and shrinks with the count, and the exact number is shown above the cart.
- The cart has 3 passenger slots, so at most 3 minions can stand on it at the same time; enemies and allies both take passenger slots.
- Recruited allies can stand on the cart as guards (see §7).

#### 5.2 Cart Sway and Dropped Coins

- The cart sways only on **curves and downhill sections**, with no random shaking, so the player can anticipate it.
- There is a 1-second warning before a sway: the cart creaks and the body shakes slightly.
- Each sway drops 1–3 coins, which fall onto the floor or a desk as rigid bodies.

#### 5.3 Where Coins Come From and Go

| Direction | Method | Notes |
|---|---|---|
| Income | Coin-loading station | Each station pours 20 coins, about 85–90% of which land in the cart; the rest are scattered outside and can be pinched back |
| Income | Defeat a carrier | When a carrier is defeated, all the coins it carries drop on the ground |
| Income | Defeat an empty-handed minion | Small chance to drop (about 15%); rare minions with a crown always drop, and drop a lot |
| Expense | Stolen | A carrier runs out through a hole in the wall, and the coins it carries are lost permanently |
| Expense | Coins dropped by cart sway and not picked back up | After 15 seconds, nearby minions casually pick up the coins on the ground |
| Expense | Recruiting | One-time cost |
| Expense | Wages | Settled at each station |

**Picking coins back up from the ground**: the player walks over and pinches them with a hand, then throws them back into the cart (the hand's velocity is applied on release); or a collector ally picks them up and brings them back.

#### 5.4 Interaction Between the Coin Heap, Hands and Minions

The money on the cart is the number of coins in the coin heap. The coin heap is a procedural model (height-map stacking, 1 cm per cell, about 240 coins visible, costing only 1 draw call); only coins that are picked up, poured out or scattered become real objects (with rigid bodies and colliders, drawn from an object pool, with an on-screen cap of 150).

| Situation | Behavior |
|---|---|
| A hand approaches (within 7 cm) the topmost coin | That coin in the heap is hidden, and in its place appears a stand-in coin that floats up, grows by 1.3x, bobs gently up and down and rotates slowly |
| Thumb and index finger pinch (within 2.2 cm, release threshold 4 cm) | The coin is picked up (the stand-in directly becomes the coin in the hand) and the coin count on the cart goes down by 1; only a coin with no other coin on top of it can be taken |
| Release | Thrown at the hand's velocity over the last 0.1 seconds (×1.1) |
| Thrown back into the wagon, or poured in by a coin-loading station | Bounces a few times and rolls a bit on the heap, then is absorbed into the heap once it slows down, count +1; if the cart is full it is still absorbed |
| Lands on the ground outside the cart | Becomes a scattered coin, which flashes for the last 2 seconds of its 20 seconds and then disappears; the player and minions can both pick it up |
| A minion steals a coin | First "reserves" the topmost coin (so nobody else can take it), takes it after jumping on the cart, count −1; if interrupted, the reservation is cancelled |
| The cart is hit, or a bomb explodes | n coins are spilled from the top of the heap, fly out and become real coins |
| A hand is holding a coin, or is aimed at a coin that can be picked up | That hand does not trigger spells, so that pinching a coin does not cast a spell by mistake |

![Hover: the topmost coin floats up and grows (editor render)](progress-v3/unity-05-coin-heap-hover.png)

### 6. Enemies

#### 6.1 Behavior

Enemies do not attack the player; they do only one thing: steal money.

1. **Break through the wall**: smash a hole at a random spot in a real wall (reusing `BreakableWall` and Gaussian damage). The hole remains, and later minions preferentially come in through existing holes, to avoid turning the wall into a sieve; a station's big wave smashes extra new holes.
2. **Chase the cart**: run on the ground toward a take-off point near the cart (see §10.3).
3. **Jump onto the cart**: take off and land on a passenger slot of the cart. This is the same whether the cart is on the ground or on a bridge; **there is no safe zone**.
4. **Take the money**: stay on the cart for about 1 second and take coins (1 for an ordinary minion, 3 for a Viking).
5. **Jump off and escape**: jump to the ground outside the track and run to the nearest hole in the wall; getting out counts as having stolen the coins.

When the player hits a minion on the cart, it is knocked off the cart, and the coins it carries drop on the ground. When the player hits a minion on the ground, it is knocked back and briefly stunned.

#### 6.2 Hat Categories

A selection of the 30 hats is first split into several categories. Hats in the same category behave the same and differ only in appearance. The principle of the classification is that you can tell what a minion is just by looking at its hat:

| Category | Hats (candidates) | As an enemy | Recruitable | After recruiting |
|---|---|---|---|---|
| Ordinary thief | default, party hat, hat, hair, egg, pineapple, etc. | Steals 1 coin, medium speed, low health | No | — |
| Sprinter | traffic cone | Runs fast, even lower health, steals 1 coin | No | — |
| Brute | viking helmet | Slow, thick health, steals 3 coins at a time, and the cart shakes when it jumps on; **visibly larger** (about 0.2x, ordinary minions are 0.14x), has a health bar | No | — |
| Scavenger | (to be chosen, e.g. egg or pineapple) | Does not board; only picks up coins lying on the ground (spilled at a station, thrown wide by the player, or blown out), and runs for a hole in the wall after grabbing 1 coin | No | — |
| Rare pigeon | king crown, party crown | Does not steal; runs around the room and flees after a few seconds; always drops a big pile when defeated | No | — |
| Bomber | bandage | Does not board; from 2–3 m away it throws a bomb into the wagon, blowing coins out for other minions to pick up (see §6.5) | No (tentative) | — |
| **Mercenary: Guard** | soldier hat | Ordinary thief | **Yes** | Stands on the cart and pushes off enemies that jump on |
| **Mercenary: Charger** | fireman hat | A slightly tougher thief | **Yes** | Charges on the ground at the nearest carrier and knocks it down |
| **Mercenary: Mage** | witch hat | Ordinary thief | **Yes** | Follows the cart and fires small fireballs at intervals (reusing the Projectile effect) |
| **Mercenary: Collector** | cowboy hat | Ordinary thief | **Yes** | Picks up coins from the ground and brings them back to the cart |

All four mercenary types wear a **blue sash** while they are enemies, meaning "this one can be bought" (see §7.1), and have a health bar (see §6.6).

Build order: ordinary thief (get boarding, stealing and escaping working) -> guard (recruiting) -> scavenger (only needs pathfinding and pickup, and uses the loose coins that already exist) -> brute and sprinter (mostly number changes) -> bomber (the most expensive, so last). The rare pigeon, charger and mage belong to the extension stage. The MVP builds only the two categories "ordinary thief" and "mercenary: guard".

#### 6.3 Draft Numbers (to be tuned in playtesting)

| Category | Health | Speed (m/s) | Coins stolen |
|---|---|---|---|
| Ordinary thief | 20 | 1.2 | 1 |
| Sprinter | 12 | 2.2 | 1 |
| Brute | 60 | 0.7 | 3 |
| Scavenger | 15 | 1.5 | Ground coins only, 1 at a time |
| Rare pigeon | 30 | 1.8 | — |
| Bomber | 20 | 1.0 | — (each explosion blows out 3–6 coins) |
| Mercenary | 30 | 1.2 | 1 |

The damage of the existing spells (Projectile, Blast, Beam) is calibrated so that "one Projectile defeats an ordinary thief".

#### 6.4 Spell Control Effects

Besides damage, each element carries a control effect. For how these effects affect pathfinding, see §10.4.

| Element | Effect (draft) |
|---|---|
| Water | Slows by 50% for 3 seconds |
| Earth | Stuns for 1.5 seconds |
| Wind | Knocks back 1.5 m; if it hits a minion on the cart, it blows the minion straight off the cart |
| Fire | Damage over time |

Element counters (certain hats being weak to certain elements) are an extension and not part of the MVP.

#### 6.5 Bomber

Every other minion has to jump onto the cart to steal money, but the bomber can threaten the cart from 2–3 m away: it blows coins out onto the ground, creating chances for other minions to pick them up. It does not steal money itself; the real loss comes from the coins that are picked up afterward.

**Flow of a single bomb throw:**

1. **Approach**: it runs to a spot 2–3 m from the cart and stops. It does not jump on the cart and does not take a passenger slot.
2. **Ignition warning (about 1 second)**: the bomb in its hand sparks and hisses, and a red parabola pointing at the cart appears on the ground. This is the first reaction window.
3. **Throw**: the bomb flies along the parabola into the wagon.
4. **Fuse (about 1.5 seconds)**: the bomb smokes inside the wagon. This is the second reaction window.
5. **Explosion**: 3–6 coins are blown off the surface of the coin heap and land on the ground 1–2.5 m around the cart; minions standing on the cart (enemies and allies alike) are blown off.
6. **Pick up the money**: nearby minions rush over to pick it up, and the bomber goes for it too. Afterward it takes another bomb and repeats the flow above, with an interval of about 8 seconds between bombs.

**Player responses:**

| Timing | Response | Result |
|---|---|---|
| Around ignition | Defeat the bomber | The bomb drops on the spot and explodes, hitting the minions next to it. The player can deliberately wait for minions to bunch up before hitting it |
| Bomb in the air | Hit the bomb with a Projectile | Detonates in midair without harming the coins |
| Bomb in the air | Blow it off course with Wind | It lands elsewhere and explodes there |
| Bomb in the wagon | Douse the fuse with Water | It becomes a dud |
| Bomb in the wagon | **Pinch the bomb out with your hand and throw it back** | Thrown at a crowd of minions, it blows them away. This is the core experience of the bomber |
| Prevention in advance | Cover the cart with a Shield | The bomb is deflected and explodes outside the shield |

**Combination**: it suits being put into a station's big wave together with sprinters (traffic cones). The bomber first blows the coins loose, then the sprinters rush in to sweep up the money on the ground, which gives the big wave's threat some layers.

**Tentative rules** (my suggestions, pending user confirmation, see §14):
- The explosion also blows allies off the cart, but does not damage them;
- Bombs do not break walls;
- The bomber is not made into a mercenary for now, because it overlaps with the mage's role.

#### 6.6 Health Bars and Hit Feedback

**Only the brute and mercenaries have health bars.** Other minions do not.

- Ordinary minions have little health (an ordinary thief has 20 and falls in one or two hits), so a bar would vanish as soon as it appeared; with up to 15 minions on screen, a bar on each would clutter the real room. They rely on hit feedback: a white flash and knockback when hit, and a wobbling walk when nearly down.
- The **brute** (60 health) takes several hits, so the player needs to see how much is left.
- **Mercenaries** must have one: recruiting requires bringing a mercenary below 30% so it is stunned, and further hits kill it. Its bar has **a tick at 30%** so the player knows when to stop.

A health bar is shown only for a few seconds after a hit and is hidden otherwise; it always faces the player, and its width follows the minion's size. It disappears once the mercenary is recruited.

### 7. Recruiting

#### 7.1 Flow

1. A mercenary wears a **blue sash** (a uniform visual marker, in the same blue as allies), so the player can tell at a glance that "this one can become mine". A small badge on the hat is not used because it is unreadable on a minion about 25 cm tall.
2. When a mercenary's health drops below 30%, it is not defeated but enters a **dazed** state: it sits on the ground (the fall animation plays and stops on its last frame), with a coin icon and the price above its head, for 4 seconds.
3. While it is dazed, the player points a hand at it and pinches (reusing the existing pointing ray), confirms payment, and the recruit succeeds.
4. If the daze ends before it has been recruited: the mercenary stands back up and keeps stealing, and recovers a small amount of health. Hitting it again afterward defeats it normally and it will not enter the daze again. **Each mercenary gets only one recruiting chance.**
5. If the player keeps attacking it during the daze, it is defeated and drops loot like an ordinary enemy.

#### 7.2 Price

- The base price is 5 coins, plus 3 coins for each ally already on the roster (so 5 / 8 / 11 in turn).
- The ally cap is 3, which meta items can raise to 4. When the cap is reached, a dazed mercenary shows "Full" above its head and cannot be recruited.
- If there is not enough money on the cart, the price is shown in red and recruiting is not allowed. After paying, at least 1 coin must remain on the cart; recruiting cannot spend all the money on the cart.

#### 7.3 Identifying Allies

Right after recruiting, three things are done so the player can tell friend from foe in the melee:

1. **Recolor**: the body is changed to a uniform **blue** (using a `MaterialPropertyBlock`). Gold is not used because it would blend in with the coins; enemies keep the asset pack's original varied colors.
2. **Ring under the feet**: a blue ring lies flat on the floor and follows the ally. The player stands and looks down, so the ring reads best from above and stays visible even when furniture hides half of the minion. Enemies have no ring.
3. **The hat stays**: color answers "is it mine", the hat answers "what does it do" (guard, collector and so on).
4. **Recruit animation**: the Win animation plays, a ring of coin effects bursts out, with a sound effect.

| State | Body | Under the feet | Other |
|---|---|---|---|
| Enemy | Original colors | None | — |
| Recruitable mercenary (still an enemy) | Original colors + blue sash | None | Health bar with a tick at 30% |
| Ally | Blue | Blue ring | — |
| Ally on strike | Gray | Gray ring | Lose animation, gray exclamation mark |

A small overhead icon is not used as the main identifier: a minion is only about 25 cm tall, and a small icon cannot be read from 2 m away.

#### 7.4 Allies Are Not Hit by Spells

Allies are placed on a separate `Ally` layer. `SpellLayers.SpellHitMask` excludes this layer, so the aiming ray, projectiles and Blast area cannot hit allies.

### 8. Wages and Strikes

#### 8.1 Paying Wages

- **Each time the cart reaches a station**, a wage payment is made to each ally from the money on the cart (for example 3 coins each), and the deducted number floats above the cart.
- If there is not enough money to pay everyone, wages are paid in recruiting order, and the allies who cannot be paid go on **strike**.
- Wages are paid on arrival, before the big wave, so the economic decisions are concentrated just before the difficulty peak: should I recruit one more at this station? Is there enough money for wages?

#### 8.2 Strikes

- A striking ally plays the Lose animation in a loop on the spot, its body and the ring under its feet both turn gray, a gray exclamation mark appears above its head, and it does no work. If it was standing on the cart, it jumps off.
- A striking ally **does not receive wages** but **still counts toward the ally cap**.
- The player can point at a striking ally and pinch at any time to pay the back wages and get it back to work.
- If it stays on strike for two consecutive stations without back pay: it takes off its sash, returns to its original color and runs out through the nearest hole in the wall, freeing up the slot.

This makes paying wages a decision worth considering, rather than just an automatic deduction. When money is tight, the player can deliberately let an ally strike for a while and pay it later once more has been earned.

#### 8.3 Open: Whether to Have Them "Defect"

Another option is that allies who have been on strike for two full stations do not leave but **turn back into enemies**, jumping straight onto the cart to steal money. The penalty is heavier and the drama stronger, but it would make players feel cheated. The suggestion is to use "leave" for the MVP and decide whether to change it after playtesting.

### 9. Player Abilities

This reuses the existing hand-gesture magic system of Call Me Merlin: draw a shape to choose an element (Earth / Fire / Water / Wind), then use a gesture to cast Projectile, Blast, Beam or Shield.

| Spell | Use |
|---|---|
| Projectile | Single-target elimination, the main weapon |
| Blast | Area knockback, good for clearing the area around the cart during a station's big wave |
| Beam | Sustained damage, for fighting brutes |
| Shield | Originally used to block the opponent's spells, which becomes useless once enemies stop attacking the player. The suggestion is to change it to **cover the cart**: minions cannot jump on for a few seconds, with a long cooldown, saved for a station's big wave |

Two new hand interactions are added:

- **Pinch up a coin**: when a hand approaches a coin on the ground it snaps to it automatically, and after a pinch the coin flies back to the cart.
- **Point-and-pinch**: used for recruiting and paying back wages, reusing the existing ray and pinch detection.

### 10. Technical Approach

#### 10.1 Track Generation

**Input:**
- Floor polygon and walls: already in `RoomWalls`.
- Furniture Box3D: `RoomWalls.cs:212` already reads it, but all of it is currently skipped and nothing is generated from it.
- The position where the player stands at the start of the run.

**Step 1: distance field.** Rasterize the floor polygon, walls and furniture on a 5 cm grid, and use an exact Euclidean distance transform to get two fields, "distance from walls" and "distance from furniture". Walkable margin = min(distance from walls − 1.2 m, distance from furniture − 0.8 m), followed by one morphological opening with a radius of 0.4 m to remove channels that are too narrow. Each cell also records its support-surface height: 0 for the floor, and the top-surface height of the furniture within the furniture's projected footprint.

**Step 2: planar route.** Furniture is classified by height:
- Furniture lower than about 1.2 m (desks, beds, sofas, coffee tables) **can be crossed**, but at a cost, computed from the climb height;
- Taller furniture (cabinets, bookshelves) can only be bypassed; anything taller than 1.0 m that hangs in the air is ignored.

Use marching squares to extract the isocontour of the margin field and take the longest closed loop (going around the inside of the room, with curtains that hang down to the floor treated as walls), covering the whole scan area without dividing it into zones. The start and finish are **at opposite ends of the room**, not joined end to end: pick two points on the loop that are at least 3 m apart in straight-line distance and have enough flat ground before and after, which splits the loop into two arcs, and keep the arc with the larger score of "arc length − elevated length + 2 × straight-line distance between start and finish"; the start is the end nearer the player's starting position. Crossable furniture is first treated as nonexistent; if there is more than 1 bridge, or a single bridge (ramps included) is longer than 7 m, each time the tallest desk (together with the monitor on it) is changed to bypass-only and the route is replanned. (Settled by the user on 2026-11-08: whole room, openings, raising allowed, slope 25°, 1.2 m from walls, start and finish separated. Implementation is in `Assets/Scripts/Train/Track/TrackPlanner.cs`; planning runs directly on the device, about 80 ms on real hardware.)

**Step 3: smoothing.** The isocontour is first simplified (tolerance 6 cm), then straightened with an elastic band (Taubin smoothing, up to 400 iterations, allowed to move up to 15 cm off the isocontour), and finally resampled with Catmull-Rom every 2.5 cm; the minimum turning radius is 0.25 m, to make sure the train can get around.

**Step 4: height profile.** Sample every 2.5 cm along the route. On the ground the required height is 0; above furniture it is the highest furniture top surface within the track width plus 0.1 m (the underside of the sleepers). First dilate the sections that need raising a little, then apply the slope limit: one sweep from front to back and another from back to front, to guarantee the slope does not exceed 25°; two raised sections less than 0.6 m apart are merged into one. This step automatically generates the uphill and downhill ramps before and after the furniture, and it only ever raises the track, never lets it run into the furniture. Finally, smooth once more to remove sharp corners.

**Step 5: bridge piers.** When the track is more than about 0.1 m above the support surface below, a bridge pier is placed every 0.6 m or so, extending all the way down to the support surface below:
- Floor below: it stands on the floor.
- Furniture below: it **stands directly on top of the furniture**, without going through the desktop.

This avoids the visual break of virtual piers "passing through" a real desktop. Piers less than 5 cm from the edge of a piece of furniture are moved away, to avoid being half in the air.

**Step 6: mesh generation.** No Splines package is used: `RoomTrackGenerator` extrudes the rails along the sample points, lays out the sleepers, adds stringers and trestle-style piers on elevated sections and a buffer stop at each end, and the whole track is a single mesh (13.6 m is about 7.9k triangles). The train moves by arc length, and the front and rear axles of each car are placed on the track independently (`TrackRunner`); stopping at a specified position and staying for a specified duration before departing are supported.

**Step 7: player confirmation.** After generation there is a confirmation step in which the player can pinch and drag control points to avoid furniture the system does not know about (chairs and boxes not marked in the PICO room setup); the train departs only after confirmation.

**Fallback (not done):** when the room is too small or too cluttered and the generated track is shorter than 6 m, switch to a preset ring or spiral elevated track.

The figure below shows the planning result for one room (top view): green is the on-ground sections, orange and red are the raised sections, the red dot is the start, the green dot is the finish, and the brown blocks are furniture.

![Track plan, top view](progress-v3/unity-02-track-plan.png)

**Still to add:** generate colliders for the furniture from Box3D, so that coins falling from the bridge can land on the desktop (the editor tests use a single floor collider).

#### 10.2 Development Method: Room Snapshot

Right now every test requires putting on the headset, so iterating on the generation algorithm would be slow. So first, on the device, **export the room data that `RoomWalls` reads (floor, walls, furniture) as a JSON snapshot**, pull it back to the Mac, and use the snapshot in the editor to debug track generation over and over, then move it to the real device once it works. Along the way, scan several different rooms and turn them into test samples. (Done: `RoomWalls.RoomSnapshot`, the `RoomTrackLab` scene in the editor reads the snapshot for debugging, and the real device uses live data directly.)

#### 10.3 Minion Pathfinding

**Pathfinding on the ground only.** Minions do not walk on desktops or on the track, so there is only one pathfinding case.

**Target: the take-off point.** The take-off point is the reachable ground cell nearest to the cart's current position. When the cart is on the ground it is right next to the cart; when the cart is on a desktop it is at the edge of the desk. The minion jumps straight from the take-off point onto the cart, no matter how high the cart is.

**No need to compute an intercept point.** The cart moves at only about 6 cm/s and a minion runs at 1.2 m/s, 20 times faster, so simply chasing the take-off point near the cart's current position is enough, updated every 0.5 seconds.

**Algorithm:** run A* on the occupancy grid. At 10 cm per cell the room is about 2000 cells, and a single A* run takes far less than 0.1 ms. 15 minions each replan once every 0.5 seconds, staggered in time, so the cost is negligible. Minions use simple mutual pushing for local avoidance. If it gets too crowded later, consider switching to a NavMesh baked at runtime.

#### 10.4 Control Effects and Pathfinding

Pathfinding is split into two layers, and control effects affect only the lower one:

| Layer | Responsibility | Affected by control effects |
|---|---|---|
| Planning layer | Compute waypoints with A* every 0.5 seconds | Not affected; replans as usual |
| Movement layer | Move along waypoints, avoid others, play animation | Slow: speed is multiplied by a factor. Stun or freeze: movement is paused. Knockback: pushed away by displacement |

- **Slow**: it only walks slower, and the next replan corrects it automatically.
- **Stun**: the movement layer pauses and the planning layer replans as usual. On waking up it immediately gets the latest path and keeps going.
- **Knockback**: the displacement is collision-checked in the occupancy grid and stops when it hits furniture or a wall, so the minion is never pushed into furniture. A replan is done right after the knockback ends.
- **Hit while on the cart**: knocked off the cart, coins drop, and it replans after landing.

#### 10.5 Jumping on the Cart: Script-Controlled, Not Physics

Jumping onto a moving platform with a rigid body is bound to go wrong, so the whole jump is done with a scripted animation:

1. 3 passenger slots (empty objects) are preset on the cart.
2. When a minion reaches the take-off point, the cart is within jumping range (within 1.0 m horizontally) and there is a free slot, the Jump animation plays and the minion is interpolated along a parabola to the passenger slot. The end point of the interpolation is **recomputed every frame from the cart's current position**, so it lands accurately even though the cart is moving. After landing, the minion is parented to the cart.
3. It stays on the cart for about 1 second to take coins, then jumps off toward the outside of the track onto the ground (again by interpolation), and runs to the nearest hole in the wall.
4. When hit, it lands on the ground along a parabola in the knockback direction, landing early if it hits a wall or furniture.

#### 10.6 Bombs and Physical Coins

**Throwing**: no rigid body is used. As with jumping on the cart, it is a scripted interpolation along a parabola, the end point is a spot in the wagon, and it is recomputed every frame from the cart's current position. After it lands in the wagon, the bomb is parented to the cart. Only when it is blown off course by Wind or thrown out by the player does it switch to a rigid body.

**How coins fly out in an explosion**: the coin heap in the cart is purely visual and not rigid bodies. When the explosion happens:

1. Pick the k coins on the heap surface nearest the bomb (k = 3–6), subtract k from the cart's coin count, and update the heap accordingly;
2. At those positions, take k physical coins (rigid bodies) from the object pool;
3. **Choose the landing spot first, then work backward to the initial velocity**: from the occupancy grid, choose reachable ground cells 1–2.5 m around the cart as landing spots, compute the initial velocity of the parabola that reaches each one, and then hand it to the physics engine.

`AddExplosionForce` with random forces is not used directly, because purely random forces easily blast coins onto the top of a cabinet or get them stuck in furniture gaps where neither minions nor the player can pick them up.

**Physical coins** (already implemented as `Coin`, see §5.4): the collision layer is `Debris`, which collides only with the floor, the wagon, and other debris, and does not block spells; the coins and the wagon share a low-bounce, high-friction physics material, so a coin that lands in the wagon stops. Once it comes to rest after landing it turns into a scattered coin that can be pinched up. Coins dropped by cart sway go through the same logic. The on-screen coin cap is 150, and when it is exceeded the earliest scattered coins are recycled first.

**Pinching the bomb out and throwing it back**: this needs a grab-and-throw hand interaction, where grabbing uses the hand's position and throwing uses the hand's velocity. First check whether PICO's `pico_xr_grab` building block can be used directly with XR Hands; if not, write it ourselves using a pinch plus a moving average of the hand velocity.

**Animation**: the asset pack has no throwing motion. For now use the arm-raise portion of Win plus a procedural arm swing; once Humanoid retargeting is verified, switch to Mixamo's Throw (see §10.10).

#### 10.7 Reused Systems

| System | Existing code | Use in the new gameplay |
|---|---|---|
| Wall-break | `BreakableWall`, `RoomWalls`, `SpellImpact` | When a minion hits a wall it calls `TakeSpellImpact`, with a separate set of parameters for damage and range |
| Wall-hole see-through | `ArenaPortal`, stencil | The arena seen behind the hole in the wall, which is also where minions spawn into the scene |
| Spell hits | `SpellLayers`, `ISpellDamageable` | Minions implement `ISpellDamageable`; a new `Ally` layer is added |
| Gesture magic | `HandInput`, `MagicManager` | Unchanged |

#### 10.8 New Modules

| Module | Responsibility |
|---|---|
| `RoomSnapshot` (done) | Export and read the room snapshot (JSON), shared by the editor and the real device |
| `OccupancyGrid` | Occupancy grid: walkability, support-surface height, A* |
| `TrackPlanner` / `RoomTrackGenerator` (done) | Distance field, planar route, height profile, bridge piers, mesh |
| `TrackStations`, `CoinStation` (done) | Placement of the start/finish gates and the two coin-loading stations, stopping, and pouring coins |
| `WagonCoins`, `CoinPileGenerator`, `Coin`, `CoinGrabber` (done) | Coin count on the cart, procedural coin heap, coins outside the cart, pinch-grab by hand |
| `TrackEditor` | Dragging control points during the start-of-run confirmation |
| `MineCart` (partial, `TrackRunner`) | Moving along the track, stopping at stations; sway and passenger slots not done |
| `PhysicsCoinPool` (already included in `Coin`'s object pool) | Physical coin object pool, on-screen count cap; "work backward from the landing spot to the initial velocity" for bomb explosions not done |
| `Bomb` | Bomb: scripted parabolic throw, fuse, can be shot to detonate / blown off course / doused / grabbed and thrown back, explosion |
| `Minion` | Minion state machine: enter → chase the cart → jump on → take money → jump off → escape; being hit, control effects, daze, knocked down |
| `MinionArchetype` (ScriptableObject) | Numbers for one category of minion, hat list, whether it can be recruited, behavior after recruiting |
| `AllyBehaviour` | Behavior after recruiting: guard, charge, mage, collector |
| `PayrollSystem` | Paying wages, strikes, leaving |
| `RunDirector` | Pacing of a run: scattered spawns, station big waves, spawn point (wall hole) selection, on-screen cap, settlement |
| `MetaProgress` | Meta-layer coins and items, stored as local JSON |

#### 10.9 Performance Budget

Currently the median frame time on Swan is about 12.6 ms, and it has not yet settled at 90 Hz (11.1 ms). New content must not make this number worse:

- **Minions**: about 4k triangles each, with 2–3 SkinnedMeshRenderers. The on-screen cap is 15 (enemies and allies counted together), about 60k triangles and 40 skinned renderers, which needs to be measured.
- **Recoloring**: recruit recoloring uses `MaterialPropertyBlock`, without creating new material instances.
- **Animation**: set the Animator's `cullingMode` to `CullUpdateTransforms`.
- **Object pooling**: minions and coins both use object pools, with no Instantiate during combat.
- **Track**: the whole track is merged into a few static meshes, low-poly, flat color, sharing one material.
- **Model scale**: minions are about 0.14x (the brute about 0.2x), set in the import settings, with no runtime scaling of the skinned meshes.

#### 10.10 Character Skeleton and Animation

A minion has 19 bones in total, named the same as Mixamo's (just without the `mixamorig:` prefix). All the bones Humanoid requires are present; Neck, fingers and toes are missing. It is currently imported as Generic, so to use external motions it has to be changed to Humanoid for retargeting. Whether the 7 Generic animations that come with the asset pack can still be used after switching to Humanoid is **not yet verified**.

Missing motions:

| Needed | Approach |
|---|---|
| Jump on / off the cart | Jump plus a script-controlled parabola |
| Take money | Play the first half of Win on the cart, with the coin flying onto its back |
| Run with money | running moving hat, with the coin bag attached under `Spine2` |
| Hit reaction | Procedural squash and stretch plus knockback |
| Daze | fall stopped on the last frame, with spinning stars above the head |
| Knocked down and vanish | fall, then shrink and disappear, with coins popping out |
| Strike | Lose loop |
| Recruit, victory | Win |
| More natural versions of being launched, stunned, etc. | Use Mixamo motions after switching to Humanoid (needs the user's consent to download) |

### 11. Rail Art (Self-Made Low-Poly)

Low-poly, flat colors, consistent with the cartoon style of the party minions. All modules share one palette texture and one material, which makes batching easier.

| Module | Notes |
|---|---|
| Rail cross-section | A simple cross-section, extruded along the track sample points by `RoomTrackGenerator` |
| Sleeper | A strip of wood, placed at equal intervals along the track |
| Bridge pier | A wooden or masonry post whose height can be stretched (only the middle section is stretched; the top and base stay as they are) |
| Ramp bracket | A diagonal brace, used on uphill and downhill sections |
| Gantry and coin-loading station | Already modeled in Blender: the black-and-white checkered gate (shared by start and finish), and the coin-loading station, a tall gantry with a tipping bucket and lever, spanning the track; raising a flag on arrival is not done |
| Start / finish | The same black-and-white checkered gate (done); the finish is placed in the room, not in front of a hole in the wall |
| Locomotive and mine cart | Done: a small steam train with an open-front cab (the driver is a minion wearing a hat) plus a wooden mine cart, with the wheels and connecting rods turning as it runs; the coin heap is a procedural model |

![Start/finish black-and-white checkered gate design concept](progress-v3/concept-start-finish-gate-v2.jpg)

### 12. Meta Shop

The coins carried out by escaping are used in the meta shop. The shop is placed in the same room as the start of the run (a small stall next to the track start), so no separate scene is needed.

Candidate items (numbers to be decided):

| Item | Effect | Type |
|---|---|---|
| Big mine cart | Starting coins +10 | Permanent |
| Reinforced wall | Wall strength +30%, minions break walls more slowly | Permanent |
| Recruitment order | Ally cap +1 | Permanent |
| Guild contract | Wages −1 | Permanent |
| Magnet gloves | Larger snap range for picking up coins | Permanent |
| Anti-sway axle | Coins dropped by cart sway are halved | Permanent |
| Starting mercenary | The next run opens with a guard ally already on board | One-time |
| Coin rain | The first station of the next run gets an extra +15 coins | One-time |
| Skin | Change the look of the cart, track or allies | Cosmetic |

Saves store only meta-layer coins and purchased items; nothing is saved during a run.

### 13. Milestones

Every milestone must be playable on Swan, with one frame-time measurement to confirm it is no worse than now (median 12.6 ms).

| Milestone | Content | Acceptance criteria | Status (2026-11-09) |
|---|---|---|---|
| **M1 Track** | Room snapshot export; planar route, height profile, bridge piers; block prototypes instead of art; the cart drives to the finish in a fixed duration | In a real room, the track goes around tall furniture and crosses desks, with the piers standing on the desktop without visual breaks; the cart reaches the finish in about 5 minutes | **Done**, verified on the real device; also added wheel animation, locomotive and gates |
| **M2 Stealing** | Ordinary thief (one hat): break through walls, ground A* chase, jump on the cart, take money, jump off, escape; failure condition | Minions come out of the walls, jump onto the cart at any position and steal money, and the run fails once it is emptied | Not started (the coin-side reserve/take interface is ready) |
| **M3 Fighting** | Being hit, knocked off the cart, knocked down, dropping coins; control effects of the four elements; pinching up coins; cart sway | Minion pathfinding does not break under control effects and minions are not pushed into furniture; coins can be picked up and put back on the cart | Partial: pinching, throwing and spilling coins are done; being hit, control effects and cart sway are not |
| **M4 Stations** | Two stations: arrival, fixed-duration stop, big wave; wage payment | A run has two clear difficulty peaks | Partial: the two coin-loading stations are done; the big wave and wage payment are not |
| **M5 Recruiting** | Guard mercenary, daze, recruiting, recoloring, `Ally` layer, strikes | A beaten-down mercenary can be recruited for money, and allies can push enemies off the cart; unpaid wages cause a strike | Not started |
| **M6 Meta layer** | Meta shop, 3–4 items, local save; dragging control points during track confirmation | Settled coins can buy items that take effect in the next run | Not started |
| M7 Extensions | The remaining minion categories (including the bomber: bomb throwing, explosions that blow out coins, grab and throw back), new use of Shield, self-made rail art, polish | Follow the 5-star polish checklist; every response to the bomber works on the real device | Not started |

**M1–M5 are the minimum version that can be submitted.** M1 carries the greatest risk and best tests whether the idea holds up, so it was done first.

### 14. Open Questions

1. The **Vibe Lab deadline** and this project's target star rating. This decides whether the MVP goes up to M5 or M7.
2. **Shield**: change it to cover the cart (the current plan), or some other use?
3. **Whether enemies touch allies**: the current design is that nobody touches anyone, and the only cost to allies is wages. Brutes could also be made to knock allies off the cart.
4. **Allies who are unpaid for two full stations**: leave (the current plan), or defect and turn back into enemies (§8.3)?
5. **Game title**: keep calling it Call Me Merlin, or rename it? This document tentatively calls it "Coin Mine Cart".
6. ~~Start and finish~~: decided; both ends are black-and-white checkered gates in the room (2026-11-06).
7. **Bomber** (§6.5): do we build "pinch the bomb out and throw it back"? Does the explosion blow allies off the cart? Can bombs break walls? Should it be made a mercenary? The current document is written following the suggestions: build grab-and-throw-back; blow them off the cart but do not damage them; no wall-breaking; not a mercenary.
8. The leftover wall-generation issues from before: whether to truncate the long wall that sticks out 0.51 m above the ceiling, whether to cull the roughly 3.6 m² of ceiling outside the polygon, and whether the 1.43 m high partition is real.

---

## Part 2: Project Progress

### P1. One-Sentence Conclusion

**The line of "generate a track in the room, the train runs, stations pour coins, a coin heap, hands can pinch coins" already runs on the real device; the line of "minions steal coins" has not started.** By the milestones in the design document, M1 (track) is done, and everything from M2 (stealing) onward has not been done.

The on-device video already shows: the track generated in the real room, the black-and-white checkered gates at the start and finish, the tipping bucket of the coin-loading station, the coin heap in the cart, a hand pinching up a coin, and the original wall-breaking and magic-circle-drawing spell system running at the same time.

![On device: the gate in the room, with a hole smashed in the wall](progress-v3/video-01-room-gate-wallbreak.jpg)

### P2. Milestone Progress

| Milestone | Content | Status | Notes |
|---|---|---|---|
| M1 Track | Generate the track from the room scan, height profile, bridge piers, the train moves | **Done, verified on the real device** | Beyond the original plan: wheel rotation, locomotive cab, start/finish gates |
| M4 Stations (partial) | Coin-loading stations, stopping, pouring coins | **Half done** | The two coin-loading stations and the finish gate are done; "a big wave of minions during the stop" and "wage payment" are not |
| M3 Fighting (partial) | Pinching up coins, coins dropping | **Partially done** | Pinching, throwing and spilling coins are done; being hit, launching minions and elemental control effects are not |
| M2 Stealing | Minions break walls, chase, jump on the cart, steal coins, failure condition | **Not started** | The coin-side interface is ready (see P5); the minion AI is not hooked up yet |
| M5 Recruiting | Mercenaries, recruiting, allies, strikes | Not started | |
| M6 Meta layer | Shop, saves | Not started | |
| Foundation | MR wall-breaking, spells, on-device 90 Hz optimization | Already in place (previous stage) | Running at the same time in the video |

### P3. What Was Completed in This Stage

#### P3.1 Automatically Generating the Track from the Real Room

After the APK starts it reads the PICO room scan (device log: 44 anchors) and plans directly on the headset in about 82 ms, producing about 7900 triangles. The track rules are now finalized:

- The centerline is ≥ 1.2 m from walls and ≥ 0.8 m from furniture;
- The start and finish are at opposite ends of the room, with a straight-line distance ≥ 3 m, and both are on the ground, on straight segments;
- Raising for bridges is allowed, slope ≤ 25°, at most 1 bridge on the whole track, bridge length ≤ 7 m, with piers standing on the floor or a desk;
- The track is open, not closed into a loop.

The top view of the track plan is in the design part, §10.1.

![The train crossing the bridge (editor render)](progress-v3/unity-01-train-bridge.png)

#### P3.2 Train and Wheels

The locomotive is a procedural low-poly model (boiler, smokestack, open-front cab with a minion in a hat sitting inside), and the wheels turn with the distance driven, with the connecting rods following the cranks. The wagon and the locomotive are placed on the track by the positions of their front and rear axles, with no visual breaks on curves and slopes.

![Locomotive, three views](progress-v3/unity-06-locomotive.png)

#### P3.3 Start/Finish Gates and Coin-Loading Stations

Both kinds of gantry were modeled in Blender and span the track. The start and finish use the same black-and-white checkered gate, and the two coin-loading stations are tall gantries with a tipping bucket, whose lowest point is above the train's highest point (a requirement in the design concept; measured on the model: the bucket's lowest point is 1.0 m and the locomotive's highest is 0.85 m).

![The coin-loading station modeled, from various angles](progress-v3/unity-03-station-views.png)

When the train reaches a station it stops automatically, the bucket tips over, coins are thrown into the wagon one by one, the bucket tips back, and the train continues. Each station pours 20 coins, and about 15% are deliberately aimed at the wagon rim, so a few land outside.

![A few moments of the coin pouring](progress-v3/unity-04-pour-sequence.png)

How it looks in the on-device recording:

![On device: the wagon under the gantry](progress-v3/video-02-gantry-wagon.jpg)

![On device: coins pour from the bucket into the wagon, with a hand beside the cart](progress-v3/video-03-pour-hand.jpg)

#### P3.4 Coin Heap and Hand Interaction

**Design decision:** the coins in the cart are a procedural coin heap (one draw call), not several hundred rigid bodies; only coins that are picked up, poured out or scattered become real objects.

- A coin that lands in the wagon first bounces a few times and rolls a bit, and is absorbed into the heap once it settles; if the cart is full it is still absorbed.
- When a hand approaches the topmost coin in the cart, it floats up, grows and rotates slowly (hover hint).
- A pinch with thumb and index finger picks up that coin, and on release it is thrown at the hand's velocity; thrown back into the cart it bounces a few times and is absorbed, thrown on the ground it stays there and flashes and disappears after 20 seconds.
- The interface for minions stealing coins already exists: first reserve the topmost coin so nobody else can take it, then take it once it is in hand (`ReserveTop` / `TakeReserved`).
- When the cart is hit it can spill the topmost n coins (`Spill`).
- While a hand is holding a coin, that hand does not trigger spells, so that pinching a coin does not cast a spell by mistake.

The render of the hover effect is in the design part, §5.4.

Hand interaction in the on-device recording:

![On device: a hand picks up a coin next to the cart](progress-v3/video-04-pinch-coin.jpg)

![On device: pinching a coin from the coin heap](progress-v3/video-05-hover-pinch-heap.jpg)

#### P3.5 Existing Systems Running at the Same Time

Wall-breaking, magic-circle drawing and spells were not broken by the new content. In the on-device video, the virtual scenery is outside the holes in the walls, and the cyan particles of the spell trail and the red casting line both appear normally.

![On device: the gesture of drawing a magic circle](progress-v3/video-08-spell-draw.jpg)

![On device: a spell trail, with the finish gate beside it](progress-v3/video-06-spell-and-gate.jpg)

![On device: the whole track, train, gates and holes in the wall](progress-v3/video-07-train-full-view.jpg)

#### P3.6 MR and the Safety Boundary

`RoomTrain` (track, wagon, stations, and the coin grabbing for both hands) has been put into the scene, with MR Safeguard and Spatial Mesh enabled, and `PXR_Boundary.SetGuardianSystemDisable(true)` is called at startup and restored on pause and exit. The on-device log confirms the call succeeded; the safety boundary never appeared during the entire recording.

### P4. Design Stability

#### P4.1 Stable (Not Changed Since Implementation)

| Item | Content |
|---|---|
| Gameplay skeleton | Single-player MR escort; the cart reaching the finish settles the run and all coins on the cart are kept; the run fails if the coins are stolen out; minions only steal and do not hit people |
| Track | Generated automatically from the room, rules in P3.1; start and finish separated |
| Stations | Start and finish use the same black-and-white checkered gate; 2 coin-loading stations; all span the track; the finish is inside the room |
| Start of run | The cart starts empty and relies on the stations to load coins |
| Coin presentation | Procedural coin heap with only coins inside; hover floats up and grows; a minion steals 1 coin at a time; a dropped coin bounces a few times and is then absorbed; if the cart is full it is still absorbed |

#### P4.2 Changes Already Synced into the Design Part

Compared with the previous design document (v2), the following places have been revised to match the implementation:

- §5.1, §5.3: the cart starts empty, and the coins come from the two coin-loading stations (originally a starting stake of 40 coins); the "station reward" row was removed.
- §4.4: the stations are the coin-loading stations, and the placement rules and the pouring sequence have been written in.
- §5.4 (new): interaction between the coin heap, hands and minions.
- §10.1: the track-generation steps were rewritten to match the actual algorithm (distance field, marching squares, elastic-band smoothing, bridge count limit, start/finish scoring).
- §10.6, §10.8, §10.9: layers and cap for physical coins, markers for modules already done; minion scale changed from 0.2 to 0.14.
- §11: art status of the gates, coin-loading stations and locomotive.
- §13: a status column was added to the milestone table; §14: the start and finish positions are decided.
- Added after the minion design discussion on 2026-11-09: tutorial-only stretch before the first station (§4.3), the scavenger and the brute's size (§6.2, §6.3), health-bar rules (§6.6), allies changed to blue with a ring under the feet (§7.1, §7.3).

**Places that still differ from the implementation and wait for later development:**

| Location | Design | Current state | What to do |
|---|---|---|---|
| §4.1 cart speed | Fixed 5-minute duration, with the speed derived from the track length | `TrackRunner` uses a fixed speed | Change it to derive the speed by the formula |
| §4.3 stop | A station stops for a fixed 25 seconds and brings a big wave | Only stops for about 6 seconds to pour coins | Change together when doing M4 |
| §10.1 fallback | A track shorter than 6 m uses a preset track | Not done; the current room is 13.6 m, and the two coin-loading stations are only 1.5 m apart | Add a minimum length and a fallback |

#### P4.3 Questions Still Open (See §14 in the Design Part)

1. The Vibe Lab deadline and target star rating, which decide whether the MVP goes up to M5 or M7.
2. What Shield is used for.
3. Whether unpaid allies leave or defect.
4. The game title.
5. Whether to build "pinch the bomb out and throw it back" for the bomber.

### P5. Known Risks and Unverified Items

| Risk | Current state | How to verify |
|---|---|---|
| Feel of real-hand pinching | The video shows a hand picking up a coin, but the thresholds (pinch 2.2 cm, release 4 cm, grab radius 7 cm) have not been tested systematically | Wear the headset and pinch 20 times in a row, recording the success rate and the number of false triggers |
| Spells triggered by mistake while pinching a coin | Mutual exclusion was added but not tested enough | Same as above, while drawing several magic circles at the same time |
| Safety boundary | The call succeeds and it did not appear in the video, but the behavior after putting the headset on and taking it off was not tested | Put it on and walk a full circle, then take it off and put it on again |
| Whether the station positions are reasonable in other rooms | Verified only in this one room and a few rooms in the editor | Set it up again in a different room |
| Track length | 13.6 m, on the short side, with tight station spacing (the coin-loading stations are at s=4.8 and 6.3, only 1.5 m apart) | Add a minimum length or a fallback; derive the cart speed with the formula in design §4.1 |
| Performance | The frame time of the new content has not yet been measured on the headset; the APK grew by about 30 MB (104.7 → 134.9 MB), cause not investigated | Capture one frame-time trace; investigate the package size |
| Coin count statistics | In the editor a full lap puts about 37–39 coins in the cart and scatters 2–4; no statistics on the real device | Pull them from the log once |

### P6. Suggested Next Steps (in Order)

1. **On-device playtest verification** (half a day): the feel, boundary, station positions and frame time from P5.
2. **M2 minions can steal** (the biggest piece): minions come out of the walls, ground pathfinding, jump onto the cart, reserve → take coins, escape; failure condition. The coin interface is already ready.
3. The last three items of the P4.2 table in the design document are changed in step with development.
4. Change the cart speed to be derived from the total duration (design document §4.1), and add a minimum track length.
5. Investigate why the APK grew.

### P7. Engineering Information

| Item | Content |
|---|---|
| Engine / SDK | Unity 6000.3.5f2 (URP), PICO Unity SDK 6.1.1, XR Hands 1.7.2, Photon Fusion |
| Device | PICO Swan, package name `com.SAO.CallMeMerlin`, development APK 134.9 MB |
| New code | `Assets/Scripts/Train/` (track, train, stations, coins) and `Assets/Scripts/MR/`, about 5800 lines in total; compared with the 11-05 commit, 48 script files changed, +4786 / −139 lines |
| Commits | `2d8144bb` room track, wheels, cab; `e5ab05f9` train running in MR, safety boundary, station models; `781b65a8` stations, coin pouring, pickable coin heap, planning tuning |
| Model source files | `~/Assets/CallMeMerlin/Models/` (Blender); exported FBX in `Assets/Train/Models/` |
