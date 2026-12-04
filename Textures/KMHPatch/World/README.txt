KMH world-map marker art
========================

The markers KMH draws on the world map: production sites, guild halls and Frontier
outposts. Separate from Textures/KMHPatch/UI, which is button art for the KMH tab.

Two sets, and they are NOT interchangeable
------------------------------------------

RimWorld draws a world object from two different images:

  WorldObjects/<Name>            the small always-visible dot on the map
  WorldObjects/Expanding/<Name>  the larger icon shown when you zoom out

Every vanilla WorldObjectDef ships both and pairs them (World/WorldObjects/Camp with
World/WorldObjects/Expanding/Camp, and so on). KMH used to point BOTH slots of KMHSite
and KMHGuildHall at a single vanilla quad texture, which is what made KMH markers read
wrong on the world map. Contract check section 43 now fails the build if any KMH def
puts the same image in both slots, names a non-Expanding path in the expanding slot,
uses vanilla art, or names a file that does not exist.

Style: the art in its own colours, state on the rim
---------------------------------------------------

The icon is drawn untinted; tinting it washed a shield into a single-colour blob. State
is the rim RimWorld draws around an expanding icon, in the Colony Nexus palette
(KmhMarkerColors): your sites gold, another player's blue, unclaimed silver (white
while the claim window is open), hostile red, defeated or dormant grey.

Colour is never the only signal. Anything a player must not miss also changes the
label or draw priority - see KmhMarkerArt.LabelFor / PriorityFor.

Drawn for 22 pixels
-------------------

The map draws these at roughly 22px. Anything thinner than ~8px in the 128px source
disappears, and two shapes closer than ~6px merge into one blob. One dominant
silhouette per glyph, and check every new one at 22px before shipping it.

Watch for collisions with the rest of the set, not just legibility. Farmland went
through four rejected drafts for that reason alone: a banded field mirrored Quarry's
pit, a grain ear read as one of Woodland's conifers, a sickle read as a refresh arrow,
and a tied sheaf read as an hourglass. The sprout's ROUND leaves are what separate it -
Woodland's conifers are triangles, and nothing else in the set is round.

Slots
-----

  Farmland    sprout on tilled ground
  Quarry      terraced pit
  Woodland    two conifers
  Ranch       quadruped over a rail
  Roadworks   road narrowing into the distance
  Custom      plain works building
  GuildHall   hall under a banner       (a seat, deliberately not a work site)
  Outpost     watchtower between stakes
  Generic     KMH's diamond             (fallback, and the mark chat uses for KMH sources)

PNG only
--------

Every file here is a 128x128 PNG, like the UI icons. See Textures/KMHPatch/UI/README.txt
for why no .dds ships; contract check section 43 fails the build if one comes back.
