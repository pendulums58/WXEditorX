using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace YellowEditorX.Core;

/// <summary>
/// Reads and writes WXCore pack .db files (cards, prints, card_meta, texts, strings). Class names and constants are files
/// next to the .db (<see cref="ClassRows"/>).
/// The Card model keeps names (kind, class, timing, ...) as the editor shows them; this class turns them into the
/// bits and IDs of the WXCore schema and back.
/// </summary>
public static class CardDb
{
    /// <summary>The same CREATE statements as WXCore\tools\build_db.py; a new pack must match it exactly.</summary>
    public const string CreateSql = """
    CREATE TABLE cards(
      cid INTEGER PRIMARY KEY,
      type INTEGER,       -- 종류 비트(TYPE_*): ルリグ1 シグニ2 アーツ4 スペル8 アシストルリグ16 トークン32 ピース64 キー128 レゾナ256 クラフト512 コイン1024 リレー2048
      class TEXT,         -- JSON [[系統, 種族], ...]: 시그니 클래스(classes 표의 ID, 콜론 없는 클래스는 種族 0)
      lrig_type TEXT,     -- JSON [ID, ...]: 루리그 타입
      color INTEGER,      -- 비트: 白1 赤2 青4 緑8 黒16, 0=무색, NULL=없음
      level INTEGER, lim INTEGER,
      limit_cost INTEGER, -- 사용 리미트: 시그니를 낼 때 레벨 대신 리미트에 더하는 값. NULL = 레벨
      power INTEGER,      -- -1 = ∞
      cost_ena TEXT,      -- '{R}{C}{C}'. 루리그·어시스트 루리그는 그로우 코스트, 나머지는 사용 코스트
      cost_other TEXT,    -- JSON: {"coin":2}, {"alt":"キー"}
      limit_cond TEXT,    -- JSON [루리그 타입 ID, ...]
      team TEXT,          -- JSON 목록
      coin INTEGER,       -- 코인 아이콘: 오픈 시 얻는 코인
      guard INTEGER,      -- 가드 아이콘
      life_burst INTEGER,
      timing INTEGER,     -- 사용 타이밍 비트: メインフェイズ1 アタックフェイズ2 スペルカットイン4
      formats INTEGER,    -- 포맷 비트: キー1 ディーヴァ2. 인쇄본 아이콘의 합
      source TEXT,        -- 'official' | 'orica'
      alias INTEGER,      -- 동명 취급: 이름이 같은 다른 카드의 대표 cid. 0 = 없음(자기가 대표)
      back INTEGER,       -- 양면 카드의 앞면: 뒷면 cid. 0 = 양면 아님
      front INTEGER,      -- 양면 카드의 뒷면: 앞면 cid. 0 = 뒷면 아님(덱·에디터 목록에 안 나온다)
      setcode TEXT        -- JSON [코드, ...]: 「カード名に《X》を含む」 카드군(유프로의 SetCard, tools/setcodes.json). 없으면 NULL
    );
    CREATE TABLE prints(  -- 판본. 카드 하나에 여러 장. 카드 번호·레어도·일러스트레이터는 두지 않는다
      cid INTEGER, idx INTEGER,   -- idx: 1부터. 1 = 기본 일러스트
      image TEXT, flavor TEXT,
      PRIMARY KEY(cid, idx)
    );
    CREATE TABLE card_meta( -- 오리카 제작 정보. 공식 카드는 비어 있음
      cid INTEGER PRIMARY KEY, maker TEXT, tags TEXT, pack TEXT,
      created TEXT, modified TEXT
    );
    CREATE TABLE texts(   -- 본문·LB 텍스트는 strings(능력 줄·LB)를 이어 붙여 보여 준다
      cid INTEGER, lang TEXT, name TEXT, reading TEXT,
      PRIMARY KEY(cid, lang)
    );
    CREATE TABLE strings(  -- 효과 설명 문자열. idx는 고정(스크립트가 aux.Ability/Stringid 번호로 가리킨다)
      cid INTEGER, lang TEXT, kind INTEGER, idx INTEGER, text TEXT,
      PRIMARY KEY(cid, lang, kind, idx)
    );
""";

    /// <summary>Tables keyed by cid (deleted and rewritten per card).</summary>
    static readonly string[] Tables = { "cards", "prints", "card_meta", "texts", "strings" };

