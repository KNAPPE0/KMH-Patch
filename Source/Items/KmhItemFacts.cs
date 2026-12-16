using System.Collections.Generic;
using System.ComponentModel;
using Newtonsoft.Json;

namespace KMHPatch.Items
{
    // Mirror of the addon's KmhItemFacts: what stored goods are made of and how fresh they are, derived by the server.
    public sealed class KmhItemFacts
    {
        [JsonProperty("ingredients", NullValueHandling = NullValueHandling.Ignore)] public List<string> Ingredients { get; set; }
        [JsonProperty("rot_min", DefaultValueHandling = DefaultValueHandling.Ignore)][DefaultValue(-1L)] public long RotMin { get; set; } = -1;
        [JsonProperty("rot_max", DefaultValueHandling = DefaultValueHandling.Ignore)][DefaultValue(-1L)] public long RotMax { get; set; } = -1;
        [JsonProperty("hp_min", DefaultValueHandling = DefaultValueHandling.Ignore)][DefaultValue(-1)] public int HpMin { get; set; } = -1;
        [JsonProperty("hp_max", DefaultValueHandling = DefaultValueHandling.Ignore)][DefaultValue(-1)] public int HpMax { get; set; } = -1;
        [JsonProperty("qty_step", DefaultValueHandling = DefaultValueHandling.Ignore)][DefaultValue(1)] public int QtyStep { get; set; } = 1;
    }
}
