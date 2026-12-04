KMH in-game button icons
========================

The icons RimWorld draws on KMH's tab + dialog buttons. They ship as 128px
coloured PNGs (Noto Emoji); the buttons draw them at ~22px, untinted, so colour
shows. Drop a replacement PNG with the same name to override.

Slots (filename = "KMHPatch/UI/<name>.png"):

  Destinations   Guild       Quests       Marketplace   Treasury
                 Sites       Roadworks    Comms         World
                 Leaderboard
  Actions        Buy         Post         Cancel        Claim
                 Submit      Approve      Deposit       Withdraw
  Tools          Ping        Log          About

One icon per first-class destination; actions are shared across dialogs by meaning
(Deposit = value in, Withdraw = value back, Claim = take a slot, and so on), so the
same glyph means the same thing everywhere.

Missing files are fine - those buttons fall back to text. The boot log prints
"Textures: N/20 icons loaded" so you can confirm what resolved.

PNG only
--------
Every icon ships as a 128x128 PNG and nothing else. RimWorld's DDS loader reads rows
bottom-up, so a .dds packed from a PNG renders upside down unless it is stored flipped;
Comms, Roadworks, Sites and World once shipped that way. Contract check section 43
fails the build if a .dds or .dds.zstd comes back.
