using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace YellowEditorX.Core;

public abstract class Notifier : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>One toggle chip: a kind, a color or a timing.</summary>
public sealed class FlagOption : Notifier
{
    readonly Action<FlagOption> changed;
    bool isChecked;
    public long Value { get; }
    public string Text { get; }
    public FlagOption(long value, string text, Action<FlagOption> changed)
    {
        Value = value;
        Text = text;
        this.changed = changed;
    }
    public bool IsChecked
    {
        get => isChecked;
        set { if (Set(ref isChecked, value)) changed(this); }
    }
    internal void SetSilently(bool v) => Set(ref isChecked, v, nameof(IsChecked));
}

/// <summary>One strings row being edited: an ability line or a str. idx is fixed (scripts point at it).</summary>
public sealed class StringSlot : Notifier
{
    readonly Action<StringSlot> changed;
    string text;
    public int Idx { get; }
    string ja;
    /// <summary>The ja row of the same idx (official cards). Not typed in; only the granted ability extraction fills it.</summary>
    public string Ja { get => ja; internal set { if (Set(ref ja, value)) Raise(nameof(HasJa)); } }
    public bool HasJa => ja.Length > 0;

    public StringSlot(int idx, string text, string ja, Action<StringSlot> changed)
    {
        Idx = idx; this.text = text; this.ja = ja; this.changed = changed;
    }
    public string Text { get => text; set { if (Set(ref text, value ?? "")) changed(this); } }
    internal void SetSilently(string v) => Set(ref text, v, nameof(Text));
}

/// <summary>One row of the print list, as typed.</summary>
public sealed class PrintRow : Notifier
{
    readonly Action changed;
    int idx;
    string image = "";
    /// <summary>Format bits of this print. Edited for the whole card (see <see cref="EditorModel.FormatKey"/>).</summary>
    public long? Formats;
    /// <summary>prints.flavor; the first print's is edited as the card's flavor text.</summary>
    public string Flavor = "";

    public PrintRow(CardPrint p, Action changed)
    {
        this.changed = changed;
        idx = p.Idx; image = p.Image;
        Formats = p.Formats;
        Flavor = p.Flavor;
    }

    void S(ref string f, string? v, [CallerMemberName] string? name = null) { if (Set(ref f, v ?? "", name)) changed(); }
    public int Idx { get => idx; internal set { if (Set(ref idx, value)) changed(); } }
    /// <summary>The official image URL; empty for an orica (its picture is pics\&lt;cid&gt;.png).</summary>
    public string Image { get => image; set => S(ref image, value); }

    public CardPrint ToPrint() => new()
    {
        Idx = idx, Image = image.Trim(), Formats = Formats, Flavor = Flavor,
    };
}

/// <summary>
/// Everything the editor shows for one card. Fields are kept as the user typed them;
/// ToCard() turns them back into database rows.
/// </summary>
public sealed class EditorModel : Notifier
{
    public CardLists Lists { get; }
    public ObservableCollection<FlagOption> Kinds { get; } = new();
    public List<FlagOption> Colors { get; } = new();
    public ObservableCollection<FlagOption> Timings { get; } = new();
    /// <summary>Format chips from <see cref="CardLists.Formats"/>; bits without a chip are kept as they are.</summary>
    public ObservableCollection<FlagOption> Formats { get; } = new();
    public ObservableCollection<PrintRow> Prints { get; } = new();
    /// <summary>strings kind 0, by idx. A line removed in the middle stays as an empty slot.</summary>
    public ObservableCollection<StringSlot> AbilityLines { get; } = new();
    /// <summary>strings kind 1: always <see cref="CardDb.MaxStr"/> slots.</summary>
    public ObservableCollection<StringSlot> StrSlots { get; } = new();

    const long Colorless = 0x100;

