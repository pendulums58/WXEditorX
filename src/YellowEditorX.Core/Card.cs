namespace YellowEditorX.Core;

/// <summary>One language row of texts. Official cards have ja; an orica only ko.</summary>
public sealed class CardText
{
    /// <summary>Ability is the card text: the ability lines (strings kind 0) joined with line breaks. Flavor lives on the first print.</summary>
    public string Name = "", Reading = "", Ability = "", LifeBurst = "", Flavor = "";
    /// <summary>strings rows as read, by idx ("" = an empty slot). Kept so a save without a text edit writes the same idx back.</summary>
    public List<string> Abilities = new(), Strs = new();
    /// <summary>LifeBurst as read, to tell whether it was edited (then the modes in str are taken again).</summary>
    public string ReadLifeBurst = "";

    public bool IsEmpty => Name.Length == 0 && Reading.Length == 0 && Ability.Length == 0 && LifeBurst.Length == 0 && Flavor.Length == 0
                           && Strs.All(s => s.Length == 0);
    public CardText Clone()
    {
        var t = (CardText)MemberwiseClone();
        t.Abilities = new(Abilities); t.Strs = new(Strs);
        return t;
    }
    public bool SameAs(CardText o) =>
        Name == o.Name && Reading == o.Reading && Ability == o.Ability && LifeBurst == o.LifeBurst && Flavor == o.Flavor
        && TrimEnd(Abilities).SequenceEqual(TrimEnd(o.Abilities)) && TrimEnd(Strs).SequenceEqual(TrimEnd(o.Strs));

    static readonly string[] GrantedMarks = { "【常】", "【自】", "【起】", "【出】", "【チーム" };

    /// <summary>
    /// Abilities the text gives to something, written in 「…」 (「」 inside kept) or "…" and starting with 【常】【自】【起】【出】【チーム….
    /// Scripts show them with aux.Stringid, so they go to str.
    /// </summary>
    public static List<string> GrantedAbilities(string text)
    {
        var list = new List<string>();
        void Add(string inner)
        {
            inner = inner.Trim();
            if (GrantedMarks.Any(m => inner.StartsWith(m, StringComparison.Ordinal)) && !list.Contains(inner)) list.Add(inner);
        }
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '「') { if (depth++ == 0) start = i + 1; }
            else if (text[i] == '」' && depth > 0 && --depth == 0) Add(text[start..i]);
        }
        var quoted = text.Split('"');
        for (int i = 1; i < quoted.Length - 1; i += 2) Add(quoted[i]);
        return list;
    }

    /// <summary>The granted abilities of the ability lines (or the text) and the life burst, in order.</summary>
    public List<string> AllGranted() =>
        (Abilities.Count > 0 ? Abilities : new List<string> { Ability }).Append(LifeBurst).SelectMany(GrantedAbilities).Distinct().ToList();

    /// <summary>Without the empty slots at the end (they are not rows).</summary>
    public static List<string> TrimEnd(IEnumerable<string> slots)
    {
        var list = slots.ToList();
        while (list.Count > 0 && list[^1].Length == 0) list.RemoveAt(list.Count - 1);
        return list;
    }
}

/// <summary>One row of prints: an illustration of the card. idx 1 is the main one.</summary>
public sealed class CardPrint
{
    public int Idx = 1;
    /// <summary>Image: the official image URL (an orica's picture is pics\&lt;cid&gt;.png). Flavor: prints.flavor.</summary>
    public string Image = "", Flavor = "";
    /// <summary>cards.formats (the card's bits, the same on every print).</summary>
    public long? Formats;

    public CardPrint Clone() => (CardPrint)MemberwiseClone();
    public bool SameAs(CardPrint o) =>
        Idx == o.Idx && Image == o.Image && Formats == o.Formats && Flavor == o.Flavor;
}