    /// <summary>cards.type bits (wx::TYPE_*, build_db.py TYPE_BIT), in the order the editor shows kinds.</summary>
    public static readonly (string Name, long Bit)[] TypeBits =
    {
        ("ルリグ", 1), ("シグニ", 2), ("アーツ", 4), ("スペル", 8), ("アシストルリグ", 16), ("トークン", 32), ("ピース", 64),
        ("キー", 128), ("レゾナ", 256), ("クラフト", 512), ("コイン", 1024), ("リレー", 2048),
    };
    /// <summary>cards.timing bits (build_db.py TIMING_BIT).</summary>
    public static readonly (string Name, long Bit)[] TimingBits = { ("メインフェイズ", 1), ("アタックフェイズ", 2), ("スペルカットイン", 4) };
    const long LrigBits = 1 | 16, SigniBit = 2;

    /// <summary>strings.kind (core-design 「효과 설명 문자열」).</summary>
    public const int StrAbility = 0, StrStr = 1, StrLifeBurst = 2;
    public const int MaxAbility = 15, MaxStr = 16;

    /// <summary>
    /// Class names of the official wixoss.db folder (lang/ja/strings.conf). A pack shows official IDs with these names and gives a
    /// known name its official ID; names not found get a pack ID from 1000 up. Set with <see cref="SetOfficial"/>.
    /// </summary>
    public static ClassTable? OfficialClasses;
    public static string? OfficialPath;

    public static void SetOfficial(string? dbPath)
    {
        OfficialPath = dbPath;
        OfficialClasses = dbPath == null ? null : ClassRows.Table(dbPath);
    }

    /// <summary>The official wixoss.db with lang/ja/strings.conf beside it, in start or a folder above it (the editor sits in WXCore\editor).</summary>
    public static string? FindOfficial(string start)
    {
        for (string? d = Directory.Exists(start) ? start : Path.GetDirectoryName(start); d != null; d = Path.GetDirectoryName(d))
        {
            string db = Path.Combine(d, "wixoss.db");
            if (File.Exists(db) && File.Exists(Path.Combine(d, "lang", "ja", "strings.conf"))) return db;
        }
        return null;
    }