    string code = "", alias = "", back = "", name = "", reading = "", lbText = "", flavor = "";
    string level = "", limit = "", power = "", coin = "";
    string costEna = "", costOther = "", growEna = "", growOther = "";
    string classes = "", limitCond = "", team = "";
    string maker = "", tags = "", pack = "", created = "", modified = "";
    bool guard, lifeBurst, strsAuto;
    /// <summary>How many slots at the front of str the modes took at the last fill (or as read).</summary>
    int modesInStr;
    string source = Card.Orica;
    CardText ja = new();
    /// <summary>The card as loaded: an emptied cost goes back to its null or "", and list order is kept.</summary>
    Card loaded = new();
    PrintRow? selectedPrint;
    bool loading, isDirty;
    Card baseline = new();

    /// <summary>The card as it is in the database, or null for a card that hasn't been saved yet.</summary>
    public Card? Original { get; private set; }

    public event Action? Changed;

    public EditorModel(CardLists lists)
    {
        Lists = lists;
        foreach (var k in lists.Kind) AddChip(Kinds, k, OnKindChanged);
        foreach (var (bit, text) in Card.Colors) Colors.Add(new FlagOption(bit, text, OnColorChanged));
        Colors.Add(new FlagOption(Colorless, "無", OnColorChanged));
        foreach (var t in lists.Timing) AddChip(Timings, t, _ => OnChanged());
        RefreshFormats();
        Prints.CollectionChanged += (_, _) => { Renumber(); RaiseFormats(); OnChanged(); };
        AbilityLines.CollectionChanged += (_, _) => OnLineChanged(null);
        Load(null);
    }

    static void AddChip(ObservableCollection<FlagOption> chips, string text, Action<FlagOption> changed)
    {
        if (chips.All(c => c.Text != text)) chips.Add(new FlagOption(chips.Count, text, changed));
    }

    #region fields
    void S(ref string f, string? v, [CallerMemberName] string? name = null) { if (Set(ref f, v ?? "", name)) OnChanged(); }
    public string Code { get => code; set => S(ref code, value); }
    public string Alias { get => alias; set => S(ref alias, value); }
    /// <summary>양면 카드의 앞면이면 뒷면 코드(cards.back). 뒷면이면 <see cref="FrontText"/>로 앞면을 보여 준다.</summary>
    public string Back { get => back; set => S(ref back, value); }
    public string FrontText => loaded.Front == 0 ? "" : $"앞면: {loaded.Front}";
    public string Name { get => name; set => S(ref name, value); }
    public string Reading { get => reading; set => S(ref reading, value); }
    /// <summary>The card text: the ability lines joined (texts preview; strings rows are the lines).</summary>
    public string Ability => string.Join("\r\n", AbilityLines.Select(l => l.Text).Where(t => t.Length > 0));
    public string AbilityCount => Ability.Length == 0 ? "" : $"{Ability.Replace("\r\n", "\n").Length}자";
    public string LbText
    {
        get => lbText;
        set { if (Set(ref lbText, value ?? "")) { if (strsAuto && !loading) FillModes(); OnChanged(); } }
    }
    /// <summary>While on, the modes (①②) of the ability lines and the life burst fill str like build_db.py. Typing in str turns it off.</summary>
    public bool StrsAuto
    {
        get => strsAuto;
        set { if (Set(ref strsAuto, value)) { if (value) FillModes(); OnChanged(); } }
    }
    public string Flavor { get => flavor; set => S(ref flavor, value); }
    public string Level { get => level; set => S(ref level, value); }
    public string Limit { get => limit; set => S(ref limit, value); }
    public string Power { get => power; set => S(ref power, value); }
    public string Coin { get => coin; set => S(ref coin, value); }
    public string CostEna { get => costEna; set => S(ref costEna, value); }
    public string CostOther { get => costOther; set => S(ref costOther, value); }
    public string GrowEna { get => growEna; set => S(ref growEna, value); }
    public string GrowOther { get => growOther; set => S(ref growOther, value); }
    /// <summary>List fields are typed as "a, b".</summary>
    public string Classes { get => classes; set => S(ref classes, value); }
    public string LimitCond { get => limitCond; set => S(ref limitCond, value); }
    public string Team { get => team; set => S(ref team, value); }
    public string Maker { get => maker; set => S(ref maker, value); }
    public string Tags { get => tags; set => S(ref tags, value); }
    public string Pack { get => pack; set => S(ref pack, value); }
    public string Created { get => created; set => S(ref created, value); }
    public string Modified { get => modified; set => S(ref modified, value); }
    public bool Guard { get => guard; set { if (Set(ref guard, value)) OnChanged(); } }
    public bool LifeBurst { get => lifeBurst; set { if (Set(ref lifeBurst, value)) OnChanged(); } }

