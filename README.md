# Hands Off My Gold! (别动我的钱！)

A single-player mixed reality game for PICO Swan, built for PICO Vibe Lab.

A little steam train carries your gold along a track that the game lays out in your real room. Minions break through your real walls from a desert town outside, jump on the wagon and steal the coins. Keep them off with wands and your bare hands, spend what you saved in the night market, and do it again on a new track.

## Core loop

1. **Look at the train.** The track grows along a route planned from the room scan (around cabinets, over desks) and the train departs.
2. **Defend the wagon.** Two coin stations pour gold into the wagon. Minions enter through holes in the walls and steal it. Fire a wand, hold the trigger to charge a beam, or grab, throw and punch minions with a free hand. Pick up dropped coins and throw them back.
3. **Finish.** No new enemies spawn at the finish gate. When the last one has left, the track is dismantled and a portal rises from the floor.
4. **Night market.** Through the portal is the same town at night, laid out on your room with your furniture turned into stalls and crates. Buy mercenaries and wands with the coins from the wagon.
5. **Next level.** Walk back out; a new track grows from the train along a different route.

## Requirements

- PICO Swan, controllers
- A completed room scan (walls and furniture) in the system room setup
- Unity 6000.3.5f2, URP 17.3, PICO Unity SDK

## Building

Open the project in Unity, switch the build target to Android, and run **Tools ▸ PicoSwan ▸ Build Dev APK**. The APK is written to `Builds/`. The main scene is `Assets/Scenes/WallBreak_MR.unity`.

A signing keystore is expected outside the repository (see `Assets/Editor/PicoSwan/DevKeystoreLoader.cs`).

## Documents

| File | Content |
|---|---|
| [Docs/V4-Update-Notes.md](Docs/V4-Update-Notes.md) | What changed since the V3 milestone, measurements, known issues |
| [Docs/CoinHeist-GameDesign.md](Docs/CoinHeist-GameDesign.md) | Game design document (Chinese), kept in sync with the implementation |
| [Docs/CoinHeist-Progress-v3.en.md](Docs/CoinHeist-Progress-v3.en.md) | V3 progress report |
| [Docs/PicoSwan-Perf-Optimization.md](Docs/PicoSwan-Perf-Optimization.md) | Performance work on Swan |

## History

The project started in May 2026 as *Call Me Merlin*, a networked hand-gesture spell-casting game made for USC CSCI 538 by Qinchuan Zhang and Weibo Xu ([course report](Docs/CallMeMerlin-CourseReport-2026-05.md)). From 2026-10-26 it was ported to PICO Swan and redesigned by Qinchuan Zhang as the single-player MR game described here. The spell effects and the wall-breaking idea carry over; the multiplayer and gesture casting do not. Older commits and some asset, shader and menu names still use the old name.

## Third-party assets

This repository includes third-party assets that remain the property of their authors and are licensed separately, including Photon Fusion, Synty, PixPlays, Pack_PartyCharacters, Desert Town Environment, Eric VFX Studio, Customizable Skybox and other Unity Asset Store packages. They are included only so the project can be built for review. They are not covered by this project's license, and you may not extract, reuse or redistribute them. Get them from their original sources under their own terms.

## License

The original work in this repository is licensed under the [PolyForm Strict License 1.0.0](LICENSE): you may download, install and play the released APK and read the source for any noncommercial purpose, but you may not redistribute it, modify it or build on it, or use it commercially. Copyright (c) 2026 Qinchuan Zhang.
