using System.Collections.Generic;
using Newtonsoft.Json;

namespace KMHPatch.Features.Sites.Dto
{
    // Whose quest site holds which tile, and nothing else.
    public class QuestSiteEntry
    {
        [JsonProperty("owner")] public string Owner { get; set; } = "";
        [JsonProperty("layer")] public int LayerId { get; set; } = 0;
        [JsonProperty("tile")]  public int TileId  { get; set; } = -1;
    }

    public class QuestSiteSnapshot
    {
        [JsonProperty("revision")] public long Revision { get; set; } = 0;
        [JsonProperty("sites")]    public List<QuestSiteEntry> Sites { get; set; } = new List<QuestSiteEntry>();
    }
}