    // A card can be played in a format when any of its prints is marked for it, so the formats are shown
    // for the whole card; changing one sets it on every print.
    long CardFormats => Prints.Aggregate(0L, (f, p) => f | (p.Formats ?? 0));
    public bool FormatKey { get => (CardFormats & Card.FormatKey) != 0; set => SetFormat(Card.FormatKey, value); }
    public bool FormatDiva { get => (CardFormats & Card.FormatDiva) != 0; set => SetFormat(Card.FormatDiva, value); }

    void SetFormat(long bit, bool on)
    {
        long f = on ? CardFormats | bit : CardFormats & ~bit;
        foreach (var p in Prints) p.Formats = f;
        RaiseFormats();
        OnChanged();
    }

    void RaiseFormats()
    {
        Raise(nameof(FormatKey));
        Raise(nameof(FormatDiva));
        foreach (var f in Formats) f.SetSilently((CardFormats & f.Value) != 0);
    }

    /// <summary>Makes the chips again after data\formats.json changed.</summary>
    public void RefreshFormats()
    {
        Formats.Clear();
        foreach (var d in Lists.Formats)
            Formats.Add(new FlagOption(d.Bit, d.Name.Length > 0 ? d.Name : d.Id, f => SetFormat(f.Value, f.IsChecked)));
        RaiseFormats();
    }

    /// <summary>Signi classes and lrig types share the class column; the kind says which one it is.</summary>
    bool IsLrig => Kinds.Any(k => k.IsChecked && CardLists.LrigKinds.Contains(k.Text));
    public string ClassLabel => IsLrig ? "루리그 타입" : "클래스";
    public List<string> ClassChoices => IsLrig ? Lists.LrigType : Lists.Class;

    public bool IsOfficial => source == Card.Official;
    public string SourceText => IsOfficial ? "공식" : "오리카";
    // The ja text of an official card, read-only.
    public bool HasJa => !ja.IsEmpty;
    public string JaName => ja.Name;
    public string JaReading => ja.Reading;
    public string JaAbility => ja.Ability;
    public string JaLbText => ja.LifeBurst;
    public string JaFlavor => ja.Flavor;

    public PrintRow? SelectedPrint { get => selectedPrint; set => Set(ref selectedPrint, value); }
    /// <summary>idx of the shown picture: the chosen print, else 1.</summary>
    public int PictureIdx => selectedPrint?.Idx ?? 1;

    public bool IsDirty { get => isDirty; private set => Set(ref isDirty, value); }
    public bool IsNew => Original == null;
    /// <summary>Changes, or a new card with something typed in, that would be lost by showing another card.</summary>
    public bool HasUnsavedWork => IsDirty || IsNew && (name.Trim().Length > 0 || Ability.Trim().Length > 0);
    #endregion