    static SqliteConnection Open(string path, bool write)
    {
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = write ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            // Without pooling the file is released as soon as we are done, so other
            // programs (the simulator, Explorer) never see it locked.
            Pooling = false,
        };
        var con = new SqliteConnection(cs.ToString());
        con.Open();
        return con;
    }

    public static void Create(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
        using var con = new SqliteConnection(cs.ToString());
        con.Open();
        using var cmd = con.CreateCommand();
        // \n like build_db.py, whatever line endings this file was checked out with
        cmd.CommandText = CreateSql.Replace("\r\n", "\n");
        cmd.ExecuteNonQuery();
    }

    /// <summary>True when the file has the pack tables of the current schema (cards with a type column, strings).</summary>
    public static bool IsPack(string path)
    {
        try
        {
            using var con = Open(path, false);
            using var cmd = con.CreateCommand();
            cmd.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('cards','prints','card_meta','texts','strings')";
            if (Convert.ToInt64(cmd.ExecuteScalar()) != Tables.Length) return false;
            cmd.CommandText = "SELECT count(*) FROM pragma_table_info('cards') WHERE name='type'";
            return Convert.ToInt64(cmd.ExecuteScalar()) == 1;
        }
        catch { return false; }
    }

    /// <summary>Names → IDs for a .db: its folder's files, then the official ones.</summary>
    public static ClassTable ReadClasses(string path)
    {
        var t = ClassRows.Table(path);
        if (OfficialClasses != null) t.AddMissing(OfficialClasses);
        return t;
    }

    public static List<Card> ReadAll(string path) => Query(path, null);

    public static Card? Read(string path, long id)
    {
        var list = Query(path, id);
        return list.Count > 0 ? list[0] : null;
    }

    public static HashSet<long> ReadIds(string path)
    {
        var ids = new HashSet<long>();
        using var con = Open(path, false);
        using var cmd = con.CreateCommand();
        cmd.CommandText = "SELECT cid FROM cards";
        using var r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    static List<Card> Query(string path, long? id)
    {
        var classes = ReadClasses(path);
        using var con = Open(path, false);
        string where = id != null ? " WHERE cid=$id" : "";
        SqliteDataReader Run(string sql)
        {
            var cmd = con.CreateCommand();
            cmd.CommandText = sql + where;
            if (id != null) cmd.Parameters.AddWithValue("$id", id.Value);
            return cmd.ExecuteReader();
        }

        var cards = new Dictionary<long, Card>();
        var formats = new Dictionary<long, long?>();
        var order = new List<Card>();
        using (var r = Run("SELECT cid,type,class,lrig_type,color,level,lim,limit_cost,power,cost_ena,cost_other," +
                           "limit_cond,team,coin,guard,life_burst,timing,formats,source,alias,back,front,setcode FROM cards"))
            while (r.Read())
            {
                long type = N(r, 1) ?? 0;
                bool lrig = (type & LrigBits) != 0, signi = (type & SigniBit) != 0;
                var c = new Card
                {
                    Id = r.GetInt64(0),
                    Kind = Names(TypeBits, type),
                    // 루리그는 루리그 타입, 나머지는 시그니 클래스를 Class 칸에(편집 화면과 같다)
                    Class = lrig ? classes.Names(ClassTable.LrigType, Ids(S(r, 3))) : classes.SigniNames(S(r, 2)),
                    Color = N(r, 4), Level = N(r, 5),
                    Limit = signi ? N(r, 7) : N(r, 6),
                    Power = N(r, 8),
                    LimitCond = classes.Names(ClassTable.LrigType, Ids(S(r, 11))), Team = List(S(r, 12)),
                    Coin = N(r, 13), Guard = (N(r, 14) ?? 0) != 0, LifeBurst = (N(r, 15) ?? 0) != 0,
                    Timing = Names(TimingBits, N(r, 16) ?? 0),
                    Source = S(r, 18), Alias = N(r, 19) ?? 0, Back = N(r, 20) ?? 0, Front = N(r, 21) ?? 0, SetCode = S(r, 22),
                };
                // 루리그·어시스트 루리그의 cost_ena는 그로우 코스트
                string? ena = r.IsDBNull(9) ? null : r.GetString(9);
                if (lrig) { c.GrowEna = ena; c.GrowOther = S(r, 10); }
                else { c.CostEna = ena; c.CostOther = S(r, 10); }
                formats[c.Id] = N(r, 17);
                cards[c.Id] = c;
                order.Add(c);
            }
        using (var r = Run("SELECT cid,lang,name,reading FROM texts"))
            while (r.Read())
                if (cards.TryGetValue(r.GetInt64(0), out var c))
                {
                    var t = Text(c, S(r, 1));
                    if (t != null) { t.Name = S(r, 2); t.Reading = S(r, 3); }
                }
        using (var r = Run("SELECT cid,lang,kind,idx,text FROM strings"))
            while (r.Read())
                if (cards.TryGetValue(r.GetInt64(0), out var c) && Text(c, S(r, 1)) is { } t)
                {
                    int kind = (int)r.GetInt64(2), idx = (int)r.GetInt64(3);
                    string text = NormalizeNewlines(S(r, 4));
                    if (kind == StrLifeBurst) t.LifeBurst = t.ReadLifeBurst = text;
                    else Put(kind == StrAbility ? t.Abilities : t.Strs, idx, text);
                }
        using (var r = Run("SELECT cid,idx,image,flavor FROM prints"))
            while (r.Read())
                if (cards.TryGetValue(r.GetInt64(0), out var c))
                    c.Prints.Add(new CardPrint { Idx = (int)r.GetInt64(1), Image = S(r, 2), Flavor = NormalizeNewlines(S(r, 3)), Formats = formats[c.Id] });
        using (var r = Run("SELECT cid,maker,tags,pack,created,modified FROM card_meta"))
            while (r.Read())
                if (cards.TryGetValue(r.GetInt64(0), out var c))
                {
                    c.Maker = S(r, 1); c.Tags = S(r, 2); c.Pack = S(r, 3); c.Created = S(r, 4); c.Modified = S(r, 5);
                }
        foreach (var c in order)
        {
            c.Prints.Sort((a, b) => a.Idx.CompareTo(b.Idx));
            foreach (var t in new[] { c.Ja, c.Ko }) t.Ability = string.Join("\r\n", t.Abilities.Where(a => a.Length > 0));
            // 플레이버는 판본 1의 것. 화면은 언어별 텍스트 칸에서 편집한다(공식은 ja, 오리카는 ko)
            if (c.Prints.Count > 0) (c.IsOfficial ? c.Ja : c.Ko).Flavor = c.Prints[0].Flavor;
        }
        return order;
    }

    static CardText? Text(Card c, string lang) => lang == "ko" ? c.Ko : lang == "ja" ? c.Ja : null;

    static void Put(List<string> list, int idx, string text)
    {
        while (list.Count <= idx) list.Add("");
        list[idx] = text;
    }

    static List<string> Names((string Name, long Bit)[] bits, long v) => bits.Where(b => (v & b.Bit) != 0).Select(b => b.Name).ToList();
    static long Bits((string Name, long Bit)[] bits, IEnumerable<string> names) =>
        names.Aggregate(0L, (a, n) => a | bits.FirstOrDefault(b => b.Name == n).Bit);

    static List<long> Ids(string json)
    {
        if (json.Length == 0) return new();
        try { return JsonSerializer.Deserialize<List<long>>(json) ?? new(); }
        catch (JsonException) { return new(); }
    }

    static long? N(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
    static string S(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

    static List<string> List(string json)
    {
        if (json.Length == 0) return new();
        try { return JsonSerializer.Deserialize<List<string>>(json) ?? new(); }
        catch (JsonException) { return new() { json }; }
    }

    static readonly JsonSerializerOptions JsonOut = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    /// <summary>Same as Python json.dumps(ensure_ascii=False): ["a", "b"].</summary>
    static string Json(List<string> list) =>
        "[" + string.Join(", ", list.Select(s => JsonSerializer.Serialize(s, JsonOut))) + "]";
    /// <summary>Same as Python json.dumps: [1, 2] / [[1, 2], [3, 0]].</summary>
    static string Json(IEnumerable<long> ids) => "[" + string.Join(", ", ids) + "]";
    static string Json(IEnumerable<(long Sys, long Race)> cls) => "[" + string.Join(", ", cls.Select(x => $"[{x.Sys}, {x.Race}]")) + "]";

    static object Db(long? v) => v == null ? DBNull.Value : v.Value;
    static object Db(string s) => s.Length == 0 ? DBNull.Value : s;

    /// <summary>Card text is edited with Windows line breaks; the database keeps \n.</summary>
    public static string NormalizeNewlines(string s) =>
        s.IndexOf('\n') < 0 ? s : s.Replace("\r\n", "\n").Replace("\n", "\r\n");
    static string Stored(string s) => s.Replace("\r\n", "\n");

    public const string ModeMarks = "①②③④⑤⑥⑦⑧⑨";

    /// <summary>How many modes build_db.py puts at the front of str for this text and life burst.</summary>
    public static int ModeCount(string ability, string lifeBurst) => Modes(Stored(ability)).Count + Modes(Stored(lifeBurst)).Count;

    /// <summary>build_db.py modes_of: from ① ~ ⑨ to the next mark or line break.</summary>
    public static List<string> Modes(string text)
    {
        var list = new List<string>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, $"[{ModeMarks}][^{ModeMarks}\n]*"))
            list.Add(m.Value.Trim());
        return list;
    }

    /// <summary>
    /// build_db.py split_abilities: a line starting with 【…】 (or 《トラップアイコン》) starts a new ability; other lines
    /// (①②, notes in brackets, blank lines) belong to the one before. 【使用条件】 stays with the body after it.
    /// </summary>
    public static List<string> SplitAbilities(string text)
    {
        var abilities = new List<string>();
        bool afterCond = false;
        foreach (string line in Stored(text).Split('\n'))
        {
            string s = line.Trim();
            if (((s.StartsWith("【") || s.StartsWith("《トラップアイコン》")) && !afterCond) || abilities.Count == 0) abilities.Add(line);
            else abilities[^1] += "\n" + line;
            if (s.Length > 0) afterCond = s.StartsWith("【使用条件】");
        }
        return abilities.Select(a => a.Trim('\n')).Where(a => a.Trim().Length > 0).ToList();
    }

    /// <summary>
    /// The strings rows of one language. A card text left as read keeps its ability rows (and idx); an edited one is split
    /// again. str is like build_db.py: the modes (①②) of the text and the life burst, then the other strs kept as they were.
    /// </summary>
    static List<(int Kind, int Idx, string Text)> StringRows(CardText t)
    {
        var rows = new List<(int, int, string)>();
        bool edited = t.Ability != string.Join("\r\n", t.Abilities.Where(a => a.Length > 0));
        List<string> abilities = edited ? SplitAbilities(t.Ability) : t.Abilities.Select(Stored).ToList();
        var strs = t.Strs.Select(Stored).ToList();
        if (edited || t.LifeBurst != t.ReadLifeBurst)
        {
            // The modes of the text as read lead str; what follows them stays (a str may itself be "①", a button label).
            int readModes = ModeCount(string.Join("\n", t.Abilities), t.ReadLifeBurst);
            strs = Modes(Stored(t.Ability)).Concat(Modes(Stored(t.LifeBurst)))
                .Concat(strs.Skip(readModes).Where(s => s.Length > 0)).ToList();
        }
        for (int i = 0; i < Math.Min(abilities.Count, MaxAbility); i++)
            if (abilities[i].Length > 0) rows.Add((StrAbility, i, abilities[i]));
        for (int i = 0; i < Math.Min(strs.Count, MaxStr); i++)
            if (strs[i].Length > 0) rows.Add((StrStr, i, strs[i]));
        if (t.LifeBurst.Length > 0) rows.Add((StrLifeBurst, 0, Stored(t.LifeBurst)));
        return rows;
    }

    /// <summary>Inserts or replaces the cards and deletes the given ids, all in one transaction.</summary>
    public static void Write(string path, IEnumerable<Card> upserts, IEnumerable<long>? deletes = null)
    {
        var cards = upserts.ToList();
        using var con = Open(path, true);
        using var tr = con.BeginTransaction();
        void Exec(string sql, params (string, object)[] args)
        {
            using var cmd = con.CreateCommand();
            cmd.Transaction = tr;
            cmd.CommandText = sql;
            foreach (var (n, v) in args) cmd.Parameters.AddWithValue(n, v);
            cmd.ExecuteNonQuery();
        }
        void Remove(long id)
        {
            foreach (var t in Tables) Exec($"DELETE FROM {t} WHERE cid=$id", ("$id", id));
        }
        // 이 팩의 이름 <-> ID. 없는 이름은 공식 ID, 그것도 없으면 1000부터 새로 받아 팩의 strings.conf에 넣는다(상수는 「클래스」 창에서)
        var classes = ReadClasses(path);
        var own = ClassRows.Table(path);
        long Id(int kind, string name)
        {
            if (classes.Id(kind, name) is long id) return id;
            id = Math.Max(own.NextOricaId(kind), classes.NextOricaId(kind));
            classes.Add(kind, id, name);
            own.Add(kind, id, name);
            ClassRows.Write(path, new ClassRow(kind, id, "", name, ""));
            return id;
        }
        foreach (long id in deletes ?? Array.Empty<long>()) Remove(id);
        foreach (var c in cards)
        {
            Remove(c.Id);
            long type = Bits(TypeBits, c.Kind);
            bool lrig = (type & LrigBits) != 0, signi = (type & SigniBit) != 0;
            string cls = lrig ? "[]" : Json(c.Class.Select(n =>
            {
                int colon = n.IndexOf('：');
                return colon < 0 ? (Id(ClassTable.System, n), 0L) : (Id(ClassTable.System, n[..colon]), Id(ClassTable.Race, n[(colon + 1)..]));
            }));
            string lrigType = lrig ? Json(c.Class.Select(n => Id(ClassTable.LrigType, n))) : "[]";
            long formats = c.Prints.Aggregate(0L, (f, p) => f | (p.Formats ?? 0));
            Exec("INSERT INTO cards VALUES($cid,$type,$class,$lrig_type,$color,$level,$lim,$limit_cost,$power,$cost_ena,$cost_other," +
                 "$limit_cond,$team,$coin,$guard,$life_burst,$timing,$formats,$source,$alias,$back,$front,$setcode)",
                ("$cid", c.Id), ("$type", type), ("$class", cls), ("$lrig_type", lrigType), ("$color", Db(c.Color)),
                ("$level", Db(c.Level)), ("$lim", Db(signi ? null : c.Limit)), ("$limit_cost", Db(signi ? c.Limit : null)),
                ("$power", Db(c.Power)),
                ("$cost_ena", (object?)(lrig ? c.GrowEna : c.CostEna) ?? DBNull.Value), ("$cost_other", Db(lrig ? c.GrowOther : c.CostOther)),
                ("$limit_cond", Json(c.LimitCond.Select(n => Id(ClassTable.LrigType, n)))), ("$team", Json(c.Team)), ("$coin", Db(c.Coin)),
                ("$guard", c.Guard ? 1 : 0), ("$life_burst", c.LifeBurst ? 1 : 0), ("$timing", Bits(TimingBits, c.Timing)),
                ("$formats", formats), ("$source", c.Source), ("$alias", c.Alias), ("$back", c.Back), ("$front", c.Front),
                ("$setcode", Db(c.SetCode)));
            foreach (var (lang, t) in new[] { ("ja", c.Ja), ("ko", c.Ko) })
            {
                if (t.IsEmpty) continue;
                Exec("INSERT INTO texts VALUES($cid,$lang,$name,$reading)",
                    ("$cid", c.Id), ("$lang", lang), ("$name", t.Name), ("$reading", Db(t.Reading)));
                foreach (var (kind, idx, text) in StringRows(t))
                    Exec("INSERT INTO strings VALUES($cid,$lang,$kind,$idx,$text)",
                        ("$cid", c.Id), ("$lang", lang), ("$kind", kind), ("$idx", idx), ("$text", text));
            }
            string flavor = Stored((c.IsOfficial ? c.Ja : c.Ko).Flavor);
            for (int i = 0; i < c.Prints.Count; i++)
            {
                var p = c.Prints[i];
                Exec("INSERT INTO prints VALUES($cid,$idx,$image,$flavor)",
                    ("$cid", c.Id), ("$idx", p.Idx), ("$image", Db(p.Image)), ("$flavor", Db(i == 0 ? flavor : Stored(p.Flavor))));
            }
            if (c.HasMeta)
                Exec("INSERT INTO card_meta VALUES($cid,$maker,$tags,$pack,$created,$modified)",
                    ("$cid", c.Id), ("$maker", c.Maker), ("$tags", c.Tags), ("$pack", c.Pack), ("$created", c.Created), ("$modified", c.Modified));
        }
        tr.Commit();
    }
}

