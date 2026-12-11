# KMH: Colony Nexus

The client mod for **RimWorld Together** - a full player-driven economy in one
Colony Nexus tab: marketplace, auctions, treasuries, a quest board, guilds, reputation,
production sites, server-wide events, and a Server Standings hub. It pairs with
the **[KMH: Colony Nexus Server Addon](../KMH-Server-Addon)** and lights up on its own when you
join a KMH server; on any other server it stays dormant, so it's safe to leave
enabled everywhere.

## RWT version

Colony Nexus v1.4.0.1 runs on RimWorld 1.7 with RWT **26.11.21.1** (what the Steam
Workshop gives players now), **26.11.2.1** or **26.10.20.1**, and on RimWorld 1.6
with RWT **26.10.15.1**. v1.4.0.1 was tested with 26.11.21.1 and 26.10.15.1 only.
Your RWT must be the same release as the server's, and the server browser names each
server's RimWorld version before you join.

The mod ships all three client builds and auto-detects which RWT generation
you're on, so there is nothing to configure. Below 26.5.24.1 RWT moved a core
network type, which makes those releases a different generation rather than a
variation — KMH refuses to start there and says so, leaving RWT itself running
normally.

**On RWT 26.6.23.1 and newer, RWT chat is not a reliable KMH carrier — the KMH
API transport (now on by default) is the recommended/required path there.** Make
sure the server runs Colony Nexus v1.3.1 or newer with its API transport enabled
(also the default).

**Steam sign-in:** a v1.4.0.1 server admits only players signed in with Steam on
v1.4.0.1, and asks an older copy to update. Sign in once under Account & links;
Colony Nexus keeps you signed in on this PC. v1.4.0.1 still speaks protocol v3, so
once you are signed in it also plays on v1.4.0 and v1.3.1.x servers. A v1.3.0 or
v1.2.x peer on either side is refused with both version numbers named, rather than
left waiting. Server owners will find the server side's upgrade notes in the Server
Addon's `SETUP.txt`.

## What you get

Everything lives in one **Colony Nexus** tab with a live dashboard of your silver,
quests, listings, guild, and Discord link:

- **Marketplace** - sell from your treasury (item, quantity, price, public or
  guild-only), browse with search and category filters, and buy with treasury
  silver. Your goods sit in escrow until they sell or you cancel.
- **Auctions & want board** - post timed auctions (bid, buyout, anti-snipe) or
  a want-to-buy order with escrowed silver for others to fill.
- **Living World** - a dashboard of active server events and co-op/competitive
  global quests you can contribute toward for shared rewards.
- **Treasury** - personal and guild vaults for silver and items with a live
  activity feed. Deposit silver and stored colony goods straight from your
  stockpiles and shelves - no caravan needed - and withdraw by caravan or drop
  pod.
- **Quest board** - deliver, bounty, escort, defend, hunt, build, and custom
  quests. Bounty silver is escrowed up front; hunt and build quests complete
  themselves, the rest use a proof-and-review flow.
- **Reputation** - your quest behaviour builds a trust score shown as a badge
  next to your name on every board.
- **Guild Hall** - ranks, invites, buyable perks, a shared vault with per-rank
  daily limits, an MOTD, and alliance/rivalry diplomacy that gates guild-only
  visibility.
- **Guild Federation** - join guilds on other Colony Nexus servers into one
  federation with its own name, tag and leader. Earn renown from verified play,
  take on weekly shared objectives, and unlock small local bonuses. Nothing ever
  moves between servers.
- **Sites** - build production sites on the world map, staff them with workers
  who earn XP, and route the output to treasury, marketplace, or colony. Each
  site has an archetype (Farmland, Quarry, Woodland, Ranch, Roadworks or Custom)
  that decides which colonist skill its work uses and pays a specialization
  bonus when it matches what you produce. Spend its slots on production, housing
  or storage - storage holds output for collection instead of delivering every
  cycle. A damaged site produces less but never nothing, and repairs are priced
  on the damage actually undone.
- **Roadworks** - a site archetype that lays real, permanent roads across the
  world: Trail, then Road, then Highway. You pay per new segment, so crossing
  someone else's road is free, and cancelling returns the silver for everything
  still unbuilt.
- **The Frontier** - the world opens its own objectives. Restore a derelict ruin
  alongside everyone else, and the location goes to whoever contributed most,
  earliest - yours or your guild's, your choice at claim time. A captured place
  arrives as bare infrastructure: pick what it produces once, for free, and it
  becomes a normal site. Your outposts and the claims you've won both show in
  Standings, and losing a place never erases the record of winning it.
- **Server Standings** - a progression hub with player, guild,
  member-contribution, colony, colonist, trade, contract, battle, site, and
  reputation boards, a season archive, and full player/colonist profiles.