    #region which fields a kind uses
    // Taken from what the official cards fill in. A field that has a value is shown whatever the kind,
    // and every field is shown while no kind is chosen.
    static readonly string[] LevelKinds = { "シグニ", "ルリグ", "アシストルリグ", "レゾナ" };
    static readonly string[] LimitKinds = { "ルリグ", "アシストルリグ", "シグニ", "レゾナ" };
    static readonly string[] UsageLimitKinds = { "シグニ", "レゾナ" };
    static readonly string[] PowerKinds = { "シグニ", "レゾナ" };
    static readonly string[] CostKinds = { "アーツ", "スペル", "ピース", "キー" };
    static readonly string[] GrowKinds = { "ルリグ", "アシストルリグ" };
    static readonly string[] ClassKinds = { "シグニ", "ルリグ", "アシストルリグ", "レゾナ" };
    static readonly string[] TeamKinds = { "ルリグ", "アシストルリグ" };
    static readonly string[] CoinKinds = { "ルリグ" };
    static readonly string[] GuardKinds = { "シグニ" };
    static readonly string[] LbKinds = { "シグニ", "スペル" };
    static readonly string[] TimingKinds = { "アーツ", "アシストルリグ", "ピース" };
    static readonly string[] LimitCondKinds = { "シグニ", "アーツ", "スペル", "キー", "レゾナ" };

    bool Uses(string[] kinds, bool hasValue) =>
        hasValue || Kinds.All(k => !k.IsChecked) || Kinds.Any(k => k.IsChecked && kinds.Contains(k.Text));

    public bool ShowLevel => Uses(LevelKinds, level.Trim().Length > 0);
    public bool ShowLimit => Uses(LimitKinds, limit.Trim().Length > 0);
    /// <summary>루리그는 리미트, 시그니·레조나는 사용 리미트(낼 때 레벨 대신 리미트에 더하는 값, 비우면 레벨).</summary>
    public string LimitLabel => Kinds.Any(k => k.IsChecked && UsageLimitKinds.Contains(k.Text)) ? "사용 리미트" : "리미트";
    public bool ShowPower => Uses(PowerKinds, power.Trim().Length > 0);
    public bool ShowCost => Uses(CostKinds, costEna.Trim().Length > 0 || costOther.Trim().Length > 0);
    public bool ShowGrow => Uses(GrowKinds, growEna.Trim().Length > 0 || growOther.Trim().Length > 0);
    public bool ShowClass => Uses(ClassKinds, classes.Trim().Length > 0);
    public bool ShowTeam => Uses(TeamKinds, team.Trim().Length > 0);
    public bool ShowCoin => Uses(CoinKinds, coin.Trim().Length > 0);
    public bool ShowGuard => Uses(GuardKinds, guard);
    public bool ShowLifeBurst => Uses(LbKinds, lifeBurst || lbText.Trim().Length > 0);
    public bool ShowTiming => Uses(TimingKinds, Timings.Any(t => t.IsChecked));
    public bool ShowLimitCond => Uses(LimitCondKinds, limitCond.Trim().Length > 0);
    public bool ShowCostRow => ShowCost || ShowGrow;
    public bool ShowOtherRow => ShowTiming || ShowGuard || ShowLifeBurst;

    static readonly string[] ShowNames =
    {
        nameof(ShowLevel), nameof(ShowLimit), nameof(ShowPower), nameof(ShowCost), nameof(ShowGrow), nameof(ShowClass),
        nameof(ShowTeam), nameof(ShowCoin), nameof(ShowGuard), nameof(ShowLifeBurst), nameof(ShowTiming), nameof(ShowLimitCond),
        nameof(ShowCostRow), nameof(ShowOtherRow), nameof(LimitLabel),
    };
    #endregion

    void OnKindChanged(FlagOption _)
    {
        foreach (var n in ShowNames) Raise(n);
        Raise(nameof(ClassLabel));
        Raise(nameof(ClassChoices));
        OnChanged();
    }

    void OnColorChanged(FlagOption o)
    {
        // 無 and the colors exclude each other.
        if (!loading && o.IsChecked)
            foreach (var c in Colors)
                if (c != o && (o.Value == Colorless || c.Value == Colorless)) c.SetSilently(false);
        OnChanged();
    }

    void OnChanged()
    {
        if (loading) return;
        IsDirty = !ToCard().SameAs(baseline);
        Changed?.Invoke();
    }

