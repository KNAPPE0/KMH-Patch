# KMH Client SDK - extensions for the patch mod

A stable public API for writing client-side (in-game) extensions
that plug into Colony Nexus as standalone RimWorld mods. The companion
to the server-side `KMH.Sdk.Server` (documented in
KMH-Server-Addon/EXTENSIONS.md).


## What you can do with it

- Read every KMH cache (treasury, marketplace, quest board, guild,
  cross-guild leaderboard, player stats, linked accounts) without
  touching the patch's internal classes.
- Send wire mutations (buy / sell / cancel / claim / submit / etc.)
  through stable API methods.
- Subscribe to lifecycle and cache-update events.
- Register your own wire kinds for custom client↔server messaging
  (pairs with the server-side SDK to define your own protocols).
- Show in-game toasts via the same notification helpers KMH uses.
- Resolve item labels through the same `DefDatabase` cache the
  patch uses.


## Architecture

```
        ┌──────────────────────────────────┐
        │   Your extension RimWorld mod    │
        │   (in Mods/<your-mod>/)          │
        │                                  │
        │   Source/MyExtension.cs          │
        │   1.6/Assemblies/MyExtension.dll │
        │   About/About.xml (loadAfter:    │
        │        knappe.kmh.patch)         │
        └──────────────┬───────────────────┘
                       │ stable interfaces
                       ▼
        ┌──────────────────────────────────┐
        │   KMH.Sdk.Client                 │
        │   • IKmhClientExtension          │
        │   • IKmhClientHost               │
        │   • ITreasuryCache, IQuestCache, │
        │     IMarketplaceCache, ...       │
        │   • Records, Events              │
        └──────────────┬───────────────────┘
                       │ implementations
                       ▼
        ┌──────────────────────────────────┐
        │   Colony Nexus (internal)        │
        │   • TreasuryCache, QuestCache    │
        │   • Dialogs, KmhDispatcher       │
        │   • Harmony patches              │
        │   • RWT / RimWorld type plumbing │
        └──────────────────────────────────┘
```

Your extension only ever touches the top two boxes.


## Quick start

### 1. Copy the example template

```
cp -r KMH-Patch/Templates/ClientExtension/ ./my-mod
cd my-mod
```

The example ("My KMH Accent") is a fully working RimWorld mod that
toasts the player when their marketplace listing count goes up, and
starts counting again on each server. It holds `About/About.xml` (the
Colony Nexus dependency declared, RimWorld 1.6 and 1.7 listed),
`MyAccent.csproj` (references the SDK only; adjust its HintPath to your
`KMH.Sdk.Client.dll`) and `Source/MyAccentExtension.cs`.

For a richer, code-focused reference — reacting to the *actionable*
events (payouts, offline notifications, world events) and reading caches, all
with no Verse references — see `Templates/ClientExtension-Earnings/`.

### 2. Edit About/About.xml

- Change `packageId` to your own reverse-DNS string
- Update `name` / `author` / `description`
- Keep the `<modDependencies>` + `<loadAfter>` entries for Colony Nexus (`knappe.kmh.patch`)
- Update `<supportedVersions>` for the RimWorld versions you've
  tested

### 3. Build

```
dotnet build -c Debug
```

Output: `1.6/Assemblies/MyMod.dll`

### 4. Deploy

Copy the entire mod folder into RimWorld's Mods folder, or upload
as a separate Steam Workshop item.

In-game: enable KMH: Colony Nexus *first*, then your extension. Restart
RimWorld.

You'll see in Player.log (or the Colony Nexus log file):

```
[Colony Nexus] [ext:My KMH Accent] Registered. Will cheer on new listings.
[Colony Nexus] Extensions: scanned 1 candidate assembly/ies, loaded 1.
[Colony Nexus] Bootstrap complete - patches queued, 1 extension(s), N ms
```

Post a marketplace listing in game and the toast fires.

