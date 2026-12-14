# Reuse manifest: Colony Nexus client v1.4.0.1

This file names the only source code in this repository that LICENSE Section 10 ("Limited Legacy Source Code
Reuse — Colony Nexus v1.4.0.1") opens for reuse. It applies to the files exactly as they are at the official
`v1.4.0.1` release tag. Nothing at any other tag or branch is designated, and nothing in this repository that is
not listed under "Designated" below is designated.

Under Section 10 you may copy, modify, incorporate and redistribute the designated code for non-commercial
purposes, provided you:
- keep the copyright and attribution notices;
- credit **KNAPPE0 & Esa — World Splice Studios** and keep individual contributor credits;
- link this repository and name the release (`v1.4.0.1`);
- include LICENSE Section 10 with what you redistribute and mark substantial changes;
- keep every third-party license obligation.

A suggested notice for reused code:

```
Based on Colony Nexus v1.4.0.1 by KNAPPE0 & Esa — World Splice Studios
(https://github.com/KNAPPE0/KMH-Patch, tag v1.4.0.1), reused under
LICENSE Section 10. Modified: <what you changed>.
```

## Designated

Paths are relative to the repository root. "Whole file" means every type and member in that file as it is at the
tag. Where designated code calls code that is not designated, the "Depends on" column says what it is; replace it
with your own (a logger, a main-thread queue, translated strings) when you reuse the code.

| File | What it fixes in RimWorld Together | Depends on (not designated) |
|---|---|---|
| `Source/Patches/Patch_RwtWorldSweep.cs` (whole file) | RWT's login sweep deletes the player's own quest sites, orbital sites (Odyssey) and modded settlements the server has no record of; quests that already lost their site are ended as unknown instead of blocking their generator. | `KmhLog`, `UI.KmhText` |
| `Source/Patches/Patch_RwtSyncedSites.cs` (whole file) | Other players' quest-site copies were counted as the player's own by vanilla limits, and new quest sites were sent to everyone as lootable copies. | `KmhLog` |
| `Source/Patches/Patch_RwtPocketMaps.cs` (whole file) | RWT's quit removes pocket maps without clearing their world entry, so a later gravship takeoff or abandon threw halfway through ("No tile"). | `KmhLog` |
| `Source/Patches/Patch_RwtRelayedRemovals.cs` (whole file) | RWT applied another player's removal to whatever object sat first on that tile: a quest site, a caravan, a map in use. | `KmhLog` |
| `Source/Patches/Patch_RwtGravship.cs` (whole file) | Orbit colonies were registered as the surface tile with the same number; a throw during takeoff left the gravship stuck between maps; landings and takeoffs were not saved. | `KmhLog`, `KmhMainThread`, `KmhSaveNow` (the members designated below) |
| `Source/Patches/Patch_RwtSaves.cs` (whole file) | The server's copy replaced a further-along local save unseen; new colonies and returning site workers were not saved; "Connection lost. Save game? Yes" ran after the game was gone. | `KmhLog`, `KmhMainThread`, `UI.KmhText`, `KmhSaveNow` (below) |
| `Source/Patches/Patch_RwtSettlementIcon.cs` (whole file) | An unset settlement icon index threw and hid the settlement; icons were loaded off the main thread. | `KmhLog`, `KmhMainThread` |
| `Source/Patches/Patch_RwtMainThreadQueue.cs` (whole file) | RWT ran each queued job inside its queue lock, so a long save stalled its network thread and the server dropped the player at 60 s. | `KmhLog` |
| `Source/Patches/Patch_RwtWorldHold.cs` (whole file) | On RimWorld 1.7 the world was changed by other players' packets while a save loaded on a worker thread. | `KmhLog` |
| `Source/Patches/Patch_RwtTransfers.cs`, except the members listed under "Not designated" | Replies applied to whichever transfer was open; gifts destroyed while busy, on auto-reject or when declined; every other pod stack skipped; pod gifts saved in flight lost; caravan pawns sent with all their cargo; no way out of an unanswered request. | `KmhLog`, `KmhMainThread`, `UI.KmhText`, `KmhSaveNow` (below) |
| `Source/Patches/KmhTransferEscrow.cs` (whole file: `WorldComponent_KmhTransfers`, `KmhManifestHash`) | Holds in the save what a transfer would otherwise destroy, and names a transfer by a digest of its manifest. | — |
| `Source/Features/Treasury/KmhSaveNow.cs`: members `Available`, `SaveForWorldChange`, `RwtType`, `ForceSaveOn`, `SaveNameOn` only | Calls RWT's own in-place save (`PM_Saves.ForceSave`). | `RwtCompat.NetworkState`, `KmhLog` |
| `Source/VersionShim.cs`: `RwtCompat.ResolveType` and `RwtCompat.ClientNsRoot` only | Finds RWT types by name across RWT releases. | — |

## Not designated

Everything else in the repository, including in particular:

| Code | Why |
|---|---|
| In `Patch_RwtTransfers.cs`: `Ack`, `AckAfterSave`, `AfterSaveSent`, `AcksWaiting`, `ResetAcksForTest`, `AckForTest`, `HaveOutcome`, `Expect`, `TakeExpected`, `Forget`, `OnAnnounce`, `OpenIdFor`, `TradeAnswer`, and in `Pump` the statement that sends `RwtTransferReady` | The Colony Nexus transfer acknowledgement protocol, which works with the server's transaction journal (protected). The designated fixes stand without them. |
| The rest of `KmhSaveNow` (`TrySave`, `Busy`, `CoolingDown`, save names) and of `RwtCompat` (connection, dialing and login helpers) | Treasury and connection features. |
| `Source/Patches/Patch_RwtLargePackets.cs` | Needs the Colony Nexus `large_packets` capability on the server. |
| `Source/Patches/Patch_RwtBrowserGuard.cs` | Part of the Colony Nexus server-browser report flow. |
| `Source/Patches/Patch_RwtSettlementRim.cs` | Uses the Sites feature and its marker art. |
| `Diagnostics/` (`KmhLog`, `KmhMainThread`, self-tests), `SubProtocol/`, `KmhSnapshotCache`, `KmhCacheEvents` | Logging, threading, protocol, caching and resource-management infrastructure. |
| Economy, Treasury, Marketplace, Guilds, Sites, Delivery, Leaderboards, Global and every other `Features/` system | Proprietary gameplay and services. |
| Steam sign-in and session reports: `Features/Account/`, `Features/Global/` (with `KmhJoinTicketClient`), `Features/Friends/KmhPresenceReporter.cs` | Authentication and population-integrity technology (proprietary). |
| Performance optimizations (picker, layout, broadcast, cache work) | Protected technology. |
| Branding, textures, sounds, `About/` content, translations | Protected assets. |
| Colony Nexus v2.0.0, Worldweave Engine, Colony Nexus Global | Excluded by Section 10.5. |

## Audit

- **Authorship.** Every commit in this repository's history is by KNAPPE0. The designated v1.4.0.1 changes were
  made in the release workspace for the same owner. No outside contributions are included.
- **Third-party code.** None of the designated files contains code copied from RimWorld Together, RimWorld,
  Harmony or any other project. They patch those projects' public types and methods by name at run time.
  RimWorld (Ludeon Studios), RimWorld Together (CC BY-NC-ND 4.0) and Harmony (MIT) stay under their own terms;
  Section 10 grants nothing over them, and you need them under their own terms to run the code.
- **Checked:** no license headers, "adapted from" or "copied from" notes in any designated file.
