using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using KMHPatch.Diagnostics;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Patches
{
    // RWT sends a new player the world's seed and settings, and their game makes the planet again. A mod that draws terrain, loads a
    // preset or has settings of its own makes another one, with a sea where the host has land. So the land itself goes along, inside
    // the one list of RWT's world file that any version keeps and hands on; a game that does not know the entry skips it.
    internal static class KmhPlanet
    {
        internal const string Entry = "KMH_Planet";
        private const int Format = 1, MaxChars = 12 * 1024 * 1024;
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        // Names on the map belong to RWT's own list, which carries their places but not which tiles they cover.
        private static List<FieldInfo> Fields(PlanetLayer layer)
        {
            var found = new List<FieldInfo>();
            for (Type t = layer.GetType(); t != null && t != typeof(object); t = t.BaseType)
                found.AddRange(t.GetFields(Any | BindingFlags.DeclaredOnly).Where(f => f.FieldType == typeof(byte[]) && f.Name.StartsWith("tile", StringComparison.Ordinal) && f.Name != "tileFeature"));
            return found.OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        }

        private static void Call(PlanetLayer layer, string name) => HarmonyLib.AccessTools.Method(layer.GetType(), name).Invoke(layer, null);

        // The terrain names each kind by a number that depends on the mods loaded, so the numbers go along to be compared.
        private static List<(string, ushort)> Kinds()
            => DefDatabase<BiomeDef>.AllDefs.Cast<Def>().Concat(DefDatabase<RiverDef>.AllDefs).Concat(DefDatabase<RoadDef>.AllDefs).Concat(DefDatabase<TileMutatorDef>.AllDefs)
               .Select(d => (d.GetType().Name + "/" + d.defName, d.shortHash)).ToList();

        internal static string Pack(World world)
        {
            PlanetLayer layer = world.grid.Surface;
            Call(layer, "TilesToRawData");
            using (var ms = new MemoryStream())
            {
                using (var z = new DeflateStream(ms, CompressionLevel.Optimal, true))
                using (var w = new BinaryWriter(z))
                {
                    w.Write(Format);
                    w.Write(layer.TilesCount);
                    List<(string Name, ushort Hash)> kinds = Kinds();
                    w.Write(kinds.Count);
                    foreach ((string name, ushort hash) in kinds) { w.Write(name); w.Write(hash); }
                    var parts = Fields(layer).Select(f => (f.Name, Data: (byte[])f.GetValue(layer))).Where(f => f.Data != null).ToList();
                    w.Write(parts.Count);
                    foreach ((string name, byte[] data) in parts) { w.Write(name); w.Write(data.Length); w.Write(data); }
                    var marks = ModsConfig.OdysseyActive ? world.landmarks.landmarks.Where(l => l.Key.Layer == layer && l.Value?.def != null).ToList() : new List<KeyValuePair<PlanetTile, Landmark>>();
                    w.Write(marks.Count);
                    foreach (KeyValuePair<PlanetTile, Landmark> l in marks) { w.Write(l.Key.tileId); w.Write(l.Value.def.defName); w.Write(l.Value.name ?? ""); w.Write(l.Value.isComboLandmark); }
                }
                return Convert.ToBase64String(ms.ToArray());
            }
        }

        // A tile looks its layer up in the running world, and between making the planet and using it there is none.
        internal static string Unpack(World world, string packed, out bool changed)
        {
            World making = Current.CreatingWorld;
            Current.CreatingWorld = world;
            try { return Apply(world, packed, out changed); }
            finally { Current.CreatingWorld = making; }
        }

        // Everything is read and compared before the first tile changes. Null when the planet is the host's now, else why not.
        private static string Apply(World world, string packed, out bool changed)
        {
            changed = false;
            PlanetLayer layer = world.grid.Surface;
            var data = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var marks = new List<(int Tile, LandmarkDef Def, string Name, bool Combo)>();
            using (var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(packed)), CompressionMode.Decompress))
            using (var r = new BinaryReader(z))
            {
                if (r.ReadInt32() != Format) return "it was sent by a newer Colony Nexus";
                int tiles = r.ReadInt32();
                if (tiles != layer.TilesCount) return $"it has {tiles} tiles and this one {layer.TilesCount}";
                var mine = Kinds().ToDictionary(k => k.Item1, k => k.Item2);
                int kinds = r.ReadInt32();
                for (int i = 0; i < kinds; i++)
                {
                    string name = r.ReadString();
                    ushort hash = r.ReadUInt16();
                    if (!mine.TryGetValue(name, out ushort own)) return $"{name} is not in this game";
                    if (own != hash) return $"{name} has another number in this game";
                }
                int parts = r.ReadInt32();
                for (int i = 0; i < parts; i++)
                {
                    string name = r.ReadString();
                    int length = r.ReadInt32();
                    if (length < 0 || length > 256 * 1024 * 1024) return "it is damaged";
                    byte[] b = r.ReadBytes(length);
                    if (b.Length != length) return "it is damaged";
                    data[name] = b;
                }
                int count = r.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    int tile = r.ReadInt32();
                    LandmarkDef def = DefDatabase<LandmarkDef>.GetNamedSilentFail(r.ReadString());
                    string name = r.ReadString();
                    bool combo = r.ReadBoolean();
                    if (def != null && tile >= 0 && tile < tiles) marks.Add((tile, def, name, combo));
                }
            }
            Call(layer, "TilesToRawData");
            foreach (FieldInfo f in Fields(layer))
            {
                if (!data.TryGetValue(f.Name, out byte[] theirs)) continue;
                byte[] own = (byte[])f.GetValue(layer);
                if (own != null && own.Length == theirs.Length && own.SequenceEqual(theirs)) continue;
                f.SetValue(layer, theirs);
                changed = true;
            }
            if (!changed) return null;
            Call(layer, "RawDataToTiles");
            if (ModsConfig.OdysseyActive)
            {
                foreach (PlanetTile t in world.landmarks.landmarks.Keys.Where(t => t.Layer == layer).ToList()) world.landmarks.landmarks.Remove(t);
                foreach ((int tile, LandmarkDef def, string name, bool combo) in marks)
                {
                    var mark = (Landmark)Activator.CreateInstance(def.workerClass, def);
                    mark.name = name;
                    mark.isComboLandmark = combo;
                    world.landmarks.landmarks[new PlanetTile(tile, layer)] = mark;
                }
            }
            // How hard each tile is to cross was worked out for the land before.
            (HarmonyLib.AccessTools.Method(typeof(WorldPathGrid), "RecalculateAllLayersPathCosts", new Type[0])
             ?? HarmonyLib.AccessTools.Method(typeof(WorldPathGrid), "RecalculateAllPerceivedPathCosts", new Type[0]))?.Invoke(world.pathGrid, null);
            return null;
        }

        private static IList FeaturesOf(object config) => config == null ? null : HarmonyLib.AccessTools.Property(config.GetType(), "Features")?.GetValue(config) as IList;

        internal static void AddTo(object config, World world)
        {
            IList list = FeaturesOf(config);
            if (list == null || world?.grid?.Surface == null) return;
            string packed = Pack(world);
            if (packed.Length > MaxChars) { KmhLog.Warn($"Planet: {packed.Length / 1024 / 1024} MB of terrain is too much to send; new players make it from the seed."); return; }
            Type kind = list.GetType().GetGenericArguments().FirstOrDefault();
            if (kind == null) return;
            object e = Activator.CreateInstance(kind);
            HarmonyLib.AccessTools.Property(kind, "DefName").SetValue(e, Entry);
            HarmonyLib.AccessTools.Property(kind, "Label").SetValue(e, packed);
            HarmonyLib.AccessTools.Property(kind, "DrawCenter")?.SetValue(e, new float[3]);
            list.Add(e);
            KmhLog.Info($"Planet: the server keeps this planet's exact terrain for new players ({packed.Length / 1024} KB).");
        }

        // Taken out of the list as well, so RWT does not look for a map name of that kind.
        internal static string TakeFrom(object config)
        {
            IList list = FeaturesOf(config);
            string packed = null;
            for (int i = (list?.Count ?? 0) - 1; i >= 0; i--)
            {
                object e = list[i];
                if (e == null || !Equals(HarmonyLib.AccessTools.Property(e.GetType(), "DefName")?.GetValue(e), Entry)) continue;
                packed = HarmonyLib.AccessTools.Property(e.GetType(), "Label")?.GetValue(e) as string;
                list.RemoveAt(i);
            }
            return packed;
        }
    }
}