/// <summary>Name ↔ ID per kind (0 系統, 1 種族, 2 루리그 타입, 3 카드군), from lang/&lt;언어&gt;/strings.conf.</summary>
public sealed class ClassTable
{
    public const int System = 0, Race = 1, LrigType = 2, SetCode = 3;
    /// <summary>Official IDs are 1~999; a pack's own names start here.</summary>
    public const long FirstOricaId = 1000;

    readonly Dictionary<(int, string), long> ids = new();
    readonly Dictionary<(int, long), string> names = new();

    public void Add(int kind, long id, string name)
    {
        ids.TryAdd((kind, name), id);
        names[(kind, id)] = name;
    }

    public long? Id(int kind, string name) => ids.TryGetValue((kind, name), out var id) ? id : null;
    public string Name(int kind, long id) => names.TryGetValue((kind, id), out var n) ? n : id.ToString();
    public List<string> Names(int kind, IEnumerable<long> list) => list.Select(id => Name(kind, id)).ToList();

    /// <summary>Adds the names of other that this table doesn't have (a pack's own names win).</summary>
    public void AddMissing(ClassTable other)
    {
        foreach (var ((kind, id), name) in other.names)
            if (!names.ContainsKey((kind, id))) Add(kind, id, name);
    }

    public long NextOricaId(int kind) =>
        Math.Max(FirstOricaId, names.Keys.Where(k => k.Item1 == kind).Select(k => k.Item2 + 1).DefaultIfEmpty(FirstOricaId).Max());

    /// <summary>cards.class JSON [[系統, 種族], ...] → "系統：種族" (種族 0 = colon-less class).</summary>
    public List<string> SigniNames(string json)
    {
        if (json.Length == 0) return new();
        try
        {
            var list = JsonSerializer.Deserialize<List<List<long>>>(json) ?? new();
            return list.Where(p => p.Count == 2).Select(p => p[1] == 0 ? Name(System, p[0]) : $"{Name(System, p[0])}：{Name(Race, p[1])}").ToList();
        }
        catch (JsonException) { return new(); }
    }
}