/// <summary>
/// One card of a pack .db: its cards row with the texts (per language), prints and card_meta rows.
/// List columns (kind, class, ...) are JSON arrays in the database and lists here.
/// </summary>
public sealed class Card
{
    public const string Official = "official", Orica = "orica";
    /// <summary>Color bits. 0 = 무색, null = no color at all.</summary>
    public const int White = 1, Red = 2, Blue = 4, Green = 8, Black = 16;
    /// <summary>prints.formats bits (build_db.py). All-star needs no bit: every card can be played there.</summary>
    public const long FormatKey = 1, FormatDiva = 2;
    /// <summary>Level, limit and power use this for ∞.</summary>
    public const long Infinite = -1;

    public long Id;
    public List<string> Kind = new(), Class = new(), LimitCond = new(), Team = new(), Timing = new();
    public long? Color, Level, Limit, Power, Coin;
    /// <summary>Ena costs like "{R}{C}{C}". null (no cost) and "" (a cost of nothing) are both in the official data.</summary>
    public string? CostEna, GrowEna;
    public string CostOther = "", GrowOther = "";
    public bool Guard, LifeBurst;
    public string Source = Orica;
    public long Alias;
    /// <summary>Double-faced cards: Back on the front face, Front on the back face (0 = none).</summary>
    public long Back, Front;
    /// <summary>cards.setcode as stored (JSON list of codes, or ""). Not edited yet.</summary>
    public string SetCode = "";

    public CardText Ko = new(), Ja = new();
    public List<CardPrint> Prints = new();
    // card_meta
    public string Maker = "", Tags = "", Pack = "";
    /// <summary>yyyy-MM-dd or empty.</summary>
    public string Created = "", Modified = "";

    /// <summary>The name shown in lists: ko, or ja for an official card not translated yet.</summary>
    public string Name => Ko.Name.Length > 0 ? Ko.Name : Ja.Name;
    public bool IsOfficial => Source == Official;
    public bool HasMeta => Maker.Length > 0 || Tags.Length > 0 || Pack.Length > 0 || Created.Length > 0 || Modified.Length > 0;

    public Card Clone()
    {
        var c = (Card)MemberwiseClone();
        c.Kind = new(Kind); c.Class = new(Class); c.LimitCond = new(LimitCond); c.Team = new(Team); c.Timing = new(Timing);
        c.Ko = Ko.Clone(); c.Ja = Ja.Clone();
        c.Prints = Prints.Select(p => p.Clone()).ToList();
        return c;
    }

    public bool SameAs(Card? o)
    {
        if (o is null) return false;
        return Id == o.Id && Kind.SequenceEqual(o.Kind) && Class.SequenceEqual(o.Class) && LimitCond.SequenceEqual(o.LimitCond)
            && Team.SequenceEqual(o.Team) && Timing.SequenceEqual(o.Timing)
            && Color == o.Color && Level == o.Level && Limit == o.Limit && Power == o.Power && Coin == o.Coin
            && CostEna == o.CostEna && CostOther == o.CostOther && GrowEna == o.GrowEna && GrowOther == o.GrowOther
            && Guard == o.Guard && LifeBurst == o.LifeBurst && Source == o.Source && Alias == o.Alias
            && Back == o.Back && Front == o.Front && SetCode == o.SetCode
            && Ko.SameAs(o.Ko) && Ja.SameAs(o.Ja)
            && Prints.Count == o.Prints.Count && Prints.Zip(o.Prints).All(p => p.First.SameAs(p.Second))
            && Maker == o.Maker && Tags == o.Tags && Pack == o.Pack && Created == o.Created && Modified == o.Modified;
    }

    public static readonly (int Bit, string Text)[] Colors = { (White, "白"), (Red, "赤"), (Blue, "青"), (Green, "緑"), (Black, "黒") };

    public static string ColorText(long? color)
    {
        if (color == null) return "";
        if (color == 0) return "無";
        return string.Concat(Colors.Where(c => (color & c.Bit) != 0).Select(c => c.Text));
    }

    public static string NumberText(long? v) => v == null ? "" : v == Infinite ? "∞" : v.Value.ToString();
}