    /// <summary>Shows a card. Pass a card that is in the database as fromDb so saving knows to update it.</summary>
    public void Load(Card? c, bool fromDb = true)
    {
        loading = true;
        Original = c != null && fromDb ? c.Clone() : null;
        c ??= new Card();
        loaded = c.Clone();
        source = c.Source.Length > 0 ? c.Source : Card.Orica;
        Code = c.Id == 0 ? "" : c.Id.ToString();
        Alias = c.Alias == 0 ? "" : c.Alias.ToString();
        Back = c.Back == 0 ? "" : c.Back.ToString();
        Name = c.Ko.Name; Reading = c.Ko.Reading; LbText = c.Ko.LifeBurst; Flavor = c.Ko.Flavor;
        ja = c.Ja.Clone();
        LoadStrings(c.Ko);

        foreach (var k in c.Kind) AddChip(Kinds, k, OnKindChanged);
        foreach (var k in Kinds) k.SetSilently(c.Kind.Contains(k.Text));
        foreach (var t in c.Timing) AddChip(Timings, t, _ => OnChanged());
        foreach (var t in Timings) t.SetSilently(c.Timing.Contains(t.Text));
        foreach (var col in Colors)
            col.SetSilently(c.Color != null && (col.Value == Colorless ? c.Color == 0 : (c.Color & col.Value) != 0));

        Level = Card.NumberText(c.Level); Limit = Card.NumberText(c.Limit); Power = Card.NumberText(c.Power); Coin = Card.NumberText(c.Coin);
        CostEna = c.CostEna ?? ""; CostOther = c.CostOther; GrowEna = c.GrowEna ?? ""; GrowOther = c.GrowOther;
        Classes = JoinList(c.Class); LimitCond = JoinList(c.LimitCond); Team = JoinList(c.Team);
        Guard = c.Guard; LifeBurst = c.LifeBurst;
        Maker = c.Maker; Tags = c.Tags; Pack = c.Pack; Created = c.Created; Modified = c.Modified;

        Prints.Clear();
        foreach (var p in c.Prints) Prints.Add(new PrintRow(p, OnChanged));
        SelectedPrint = Prints.FirstOrDefault();

        foreach (var n in new[] { nameof(IsOfficial), nameof(SourceText), nameof(HasJa), nameof(JaName), nameof(JaReading),
                                  nameof(JaAbility), nameof(JaLbText), nameof(JaFlavor), nameof(ClassLabel), nameof(ClassChoices),
                                  nameof(Ability), nameof(AbilityCount), nameof(StrsAuto),
                                  nameof(FormatKey), nameof(FormatDiva) }.Concat(ShowNames))
            Raise(n);
        loading = false;
        baseline = ToCard();
        IsDirty = false;
        Raise(nameof(IsNew));
        Changed?.Invoke();
    }

    /// <summary>Marks the current contents as saved (after writing them to the database).</summary>
    public void MarkSaved(Card saved)
    {
        Original = saved.Clone();
        loading = true;
        Created = saved.Created;
        Modified = saved.Modified;
        loading = false;
        baseline = ToCard();
        IsDirty = false;
        Raise(nameof(IsNew));
    }

    #region list fields and prints
    public const string ListSeparator = ", ";
    public static string JoinList(IEnumerable<string> list) => string.Join(ListSeparator, list);
    public static List<string> SplitList(string s) =>
        s.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();

