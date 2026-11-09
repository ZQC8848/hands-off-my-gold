**Subject:** Call Me Merlin – V3 Submission (design pivot: coin mine cart escort + room-generated track)

Hi George, Matt, and Yaqing,

Here is my V3 submission for Call Me Merlin. Unlike V2, this milestone includes a significant change of design direction, so I want to explain that first, and then what is already running on Swan.

Materials (Google Drive): [LINK]
Includes the APK, a short on-device gameplay video, and the V3 progress report (updated game design + project progress).

**1. Design direction change**

The V2 design was a tower defense: evil minions smash through the real walls and try to destroy a crystal in the middle of the room. I replaced it with an escort mode:

- A little steam train carrying coins runs along a track that the game generates from the player's real room scan. The track goes around cabinets, can rise on bridge piers to cross a desk, and keeps at least 1.2 m away from walls.
- Minions break through the real walls, jump onto the cart, and steal coins. They never attack the player.
- The player defends with the existing hand-gesture spells, and can also pinch coins by hand and throw them back into the cart.
- A defeated mercenary minion can be bought off with coins and then guards the cart. Allies need wages and go on strike if unpaid.
- The wagon starts empty. Two coin-loading stations along the track (a gantry with a tipping bucket) pour coins into it. At the end of the run, the coins left on the cart are brought back and spent in a meta shop.

Why I changed it: the crystal defense gave the player nothing to look at in the room except the walls. A moving cart makes the whole room part of the game (the track uses the real furniture), gives a natural progress bar (the track itself), and makes the coin the single resource that ties together stealing, bribing and scoring. The wall-break and spell systems from V2 are unchanged and still used.

**2. What is running on Swan now**

- **Room-based track generation, on device.** The APK reads the live room anchors (44 in my test room), plans the track in about 80 ms, and builds the mesh (~7.9k triangles). Rules: open track, slope ≤ 25°, at most one raised bridge, start and end at opposite ends of the room.
- **Train and stations.** Procedural low-poly locomotive with animated wheels and a driver minion; checkered start/finish gantries and two coin stations modelled in Blender. The train stops at each station, the bucket tips, and about 20 coins are thrown into the wagon (roughly 85–90% land in the cart; the rest spill on purpose).
- **Coin heap and hand interaction.** The coins in the wagon are one procedural heap (a single draw call), not hundreds of rigid bodies. When a hand comes close, the top coin floats up and grows; pinching takes it, and a thrown coin bounces on the heap and is absorbed. While a hand holds a coin, spell casting is blocked for that hand so pinching does not trigger spells.
- **MR safeguard.** The guardian boundary is disabled at startup and restored on pause/exit.

**3. What is not done yet**

- The minion AI (chasing, jumping onto the cart, stealing) is not started; the coin side already exposes the reserve/take/spill API it needs.
- Stations do not yet trigger the "big wave"; wages, recruiting and the meta shop are not built.
- I have not measured frame time for the new content on Swan yet, and the APK grew by about 30 MB (104.7 → 134.9 MB), which I have not investigated. These numbers are from a development build.
- Real hand pinch has only been tried briefly in the video; I have not measured success rate or false triggers.

**Next steps:** on-device test pass (pinch, boundary, a second room, frame time), then the minion steal loop.

**Questions**

1. Box3D anchors from the room scan seem to have about ±10 cm error on their bottom face, so I only trust the top surface for placing bridge piers. Is that expected, or is there a more accurate way to get furniture extents?
2. Is `SetGuardianSystemDisable` expected to work for sideloaded builds on Swan, or only for store/approved apps? In my recording the boundary did not appear, but I want to make sure it is not device-specific.

Please let me know if anything in the folder doesn't open.

Best,
Qinchuan Zhang
