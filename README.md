<p align="center">
  <img src=".github/assets/readme-banner.png" alt="Colony Nexus: a living, player-driven world for RimWorld Together" width="100%">
</p>

<p align="center">
  Everyone keeps their own colony on a shared server, and Colony Nexus connects them:<br>
  an economy, guilds, territory, quests and server-wide events, all in one tab.
</p>

<p align="center">
  <a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3743150682"><b>Get it on Steam</b></a>
  &nbsp;&middot;&nbsp;
  <a href="https://discord.gg/gDwmsy7VVy"><b>Join the Discord</b></a>
  &nbsp;&middot;&nbsp;
  <a href="#official-servers"><b>Play on an official server</b></a>
  &nbsp;&middot;&nbsp;
  <a href="https://github.com/KNAPPE0/KMH-Server-Addon"><b>Host a server</b></a>
</p>

<p align="center"><sub>
  v1.4.1.1 &nbsp;&middot;&nbsp; RimWorld 1.7 and 1.6 &nbsp;&middot;&nbsp; RimWorld Together 26.12.31.1 &nbsp;&middot;&nbsp; Sign in with Steam to play
</sub></p>

## Community

| Link | What you'll find |
|:--|:--|
| 💬 **[Discord](https://discord.gg/gDwmsy7VVy)** | The Colony Nexus community: news, help and the official servers |
| 🌐 **[Colony Nexus Global](https://global.knappe0.games)** | Every Colony Nexus server, with live player counts, mod lists and leaderboards |
| 🎮 **[Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3743150682)** | The mod; Steam keeps it up to date |
| 🖥️ **[Server Addon](https://github.com/KNAPPE0/KMH-Server-Addon)** | Run your own Colony Nexus server on Windows, Linux or Docker |
| 📦 **[Releases](https://github.com/KNAPPE0/KMH-Patch/releases/latest)** | Manual download, release notes and SHA-256 checksums |

## Official servers

Run by the Colony Nexus team. All four are on RimWorld 1.7 with RimWorld Together 26.11.21.1, hosted in North America,
open to everyone, no password.

☣️ **Outbreak Protocol**: survive a post-outbreak world of zombies, infection and abandoned cities.<br>
[Server page](https://global.knappe0.games/servers/kmh-outbreak-protocol-3-0) · [Mod collection](https://steamcommunity.com/sharedfiles/filedetails/?id=3830383705)

⚔️ **Medieval-Fantasy**: Magic & Mayhem, with medieval kingdoms, magic and fantasy.<br>
[Server page](https://global.knappe0.games/servers/kmh-medieval-fantasy-magic-mayhem-3-0) · [Mod collection](https://steamcommunity.com/sharedfiles/filedetails/?id=3830382259)

🏛️ **Civilization Reforged**: factions, diplomacy, trade, cities, warfare and long-term growth.<br>
[Server page](https://global.knappe0.games/servers/kmh-civilization-reforged) · [Mod collection](https://steamcommunity.com/sharedfiles/filedetails/?id=3830379998)

🌍 **Vanilla**: RimWorld as Ludeon made it, with all five DLCs and no other content mods.<br>
[Server page](https://global.knappe0.games/servers/kmh-vanilla-official)

**Joining takes a few clicks.** Install Colony Nexus, sign in with Steam under *Account & links*, then pick a server in
the in-game server browser and choose **Prepare and join**: it subscribes to the server's Workshop mods, sets your mod
list and RimWorld Together version, restarts the game and joins. Your own mod list is kept and can be restored. Each
server page lists exactly which mods and DLCs it needs.

## Get started

1. **Install.** [Subscribe on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3743150682), or
   download the Colony Nexus client ZIP from [Releases](https://github.com/KNAPPE0/KMH-Patch/releases/latest) and
   unpack its `ColonyNexus` folder into RimWorld's `Mods` folder.
2. **Enable it** below [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) and
   [RimWorld Together](https://steamcommunity.com/sharedfiles/filedetails/?id=3005289691), which are both required, and
   restart RimWorld.
3. **Sign in with Steam.** Colony Nexus servers admit only signed-in players. Sign in once under *Account & links*; you
   stay signed in on this PC. Playing on a Colony Nexus server needs RimWorld on Steam.
4. **Play.** Join an [official server](#official-servers) or any server in the browser. The Colony Nexus tab appears on
   its own on a Colony Nexus server; everywhere else the mod stays dormant, so it is safe to leave enabled.

To update, let Steam update the Workshop copy, or replace the folder and restart. Nothing of yours is wiped.

### Compatibility

| RimWorld | RimWorld Together | Status |
|:--|:--|:--|
| 1.7 | 26.12.31.1 | Client tested with v1.4.1.1 rel-319 in the game, server checks with v1.4.1 rel-318; what the official servers run |
| 1.7 | 26.11.21.1 | Client tested with v1.4.1.1 rel-319 in the game, server checks with v1.4.1 rel-318 |
| 1.7 | 26.11.2.1 | Tested with v1.4.0.1 rel-308 in the server's in-process checks |
| 1.7 | 26.10.20.1 | Supported, not tested for this build |
| 1.6 | 26.10.15.1 | Tested with v1.4.1 rel-318 in the game |

- Your RimWorld Together must be the same release as the server's; the browser shows each server's versions before you
  join. Below 26.5.24.1 Colony Nexus does not start and says why, leaving RimWorld Together running normally.
- The v1.4.1.1 rel-319 client uses protocol v4 and works on game servers from v1.4.0.1 rel-310 on. A
  v1.4.1 server asks an older copy of the mod to update through the Steam Workshop; on an older server, the mod asks
  you to have its owner update. This is separate from saves, which stay compatible both ways.
  The dashboard shows the release reported by the server. Hover over the version to see both build tags.
- **Trading.** Vault and market rows combine stacks RimWorld would stack. Choose an exact amount, and use **i** to see
  real stock, condition and price. A market purchase is exact: a changed listing charges nothing.
- On RimWorld Together 26.6.23.1 and newer, Colony Nexus talks to the server over its own port (the API transport, on
  by default), because RimWorld Together's chat is not a reliable carrier there.

## Features

Everything lives in one **Colony Nexus** tab, with a live dashboard of your silver, quests, listings, guild and links.
Server owners choose which systems are on.

**Economy**
- **Marketplace:** sell from your treasury, publicly or to your guild only. Goods sit in escrow until they sell.
- **Auctions and want board:** timed bidding with buyout and anti-snipe; post what you need with the silver set aside.
- **Treasury:** personal and guild vaults. Deposit straight from your stockpiles; withdraw by caravan or drop pod.

**Guilds**
- **Guild Hall:** ranks, invites, perks, a shared vault with daily limits per rank, alliances and rivalries.
- **Guild Federation:** guilds on different servers form one federation with renown and weekly objectives. Nothing
  moves between servers.

**The world**
- **Sites:** build production sites on the world map and staff them with your colonists, who gain real skills there;
  send the output to your treasury, the market or your colony.
- **Roadworks:** build trails, roads and highways across the world, paying only for new segments.
- **The Frontier:** restore derelict outposts together; the top contributor claims one for themselves or their guild.
- **Living world:** server events such as tax holidays, market booms and crashes or double worker XP, and shared
  global quests with rewards split by contribution.

**Quests and records**
- **Quest board:** deliver, bounty, escort, defend, hunt, build and custom contracts, with rewards held in escrow.
- **Server Standings:** 22 leaderboards, player and colonist profiles, and a season archive.
- **Reputation:** your contract record earns a Trusted, Neutral or Unreliable badge next to your name.

**Staying in touch**
- **Global Chat media.** Click an image or GIF to zoom or view it at 1:1. Change preview size and video quality
  in Mod settings. The source and connected game server limit video quality. In-game playback requires a server
  with video support and starts after the download finishes.
- **Chat and mail:** server, guild and private channels. Mail reaches players offline and can carry silver, items or
  gear, returned if never opened.
- **Letters while away:** auction, market and quest outcomes arrive the next time you log in.
- **Discord:** link once and approve each server that may use it. Servers with a bot can bridge chat and take trades
  from Discord.

**Quality of life**
- A fourth game speed (key 4) on servers that allow it, chat on key 6 and a key you can bind for the Colony Nexus tab.
- Mod settings sync on servers that enforce them; your own settings are backed up and restored in one click.
- Report a bug or idea from the game, with diagnostics you can read before anything is sent, and a performance panel
  under *Advanced & tools*.

## Documentation and support

| | |
|:--|:--|
| [CHANGELOG.md](CHANGELOG.md) | Every change, release by release |
| [PRIVACY.md](PRIVACY.md) | What is shared, with whom, for how long, and how to turn it off |
| [SECURITY.md](SECURITY.md) | How to report a security problem privately |
| [EXTENSIONS.md](EXTENSIONS.md) | The client SDK for extensions, with an example in `Templates/ClientExtension/` |
| [Server Addon](https://github.com/KNAPPE0/KMH-Server-Addon) | Hosting your own server: setup program, Linux setup, Docker |

**Need help?** Ask in the [Discord](https://discord.gg/gDwmsy7VVy), use *Report a bug or idea* in the game, or open an
[issue](https://github.com/KNAPPE0/KMH-Patch/issues). Please report security problems privately, as
[SECURITY.md](SECURITY.md) describes.

**Privacy.** Colony Nexus has no advertising, analytics or location tracking. Playing on a Colony Nexus server needs a
Steam sign-in, and your game confirms each session to Colony Nexus Global so player counts and rankings show real
players; that check has no switch and is never shown to other players. Linking Discord is optional, and Discord status,
chat images and log sharing can each be turned off in Mod settings.

## Development and licensing

Colony Nexus is made by **KNAPPE0 & Esa - World Splice Studios**. The 1.4 series uses RimWorld Together.
Future development is moving toward the Worldweave Engine.

Colony Nexus is source-available, not open source. You may run the official release and read the source for personal,
non-commercial study; modifying, forking or redistributing it needs written permission. Extensions that use the public
SDK are allowed under any licence (LICENSE section 7). Official container images may be copied, unmodified, into a
registry or cache you run privately to host servers for yourself, your household or your own organisation (section 8).

The RimWorld Together fixes listed in [REUSE-MANIFEST.md](REUSE-MANIFEST.md) may be reused, changed and shared in
non-commercial projects, crediting KNAPPE0 & Esa — World Splice Studios (section 10). That covers only the listed code,
only as released in v1.4.0.1. See [LICENSE](LICENSE).

RimWorld Together and Harmony are separate mods by their own authors and are not included. Colony Nexus is not official
and is not endorsed by Ludeon.