    /// <summary>Adds a choice from the drop-down to a list field ("Classes", "LimitCond" or "Team").</summary>
    #region strings
    void LoadStrings(CardText ko)
    {
        // A card made in code may only have the text; it is split like build_db.py.
        var lines = ko.Abilities.Count > 0 || ko.Ability.Length == 0 ? ko.Abilities
                  : CardDb.SplitAbilities(ko.Ability).Select(CardDb.NormalizeNewlines).ToList();
        AbilityLines.Clear();
        for (int i = 0; i < Math.Max(lines.Count, ja.Abilities.Count); i++)
            AbilityLines.Add(new StringSlot(i, At(lines, i), At(ja.Abilities, i), OnLineChanged));
        StrSlots.Clear();
        for (int i = 0; i < Math.Max(CardDb.MaxStr, ko.Strs.Count); i++)
            StrSlots.Add(new StringSlot(i, At(ko.Strs, i), At(ja.Strs, i), OnStrChanged));
        // Auto only when str is what auto would give, so loading never changes a card.
        modesInStr = CardDb.ModeCount(Ability, lbText);
        strsAuto = CardText.TrimEnd(ko.Strs).SequenceEqual(AutoStrs());
    }

    static string At(List<string> list, int i) => i < list.Count ? list[i] : "";

    void OnLineChanged(StringSlot? _)
    {
        if (loading) return;
        if (strsAuto) FillModes();
        Raise(nameof(Ability));
        Raise(nameof(AbilityCount));
        OnChanged();
    }

    void OnStrChanged(StringSlot _)
    {
        if (loading) return;
        if (strsAuto) { strsAuto = false; Raise(nameof(StrsAuto)); }
        OnChanged();
    }

    /// <summary>build_db.py: the modes of the text, then of the life burst, then the strs after the old modes.</summary>
    List<string> AutoStrs() =>
        CardDb.Modes(Ability.Replace("\r\n", "\n")).Concat(CardDb.Modes(lbText.Replace("\r\n", "\n")))
            .Concat(StrSlots.Skip(modesInStr).Select(s => s.Text).Where(t => t.Length > 0)).ToList();

    void FillModes()
    {
        var list = AutoStrs();
        for (int i = 0; i < StrSlots.Count; i++) StrSlots[i].SetSilently(At(list, i));
        modesInStr = CardDb.ModeCount(Ability, lbText);
    }

    /// <summary>
    /// The granted abilities (「【常】…」 and so on) of the lines and the life burst go to the str slots after the last used
    /// one, so no idx moves; ones already in str are skipped. An official card gets its ja ones beside them. Returns how many.
    /// </summary>
    public int ExtractGranted()
    {
        var ko = AbilityLines.Select(l => l.Text).Append(lbText).SelectMany(CardText.GrantedAbilities).Distinct().ToList();
        var jaList = ja.AllGranted();
        int next = StrSlots.LastOrDefault(s => s.Text.Length > 0 || s.Ja.Length > 0) is { } last ? last.Idx + 1 : 0;
        int added = 0;
        for (int i = 0; i < Math.Max(ko.Count, jaList.Count) && next < StrSlots.Count; i++)
        {
            string k = At(ko, i), j = At(jaList, i);
            if (k.Length > 0 && StrSlots.Any(s => s.Text == k) || j.Length > 0 && StrSlots.Any(s => s.Ja == j)) continue;
            StrSlots[next].SetSilently(k);
            if (j.Length > 0)
            {
                StrSlots[next].Ja = j;
                while (ja.Strs.Count <= next) ja.Strs.Add("");
                ja.Strs[next] = j;
                ja.ReadLifeBurst = ja.LifeBurst;
            }
            next++;
            added++;
        }
        if (added > 0) OnChanged();
        return added;
    }

    /// <summary>A new empty ability line at the end, or null when all <see cref="CardDb.MaxAbility"/> are used.</summary>
    public StringSlot? AddAbilityLine()
    {
        if (AbilityLines.Count >= CardDb.MaxAbility) return null;
        var line = new StringSlot(AbilityLines.Count, "", "", OnLineChanged);
        AbilityLines.Add(line);
        return line;
    }

    /// <summary>The last line goes away; one in the middle is emptied so the idx after it stay.</summary>
    public void RemoveAbilityLine(StringSlot line)
    {
        if (line == AbilityLines.LastOrDefault() && !line.HasJa) AbilityLines.Remove(line);
        else line.Text = "";
    }