The example is a separate RimWorld mod, not a fork of Colony Nexus,
so you choose its licence (see "License" below).


## SDK reference

### `IKmhClientExtension`

Implement this. The loader requires:
- A parameterless public constructor
- `Name` (display string)
- `Version` (semver string)
- `Register(IKmhClientHost)` - called once at mod init. Wire handlers
  registered here go live when `Register` returns. If the constructor,
  `Name`, `Version` or `Register` throws, only that extension is
  disabled, it claims no wire kinds, and the log has a warning naming
  it (event subscriptions and patches it made before the throw stay).
- `Shutdown()` - called on RimWorld quit (best-effort)

### `IKmhClientHost`

The stable surface you get in `Register`. Holds:

- **Identity**: `KmhVersion`, `SdkVersion`, `KmhHarmonyId`,
  `IsKmhServer`, `LocalUsername`
- **Caches**: `Treasury`, `Marketplace`, `Quests`, `Guild`,
  `GuildLeaderboard`, `PlayerStats`, `LinkedAccounts`, `ItemLabels`
- **Helpers**: `Log` (prefixed with your extension name),
  `Toast` (in-game notifications), `Events`
- **Protocol**: `Send(kind, data)`, `RegisterHandler(kind, handler)`

### Cache APIs (`KMH.Sdk.Client.Apis.*`)

| Interface | Surface |
|-----------|---------|
| `ITreasuryCache` | `HasSnapshot`, `Snapshot`, `LastUpdatedUtc`, `RequestRefresh()` |
| `IMarketplaceCache` | `HasSnapshot`, `Listings`, `LastUpdatedUtc`, `RequestRefresh()`, `TryBuy`, `TryCancel`, `TryPost` (see below) |
| `IQuestCache` | `HasSnapshot`, `Quests`, `LastUpdatedUtc`, `RequestRefresh()`, `TryClaim`, `TrySubmit`, `TryApprove`, `TryCancel`, `TryPostDeliverItem`, `TryPostBounty` |
| `IGuildCache` | `HasSnapshot`, `InGuild`, `Snapshot`, `LastUpdatedUtc`, `RequestRefresh()` |
| `IGuildLeaderboardCache` | `HasSnapshot`, `Guilds`, `LastUpdatedUtc`, `RequestRefresh()` |
| `IPlayerStatsCache` | `HasSnapshot`, `Entries`, `LastUpdatedUtc`, `RequestRefresh()` |
| `ILinkedAccountsCache` | `HasSnapshot`, `IsLinked`, `DiscordDisplayFor`, `FormatUsername`, `LastUpdatedUtc` |
| `IItemLabelResolver` | `LabelFor`, `ResolveStuffedLabel`, `MissingContent` (null when this game can hold the item, otherwise the reason: its def, material or crated building comes from a DLC or mod not active here; ask before offering to buy, bid on or withdraw it) |
| `IAuctionCache` | `HasSnapshot`, `Auctions`, `LastUpdatedUtc`, `RequestRefresh()`, `TryPost`, `TryBid`, `TryCancel` |
| `IWorldCache` | `HasSnapshot`, `Events`, `ServerQuests`, `LastUpdatedUtc`, `RequestRefresh()`, `TryDeliver` |

All snapshot/list reads return immutable record DTOs from
`KMH.Sdk.Client.Records.*`. Mutations are fire-and-forget - the
server responds with a fresh snapshot which triggers the
corresponding `Cache*Updated` event.

### Marketplace prices

Prices are plain silver. `TryPost` takes either a whole number or a
decimal, so both of these list at the price they read as:

```csharp
Marketplace.TryPost("Steel", 50, 100);       // 100 silver
Marketplace.TryPost("Steel", 50, 100.23m);   // 100.23 silver
```

KMH stores prices exactly, down to a thousandth of a silver. A price
finer than that - `100.1234` - is refused rather than rounded, so a
listing never goes up at a price you did not ask for.

