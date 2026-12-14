using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Patches
{
    // RWT keeps a transfer's things only as serialized text in memory; what Colony Nexus holds back for a player lives here, in the save.
    public class WorldComponent_KmhTransfers : WorldComponent
    {
        internal const string Queued = "queued", Returning = "returning", Parked = "parked", Sent = "sent", Received = "received";
        private const int MaxSent = 40, MaxReceived = 200;

        internal sealed class Entry : IExposable
        {
            // The server's id for this one copy: identical gifts share a hash, never an id.
            public string Kind = "", Hash = "", Note = "", Id = "";
            public int Mode, FromTile = -1, ToTile = -1;
            public long Utc;
            public List<string> Things = new List<string>(), Pawns = new List<string>();

            public void ExposeData()
            {
                Scribe_Values.Look(ref Kind, "kind", "");
                Scribe_Values.Look(ref Hash, "hash", "");
                Scribe_Values.Look(ref Id, "id", "");
                Scribe_Values.Look(ref Note, "note", "");
                Scribe_Values.Look(ref Mode, "mode");
                Scribe_Values.Look(ref FromTile, "from", -1);
                Scribe_Values.Look(ref ToTile, "to", -1);
                Scribe_Values.Look(ref Utc, "utc");
                Scribe_Collections.Look(ref Things, "things", LookMode.Value);
                Scribe_Collections.Look(ref Pawns, "pawns", LookMode.Value);
                if (Scribe.mode == LoadSaveMode.PostLoadInit)
                {
                    Things ??= new List<string>();
                    Pawns ??= new List<string>();
                    Id ??= "";
                }
            }

            public bool Empty => Things.Count == 0 && Pawns.Count == 0;
        }

        private List<Entry> _entries = new List<Entry>();

        public WorldComponent_KmhTransfers(World world) : base(world) { }

        public static WorldComponent_KmhTransfers Instance => Find.World?.GetComponent<WorldComponent_KmhTransfers>();

        public override void ExposeData()
        {
            Scribe_Collections.Look(ref _entries, "kmhTransfers", LookMode.Deep);
            if (Scribe.mode == LoadSaveMode.PostLoadInit) _entries ??= new List<Entry>();
        }

        internal IEnumerable<Entry> Of(string kind) => _entries.Where(e => e.Kind == kind);
        internal Entry First(string kind) => _entries.FirstOrDefault(e => e.Kind == kind);
        internal bool Has(string kind, string hash) => _entries.Any(e => e.Kind == kind && e.Hash == hash);
        internal int Count(string kind) => _entries.Count(e => e.Kind == kind);

        internal Entry Add(string kind, int mode, int from, int to, IEnumerable<string> things, IEnumerable<string> pawns, string note = "", string id = "")
        {
            var e = new Entry { Kind = kind, Mode = mode, FromTile = from, ToTile = to, Note = note ?? "", Id = id ?? "", Utc = DateTime.UtcNow.Ticks,
                                Things = things?.ToList() ?? new List<string>(), Pawns = pawns?.ToList() ?? new List<string>() };
            e.Hash = KmhManifestHash.Of(e.Things, e.Pawns);
            _entries.Add(e);
            Trim(Sent, MaxSent);
            Trim(Received, MaxReceived);
            return e;
        }

        // One entry per copy where the server named it; a copy without an id can only be told apart by its contents.
        internal void Remember(string kind, string hash, int mode, int from, int to, string note = "", string id = "")
        {
            if (string.IsNullOrEmpty(hash)) return;
            if (string.IsNullOrEmpty(id) ? Has(kind, hash) : _entries.Any(e => e.Kind == kind && e.Id == id)) return;
            _entries.Add(new Entry { Kind = kind, Hash = hash, Mode = mode, FromTile = from, ToTile = to, Note = note ?? "", Id = id ?? "", Utc = DateTime.UtcNow.Ticks });
            Trim(kind, kind == Sent ? MaxSent : MaxReceived);
        }

        internal Entry Lookup(string kind, string hash) => _entries.FirstOrDefault(e => e.Kind == kind && e.Hash == hash);

        // What this save holds of one delivery: settled first, else still held here.
        internal Entry ById(string id)
            => string.IsNullOrEmpty(id) ? null
             : _entries.FirstOrDefault(e => e.Kind == Received && e.Id == id) ?? _entries.FirstOrDefault(e => (e.Kind == Queued || e.Kind == "open") && e.Id == id);

        internal bool Remove(Entry e) => _entries.Remove(e);

        internal Entry Take(string kind, string hash)
        {
            Entry e = _entries.FirstOrDefault(x => x.Kind == kind && x.Hash == hash);
            if (e != null) _entries.Remove(e);
            return e;
        }

        private void Trim(string kind, int max)
        {
            int over = _entries.Count(e => e.Kind == kind) - max;
            for (int i = 0; i < _entries.Count && over > 0;)
            {
                if (_entries[i].Kind == kind) { _entries.RemoveAt(i); over--; }
                else i++;
            }
        }
    }

    // The server computes the same value from the same packet, so an acknowledgement names a transfer without resending it.
    internal static class KmhManifestHash
    {
        private static readonly byte[] Zero = { 0 };

        internal static string Of(IList<string> things, IList<string> pawns)
        {
            using (SHA256 sha = SHA256.Create())
            {
                Block(sha, "T" + (things?.Count ?? 0) + "\n");
                if (things != null) foreach (string s in things) { Block(sha, s ?? ""); sha.TransformBlock(Zero, 0, 1, null, 0); }
                Block(sha, "P" + (pawns?.Count ?? 0) + "\n");
                if (pawns != null) foreach (string s in pawns) { Block(sha, s ?? ""); sha.TransformBlock(Zero, 0, 1, null, 0); }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var sb = new StringBuilder(32);
                for (int i = 0; i < 16; i++) sb.Append(sha.Hash[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static void Block(SHA256 sha, string s)
        {
            byte[] b = Encoding.UTF8.GetBytes(s);
            sha.TransformBlock(b, 0, b.Length, null, 0);
        }
    }
}