    /// <summary>A symbol button: the icon code (《白》 and so on) goes at the end of the given line (else the last one).</summary>
    public StringSlot? AppendSymbol(string code, StringSlot? line = null)
    {
        line ??= AbilityLines.LastOrDefault() ?? AddAbilityLine();
        if (line != null) line.Text += code;
        return line;
    }
    #endregion

    public void Append(string field, string value)
    {
        value = value.Trim();
        if (value.Length == 0) return;
        string now = field switch { nameof(Classes) => classes, nameof(LimitCond) => limitCond, _ => team };
        var list = SplitList(now);
        if (list.Contains(value)) return;
        list.Add(value);
        string joined = JoinList(list);
        if (field == nameof(Classes)) Classes = joined;
        else if (field == nameof(LimitCond)) LimitCond = joined;
        else Team = joined;
    }

    public PrintRow AddPrint()
    {
        var first = Prints.FirstOrDefault();
        var row = new PrintRow(new CardPrint { Idx = Prints.Count + 1, Formats = CardFormats }, OnChanged);
        Prints.Add(row);
        SelectedPrint = row;
        return row;
    }

    public void RemovePrint(PrintRow row)
    {
        int at = Prints.IndexOf(row);
        if (at < 0) return;
        Prints.RemoveAt(at);
        SelectedPrint = Prints.Count == 0 ? null : Prints[Math.Min(at, Prints.Count - 1)];
    }

    public void MovePrint(PrintRow row, int by)
    {
        int at = Prints.IndexOf(row), to = at + by;
        if (at < 0 || to < 0 || to >= Prints.Count) return;
        Prints.Move(at, to);
        SelectedPrint = row;
    }

    /// <summary>idx follows the order of the list: the first row is idx 1, the main illustration.</summary>
    void Renumber()
    {
        bool was = loading;
        loading = true;
        for (int i = 0; i < Prints.Count; i++) Prints[i].Idx = i + 1;
        loading = was;
        Raise(nameof(PictureIdx));
    }
    #endregion

    #region numbers and checks
    /// <summary>"" → null, "∞" or "-1" → -1, else the number.</summary>
    public static bool TryNumber(string s, out long? v)
    {
        s = s.Trim();
        v = null;
        if (s.Length == 0) return true;
        if (s == "∞" || s == "-1") { v = Card.Infinite; return true; }
        if (long.TryParse(s, out long n) && n >= 0) { v = n; return true; }
        return false;
    }

    static long? Num(string s) => TryNumber(s, out var v) ? v : null;

