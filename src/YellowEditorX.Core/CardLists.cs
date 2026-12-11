using System.Text.Json;
using System.Text.Json.Serialization;

namespace YellowEditorX.Core;

/// <summary>A button that adds an icon code to the ability text.</summary>
public sealed record SymbolButton(string Label, string Code, string Tip);

/// <summary>
/// One format of data\formats.json: a bit of cards.formats. 1 (키) and 2 (디바) are official; others are for a
/// WXCore formats\*.lua that checks the bit.
/// </summary>
public sealed class FormatDef
{
    [JsonPropertyName("bit")] public long Bit { get; set; }
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonIgnore] public bool IsOfficial => Bit == Card.FormatKey || Bit == Card.FormatDiva;
    [JsonIgnore] public string BitText => $"{Bit} (1 << {System.Numerics.BitOperations.Log2((ulong)Bit)})";
    [JsonIgnore] public string ScopeText => IsOfficial ? "공식" : "커스텀";
}

/// <summary>
/// Choices for the list fields, from data\lists.json (values of the official wixoss.db, most used first).
/// Values a pack uses that aren't there are added when the pack is opened.
/// </summary>
public sealed class CardLists
{
    /// <summary>Class holds the signi classes, LrigType the lrig types; both are stored in cards.class.</summary>
    public List<string> Kind = new(), Class = new(), LrigType = new(), LimitCond = new(), Team = new(), Timing = new();

    /// <summary>Format chips, by bit (data\formats.json).</summary>
    public List<FormatDef> Formats = DefaultFormats();

    public static List<FormatDef> DefaultFormats() => new()
    {
        new FormatDef { Bit = Card.FormatKey, Id = "key", Name = "키 셀렉션" },
        new FormatDef { Bit = Card.FormatDiva, Id = "diva", Name = "디바 셀렉션" },
    };

    /// <summary>One bit from 1 to 1 &lt;&lt; 30.</summary>
    public static bool IsFormatBit(long bit) => bit > 0 && bit <= 1L << 30 && (bit & (bit - 1)) == 0;

    /// <summary>The lowest free bit for a new format, or 0 when none is left.</summary>
    public long NextFormatBit()
    {
        for (int shift = 2; shift <= 30; shift++)
            if (Formats.All(f => f.Bit != 1L << shift)) return 1L << shift;
        return 0;
    }

    /// <summary>The official two always come first, whatever the file says.</summary>
    public void LoadFormats(string path)
    {
        var list = DefaultFormats();
        if (File.Exists(path))
            foreach (var f in JsonSerializer.Deserialize<List<FormatDef>>(File.ReadAllText(path)) ?? new())
                if (IsFormatBit(f.Bit) && !f.IsOfficial && list.All(x => x.Bit != f.Bit)) list.Add(f);
        Formats = list.OrderBy(f => f.Bit).ToList();
    }

    public void SaveFormats(string path) =>
        File.WriteAllText(path, JsonSerializer.Serialize(Formats.OrderBy(f => f.Bit),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");

    /// <summary>Kinds whose class column is a lrig type.</summary>
    public static readonly string[] LrigKinds = { "ルリグ", "アシストルリグ" };

    public static CardLists Load(string path) => Parse(File.ReadAllText(path));

    public static CardLists Parse(string json)
    {
        var map = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(json) ?? new();
        List<string> Get(string key) => map.TryGetValue(key, out var v) ? v : new();
        return new CardLists
        {
            Kind = Get("kind"), Class = Get("class"), LrigType = Get("lrig_type"), LimitCond = Get("limit_cond"), Team = Get("team"),
            Timing = Get("timing"),
        };
    }

    /// <summary>Adds what the cards use and the lists don't have yet. Returns how many were added.</summary>
    public int AddFrom(IEnumerable<Card> cards)
    {
        int n = 0;
        void Add(List<string> list, IEnumerable<string> values)
        {
            foreach (var v in values)
                if (v.Length > 0 && !list.Contains(v)) { list.Add(v); n++; }
        }
        foreach (var c in cards)
        {
            Add(Kind, c.Kind); Add(LimitCond, c.LimitCond); Add(Team, c.Team); Add(Timing, c.Timing);
            Add(c.Kind.Any(LrigKinds.Contains) ? LrigType : Class, c.Class);
        }
        return n;
    }

    /// <summary>data\symbols.json: [{"label": "白", "code": "《白》", "tip": "..."}, ...] in button order.</summary>
    public static List<SymbolButton> LoadSymbols(string path)
    {
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        return JsonSerializer.Deserialize<List<SymbolButton>>(File.ReadAllText(path), opts) ?? new();
    }
}