- **Communications** - one window for live chat and mail. Server-wide, guild, and
  private channels keep recent history across a reconnect, and the KMH tab shows
  an unread count and glows when something is waiting. Mail reaches players
  whether they're online or not - pick the recipient from the roster, attach
  silver, items, or gear, and reply straight from the message. Attachments are
  held safely until accepted, come back on their own if never opened, and you can
  recall one any time. Block anyone you'd rather not hear from, and set how loud
  each channel is (silent, popup, or popup with sound) or mute the lot.
- **Offline notifications** - outcomes that land while you're away (auction won
  or sold, want filled, quest approved) arrive as letters the next time you log
  in.
- **Discord link** - link Discord once, under Account & links: Discord's own
  sign-in in your browser, confirmed there and again in game. Each server with a
  Discord bot asks when you join whether it may use the link (Use, or Not on this
  server), and the Account page lists the servers that can see your Discord, each
  with Revoke. On those servers you can trade from Discord too, and KMH chat can
  be mirrored to a Discord channel with messages tagged by where they came from.
  A server that cannot use the link yet still offers a one-time `/kmh link` code.
- **Config sync** - on servers that enforce mod configs, your settings sync to
  the server profile with your originals backed up, a panel showing what's
  locked, and one-click restore.
- **KMH API transport** *(on by default — the recommended path for newer RWT
  versions)* - talks to a KMH server over its own port instead of RWT chat
  whenever the server advertises it; falls back to chat if that's unreachable,
  and the KMH tab shows which path is live. Toggle in mod settings.
- **Report a bug or idea** - from the Colony Nexus tab, Advanced & tools or the
  main menu, with an optional screenshot and diagnostics you can read before
  anything is sent. The window says who received it, and keeps a copy on your
  computer.
- **Performance panel** - under Advanced & tools: frame rate, the slowest 1% of
  frames, game speed against the speed you picked, and what KMH costs each
  frame, with an optional one-line readout over the map.

Icons are optional - drop `.png` files in `Textures/KMHPatch/UI/` and
the buttons pick them up; without them everything still works as text.

## Controls

- **Fourth speed** - on a server that allows it, a fourth button sits beside
  RimWorld's time controls and key 4 selects it, for every player. A server on an
  older Colony Nexus does not offer it.
- **Chat** - key 6 opens Colony Nexus chat where you left it and closes it
  again; in a text field it simply types a 6.
- **Colony Nexus tab** - unbound, so give it any free key you like.

Change any of them in RimWorld's keyboard settings: the chat key is under
Colony Nexus, the tab key among the main tabs, and key 4 is RimWorld's own
fourth speed key.

## Install & update

This folder is a RimWorld mod. Copy it into RimWorld's `Mods/` folder, enable
**KMH: Colony Nexus** in the mod list **below** RimWorld Together, and restart. The
Colony Nexus tab appears on its own when you join a KMH server. To update, replace the folder
(or update from the Steam Workshop) and restart — nothing of yours to wipe.

Running a server? On Windows, download `Colony-Nexus-Server-Setup.exe` from the
Server Addon's release page, open it, give the server a name and start it. On Linux,
extract the `-selfcontained` zip into an empty folder and run `bash setup.sh`. The
Server Addon's `SETUP.txt` has the details.

## Privacy and security

Colony Nexus has no advertising, analytics or location tracking. Playing on a Colony
Nexus server needs an account signed in with Steam, and your game confirms each session
to Colony Nexus Global; that check has no switch and is never shown to other players.
Linking Discord is optional, and Discord status, chat images and log sharing can each
be turned off in Mod settings. [PRIVACY.md](PRIVACY.md) lists what is shared, with whom
and for how long. [SECURITY.md](SECURITY.md) says how to report a security problem
privately.

This mod is not official and is not endorsed by Ludeon.

## Extending

Client-side extensions can add their own UI and behaviour through the KMH
client SDK without forking this mod. See [EXTENSIONS.md](EXTENSIONS.md) and the
example in `Templates/ClientExtension/`.

## License

Colony Nexus is source-available, not open source. You may run the official
release and read the source for personal, non-commercial study; modifying,
forking or redistributing it needs written permission. Extensions that use the
public SDK are allowed under any licence (LICENSE section 7). Official container
images may be copied, unmodified, into a registry or cache you run privately to
host servers for yourself, your household or your own organisation (section 8).

The RimWorld Together fixes listed in [REUSE-MANIFEST.md](REUSE-MANIFEST.md) may
be reused, changed and shared in non-commercial projects, crediting KNAPPE0 &
Esa — World Splice Studios (section 10). That covers only the listed code, only
as released in v1.4.0.1. See [LICENSE](LICENSE).

Developed by KNAPPE0 & Esa — World Splice Studios.