    public const string DateFormat = "yyyy-MM-dd";
    static bool IsDate(string s) => s.Trim().Length == 0 ||
        DateTime.TryParseExact(s.Trim(), DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>An empty box keeps what the card had (null = no cost, "" = a cost of nothing); a new card gets null.</summary>
    static string? Cost(string typed, string? was) => typed.Trim().Length > 0 ? typed.Trim() : was == "" ? "" : null;

    /// <summary>Checked chips in the order the loaded card had them, new ones after.</summary>
    static List<string> Ordered(IEnumerable<FlagOption> chips, List<string> was) =>
        chips.Where(c => c.IsChecked).Select(c => c.Text)
             .OrderBy(t => was.IndexOf(t) is int i && i >= 0 ? i : int.MaxValue).ToList();

    static bool IsCost(string s) => System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^(\{[A-Z0-9/]+\})*$");

    static bool IsJson(string s)
    {
        if (s.Trim().Length == 0) return true;
        try { System.Text.Json.JsonDocument.Parse(s).Dispose(); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }

    /// <summary>What is wrong with the typed values, or null when they can be saved.</summary>
    public string? Validate()
    {
        if (!long.TryParse(code.Trim(), out long id) || id <= 0) return "카드 코드(cid)를 숫자로 입력해 주세요.";
        if (alias.Trim().Length > 0 && !long.TryParse(alias.Trim(), out _)) return "동명 취급은 카드 코드(숫자)여야 합니다.";
        if (back.Trim().Length > 0 && !long.TryParse(back.Trim(), out _)) return "뒷면은 카드 코드(숫자)여야 합니다.";
        foreach (var (label, v) in new[] { ("레벨", level), ("리미트", limit), ("파워", power), ("코인", coin) })
            if (!TryNumber(v, out _)) return $"{label}은(는) 0 이상의 숫자나 ∞로 입력해 주세요. (비워 둬도 돼요)";
        if (!IsCost(costEna)) return "비용은 {W}{R}{U}{G}{B}{C} 형식으로 입력해 주세요. 혼성은 {W/B}.";
        if (!IsCost(growEna)) return "그로우 비용은 {W}{R}{U}{G}{B}{C} 형식으로 입력해 주세요.";
        if (!IsJson(costOther) || !IsJson(growOther)) return "기타 비용은 {\"coin\": 1} 같은 JSON으로 입력해 주세요. (비워 둬도 돼요)";
        if (!IsDate(created)) return "제작일은 2026-10-30처럼 입력해 주세요. (비워 둬도 돼요)";
        if (!IsDate(modified)) return "수정일은 2026-10-30처럼 입력해 주세요. (비워 둬도 돼요)";
        return null;
    }

    public Card ToCard()
    {
        long? color = null;
        foreach (var c in Colors.Where(c => c.IsChecked))
            color = c.Value == Colorless ? 0 : (color ?? 0) | c.Value;
        return new Card
        {
            Id = long.TryParse(code.Trim(), out long id) ? id : 0,
            Alias = long.TryParse(alias.Trim(), out long a) ? a : 0,
            Source = source,
            Kind = Ordered(Kinds, loaded.Kind),
            Timing = Ordered(Timings, loaded.Timing),
            Color = color,
            Level = Num(level), Limit = Num(limit), Power = Num(power), Coin = Num(coin),
            CostEna = Cost(costEna, loaded.CostEna), CostOther = costOther.Trim(),
            GrowEna = Cost(growEna, loaded.GrowEna), GrowOther = growOther.Trim(),
            Class = SplitList(classes), LimitCond = SplitList(limitCond), Team = SplitList(team),
            Guard = guard, LifeBurst = lifeBurst,
            Ko = KoText(),
            Back = long.TryParse(back.Trim(), out long bk) ? bk : 0, Front = loaded.Front, SetCode = loaded.SetCode,
            Ja = ja.Clone(),
            Prints = Prints.Select(p => p.ToPrint()).ToList(),
            Maker = maker.Trim(), Tags = tags.Trim(), Pack = pack.Trim(), Created = created.Trim(), Modified = modified.Trim(),
        };
    }

    /// <summary>The ko text as typed: ability lines and str by idx.</summary>
    CardText KoText()
    {
        var t = loaded.Ko.Clone();
        t.Name = name.Trim(); t.Reading = reading.Trim(); t.LifeBurst = lbText; t.Flavor = flavor;
        t.Abilities = CardText.TrimEnd(AbilityLines.Select(l => l.Text));
        t.Ability = Ability;
        t.Strs = CardText.TrimEnd(StrSlots.Select(s => s.Text));
        t.ReadLifeBurst = lbText;   // str is as edited here; CardDb takes the modes again only for a text without lines
        return t;
    }

    /// <summary>
    /// An orica gets today as 제작일 when new, and as 수정일 when changed unless that box was edited by hand.
    /// Official cards get no card_meta.
    /// </summary>
    public Card ToSaveCard(DateTime today)
    {
        var c = ToCard();
        if (c.IsOfficial) return c;
        string d = today.ToString(DateFormat, CultureInfo.InvariantCulture);
        if (IsNew && c.Created.Length == 0) c.Created = d;
        if ((IsNew || IsDirty) && c.Modified == baseline.Modified) c.Modified = d;
        return c;
    }
    #endregion
}