Reading a listing back, `UnitPrice` is the exact silver price as a
decimal. `UnitPriceSilver` stays whole-silver and rounds, so a listing
under half a silver reads as `0`. `Visibility` is the listing's own
(`public` or `guild_only`).

The highest price the wire carries is 2,147,483 silver per unit. A
higher price returns `false` from either `TryPost` overload; before
SDK 1.4.0 the whole-number overload clamped it instead.

### Events (`IKmhClientEvents`)

**Lifecycle + cache-refresh** (tag-only — read the refreshed data via the matching `host.<Cache>` property):

```csharp
event Action<KmhServerConnectedEvent>           KmhServerConnected;
event Action<KmhServerDisconnectedEvent>        KmhServerDisconnected;
event Action<TreasuryCacheUpdatedEvent>         TreasuryCacheUpdated;
event Action<MarketplaceCacheUpdatedEvent>      MarketplaceCacheUpdated;
event Action<QuestCacheUpdatedEvent>            QuestCacheUpdated;
event Action<GuildCacheUpdatedEvent>            GuildCacheUpdated;
event Action<GuildLeaderboardCacheUpdatedEvent> GuildLeaderboardCacheUpdated;
event Action<PlayerStatsCacheUpdatedEvent>      PlayerStatsCacheUpdated;
event Action<LinkedAccountsCacheUpdatedEvent>   LinkedAccountsCacheUpdated;
event Action<AuctionCacheUpdatedEvent>          AuctionCacheUpdated;
event Action<WorldCacheUpdatedEvent>            WorldCacheUpdated;
event Action<WantCacheUpdatedEvent>             WantCacheUpdated;
event Action<SiteCacheUpdatedEvent>             SiteCacheUpdated;
event Action<ReputationCacheUpdatedEvent>       ReputationCacheUpdated;
event Action<SeasonArchiveCacheUpdatedEvent>    SeasonArchiveCacheUpdated;
event Action<ChatCacheUpdatedEvent>             ChatCacheUpdated;
event Action<ChatModerationCacheUpdatedEvent>   ChatModerationCacheUpdated;
event Action<MailCacheUpdatedEvent>             MailCacheUpdated;
```

`ChatCacheUpdated` fires for new messages in any channel the local player can see, and
`MailCacheUpdated` when their inbox, unread count, or outgoing escrow changes — so a client
extension can react to chat and mail the same way it reacts to the economy boards.

**Actionable events** (carry a payload — react to a precise moment, not a whole-cache refresh):

```csharp
event Action<KmhGrantReceivedEvent>       GrantReceived;        // a payout landed (silver/items into the colony)
event Action<KmhNotificationReceivedEvent> NotificationReceived; // offline notification: auction won, sale, want filled
event Action<KmhWorldEventFiredEvent>     WorldEventFired;      // a tax holiday / market boom / ... started
event Action<KmhWorldEventEndedEvent>     WorldEventEnded;      // a world event expired / ended (pairs by Id)
```

```csharp
// React to payouts:
host.Events.GrantReceived += e =>
{
    if (e.Kind == "silver") host.Toast.Positive($"+{e.Silver} silver");
};
// Nudge the player during a favourable market window:
host.Events.WorldEventFired += e =>
{
    if (e.Type == "tax_holiday") host.Toast.Positive($"{e.Title} — good time to sell!");
};
```

`GrantReceived` fires for immediate *and* held-then-delivered payouts, so a running total never misses one. `WorldEventFired` is seeded silently on connect — you won't get "fired" for events already running when you joined.

Handlers fire on RimWorld's main thread (snapshot callbacks arrive
via the patch's main-thread queue); an event raised on another thread
reaches you a frame later, still on the main thread. Long-running work
should queue to your own background worker.

**Subscriber-throw protection** is identical to the server side -
one bad handler can't break other extensions or KMH itself.

### Custom wire kinds

```csharp
host.RegisterHandler("myname.auction.snapshot", env =>
{
    int round = env.GetInt("round_number");
    long lot  = env.GetInt("lot_id");
    // update your in-mod UI...
});

// Send a request to the server
host.Send("myname.auction.bid", new { lot_id = 42, amount = 250 });
```

Namespace your kinds so they don't collide with KMH's `kmh.*` or
other extensions.

### Toasts

```csharp
host.Toast.Positive("Trade succeeded!");   // green
host.Toast.Rejected("Insufficient silver."); // yellow
host.Toast.Neutral("Server sent a snapshot.");  // grey
```

### Discord activity (`PresenceProviders`)

Add your own line to the player's Colony Nexus Discord status. Colony Nexus asks every provider every few
seconds on the main thread, ranks the answers with its own (a raid outranks your Medium claim), and sends a
change only when its throttle allows. Return `null` when there is nothing to say.

```csharp
using KMH.Sdk.Client.Apis;

PresenceProviders.Register("myname.outposts", () =>
    OutpostUnderAttack() ? new PresenceClaim { Details = "Defending the outpost", Priority = PresencePriority.High } : null);

PresenceProviders.Unregister("myname.outposts");
```

Claims appear only while the player has gameplay activity turned on. Markup is stripped and each line is
capped at 64 bytes; a provider that throws three times in a row is dropped (`PresenceProviders.ProviderDisabled`
names it), but one you register again under the same id meanwhile is kept. Never put player names, private
messages or anything else the player has not chosen to share in a claim.


## Changes in client SDK 1.4.0 (Colony Nexus v1.4.0)

`KMH.Sdk.Client` is 1.4.0. Nothing was removed from it, so extensions built
against 1.3.1.x keep working.
- `RegisterHandler` calls made in `Register` take effect when it returns; a
  throwing extension is disabled alone and claims no kinds (see
  `IKmhClientExtension`).
- Every event reaches its handler on the main thread.
- `IMarketplaceCache.Listings` reports each listing's real `Visibility`; it
  read `public` for every listing before.
- The whole-number `TryPost` returns `false` above 2,147,483 silver instead of
  clamping the price.
- `TryPostDeliverItem` and `TryPostBounty` send the full quest draft the Post
  Quest window sends, so two different quests with the same title and bounty
  are no longer taken for one repeated post.
- A presence provider registered again while its old instance was failing stays
  registered.
- `ILinkedAccountsCache` is unchanged and still lists only the links made with
  a server's `/kmh link` code. A Discord link a player accepted on that server
  through Colony Nexus Global (new in v1.4.0) is not in it, so `IsLinked` can
  be false for a player whose Discord the server does use.
- Outside the SDK: `MarketplaceHandler.VisibilityPublic` and
  `QuestHandler.QuestVisibilityPublic` in Colony Nexus's own code are gone; code
  that referenced them passes `"public"`.
- The `ClientExtension` template lists RimWorld 1.7, names the real Colony
  Nexus Workshop item and resets its counts when you leave a server.


## License - same as server side

KMH's LICENSE Section 7 permits SDK-using extensions on both sides.
You can write extensions under any license, sell them, keep them
closed-source. You cannot fork KMH source or bundle KMH binaries
inside an extension distribution.

See `KMH-Server-Addon/LICENSE` Section 7 for the full carve-out.


## Pairs nicely with the server SDK

The two SDKs are designed to be used together. A typical
"full-stack" KMH extension is two mods:

1. **Server-side mod**: a .dll dropped in `kmh-extensions/` that
   adds custom wire kinds and persists state in
   `KMH-Data/extensions/<name>/`.
2. **Client-side mod**: a RimWorld mod that subscribes to the
   server's custom wire kinds and shows UI.

Use the same namespace prefix on both sides (e.g.
`myname.auction.*`) and the same `KMH.Sdk.*` record shapes for
your data DTOs to keep the two halves in lockstep.
