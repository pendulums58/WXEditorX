using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace YellowEditorX.Core;

/// <summary>One class: kind 0 系統, 1 種族, 2 루리그 타입, 3 카드군. Const is the Lua name after SYS_ / RACE_ / LRIG_ / SET_.</summary>
public sealed record ClassRow(int Kind, long Id, string Const, string Ja, string Ko)
{
    public bool IsOrica => Id >= ClassTable.FirstOricaId;
    public string Scope => IsOrica ? "오리카" : "공식";
    /// <summary>The name cards show (ja, else ko).</summary>
    public string Name => Ja.Length > 0 ? Ja : Ko;
}

/// <summary>
/// 系統·種族·루리그 타입·카드군의 이름과 상수(유프로식, WXCore 결정 2026-12-11). 카드 DB에는 ID만 있고, 이름은 DB가 있는 폴더의
/// lang/&lt;언어&gt;/strings.conf(「!sys ID 이름」·!race·!lrig·「!setname 0x코드 이름」), 상수는 script/의 *constant.lua
/// (공식 constant.lua, 팩 &lt;팩&gt;_constant.lua, 「RACE_X = 1000」). 팩 스크립트는 Duel.LoadScript("&lt;팩&gt;_constant.lua")로 읽는다.
/// </summary>
public static class ClassRows
{
    /// <summary>IDs are 16 bits in the core (系統 &lt;&lt; 16 | 種族).</summary>
    public const long MaxId = 32767;
    static readonly string[] Tags = { "!sys", "!race", "!lrig", "!setname" };
    static readonly string[] Prefixes = { "SYS_", "RACE_", "LRIG_", "SET_" };

    static string Dir(string dbPath) => Path.GetDirectoryName(Path.GetFullPath(dbPath))!;
    public static string Conf(string dbPath, string lang) => Path.Combine(Dir(dbPath), "lang", lang, "strings.conf");
    /// <summary>The pack's constant file, script/&lt;db 이름&gt;_constant.lua.</summary>
    public static string ConstantFile(string dbPath) =>
        Path.Combine(Dir(dbPath), "script", Path.GetFileNameWithoutExtension(dbPath) + "_constant.lua");

    static string IdText(int kind, long id) => kind == ClassTable.SetCode ? $"0x{id:x}" : id.ToString();

    static bool ParseId(int kind, string s, out long id) =>
        kind == ClassTable.SetCode && s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(s[2..], System.Globalization.NumberStyles.HexNumber, null, out id)
            : long.TryParse(s, out id);

    static string[] Lines(string path) => File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n").Split('\n') : Array.Empty<string>();

    /// <summary>The names (ja, ko) and constants of the folder of dbPath, by (kind, id).</summary>
    public static List<ClassRow> Read(string dbPath)
    {
        var rows = new SortedDictionary<(int, long), ClassRow>();
        ClassRow Get(int kind, long id) => rows.TryGetValue((kind, id), out var r) ? r : new ClassRow(kind, id, "", "", "");
        foreach (var lang in new[] { "ja", "ko" })
            foreach (var line in Lines(Conf(dbPath, lang)))
            {
                var p = line.Split(' ', 3);
                int kind = Array.IndexOf(Tags, p[0]);
                if (kind < 0 || p.Length < 3 || !ParseId(kind, p[1], out long id)) continue;
                var r = Get(kind, id);
                rows[(kind, id)] = lang == "ja" ? (r.Ja.Length > 0 ? r : r with { Ja = p[2] }) : (r.Ko.Length > 0 ? r : r with { Ko = p[2] });
            }
        string scripts = Path.Combine(Dir(dbPath), "script");
        if (Directory.Exists(scripts))
            foreach (var file in Directory.GetFiles(scripts, "*constant.lua"))
                foreach (var line in Lines(file))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(line, @"^(SYS|RACE|LRIG|SET)_(\w+)\s*=\s*(0x[0-9A-Fa-f]+|\d+)");
                    if (!m.Success) continue;
                    int kind = Array.IndexOf(Prefixes, m.Groups[1].Value + "_");
                    if (!ParseId(kind, m.Groups[3].Value, out long id) || !rows.TryGetValue((kind, id), out var r) || r.Const.Length > 0) continue;
                    rows[(kind, id)] = r with { Const = m.Groups[2].Value };
                }
        return rows.Values.ToList();
    }

    /// <summary>Name → ID of the folder (the ja name, else ko).</summary>
    public static ClassTable Table(string dbPath)
    {
        var t = new ClassTable();
        foreach (var r in Read(dbPath).Where(r => r.Name.Length > 0)) t.Add(r.Kind, r.Id, r.Name);
        return t;
    }

    /// <summary>
    /// Sets the line of (kind, id) in a file: replaced in place, added at the end, or removed when line is null.
    /// The file keeps its line breaks; a new one gets header first.
    /// </summary>
    static void SetLine(string path, Func<string, bool> isIt, string? line, string header)
    {
        string raw = File.Exists(path) ? File.ReadAllText(path) : header;
        string nl = raw.Contains("\r\n") ? "\r\n" : "\n";
        var lines = raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        int at = lines.FindIndex(l => isIt(l));
        if (at >= 0)
        {
            if (line == null) lines.RemoveAt(at);
            else lines[at] = line;
        }
        else if (line != null) lines.Add(line);
        else if (!File.Exists(path)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join(nl, lines) + nl, new UTF8Encoding(false));
    }

    const string ConfHeader = "# 이 팩의 표시 문자열(유프로 strings.conf). 「!종류 번호 문장」 한 줄씩. WXEditorX가 고친다\n";

    /// <summary>Writes the names and the constant of an orica row into the pack's files (empty ones are removed).</summary>
    public static void Write(string dbPath, ClassRow row)
    {
        string id = IdText(row.Kind, row.Id), tag = Tags[row.Kind];
        bool Mine(string l) => l.Split(' ', 3) is [var t, var i, _] && t == tag && ParseId(row.Kind, i, out long x) && x == row.Id;
        SetLine(Conf(dbPath, "ja"), Mine, row.Ja.Length > 0 ? $"{tag} {id} {row.Ja}" : null, ConfHeader);
        SetLine(Conf(dbPath, "ko"), Mine, row.Ko.Length > 0 ? $"{tag} {id} {row.Ko}" : null, ConfHeader);
        string prefix = Prefixes[row.Kind];
        bool MineConst(string l)
        {
            var m = System.Text.RegularExpressions.Regex.Match(l, $@"^{prefix}\w+\s*=\s*(0x[0-9A-Fa-f]+|\d+)");
            return m.Success && ParseId(row.Kind, m.Groups[1].Value, out long x) && x == row.Id;
        }
        string file = ConstantFile(dbPath);
        SetLine(file, MineConst, row.Const.Length > 0 ? $"{prefix}{row.Const} = {id}  -- {row.Name}" : null,
                $"-- {Path.GetFileNameWithoutExtension(dbPath)} 오리카 상수. 카드 스크립트 맨 위에서 Duel.LoadScript(\"{Path.GetFileName(file)}\")로 읽는다. WXEditorX가 고친다\n");
    }

    public static void Delete(string dbPath, int kind, long id) => Write(dbPath, new ClassRow(kind, id, "", "", ""));

    /// <summary>What is wrong with a row about to be saved, or null. Official rows (1~999) are not edited here.</summary>
    public static string? Check(ClassRow row, IEnumerable<ClassRow> others)
    {
        if (row.Id < ClassTable.FirstOricaId || row.Id > MaxId) return $"오리카 ID는 {ClassTable.FirstOricaId}~{MaxId}이에요.";
        if (row.Name.Length == 0) return "이름(ja)을 입력해 주세요.";
        if (row.Const.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(row.Const, "^[A-Z][A-Z0-9_]*$"))
            return "상수는 영문 대문자·숫자·밑줄이에요. (예: MY_CLASS)";
        foreach (var o in others.Where(o => o.Kind == row.Kind && o.Id != row.Id))
        {
            if (o.Name == row.Name) return $"같은 이름이 이미 있어요: {o.Id} {o.Name}";
            if (row.Const.Length > 0 && o.Const == row.Const) return $"같은 상수가 이미 있어요: {o.Id} {o.Const}";
        }
        return null;
    }

    /// <summary>Whether any of the cards uses the class (cards keep names; the files give the ID on save).</summary>
    public static bool Used(IEnumerable<Card> cards, ClassRow row) => cards.Any(c =>
    {
        bool lrig = c.Kind.Any(CardLists.LrigKinds.Contains);
        return row.Kind switch
        {
            ClassTable.System => !lrig && c.Class.Any(n => n.Split('：')[0] == row.Name),
            ClassTable.Race => !lrig && c.Class.Any(n => n.Split('：') is [_, var race] && race == row.Name),
            ClassTable.LrigType => lrig && c.Class.Contains(row.Name) || c.LimitCond.Contains(row.Name),
            _ => false,
        };
    });
}

public enum IssueLevel { Warning, Error }

public sealed record PackIssue(IssueLevel Level, long? Cid, string CardName, string Message)
{
    public string LevelText => Level == IssueLevel.Error ? "오류" : "경고";
    public string CidText => Cid?.ToString() ?? "-";
}

/// <summary>Checks a pack before testing or handing it out.</summary>
public static class PackValidator
{
    /// <param name="knownIds">Codes in every open database (alias and back may point to another pack).</param>
    public static List<PackIssue> Validate(string dbPath, IReadOnlyList<Card> cards, IReadOnlySet<long> knownIds)
    {
        var issues = new List<PackIssue>();
        var files = new CardFiles(dbPath);
        foreach (var row in ClassRows.Read(dbPath).Where(r => r.IsOrica && r.Kind <= ClassTable.LrigType && r.Const.Length == 0))
            issues.Add(new(IssueLevel.Warning, null, "(classes)", $"오리카 클래스 「{row.Name}」({row.Id})에 Lua 상수가 없어서 스크립트에서 쓸 수 없어요. 「클래스」에서 넣어 주세요."));

        foreach (var c in cards)
        {
            string label = c.Name.Length > 0 ? c.Name : "(이름 없음)";
            void Add(IssueLevel level, string msg) => issues.Add(new(level, c.Id, label, msg));

            if (c.Name.Trim().Length == 0) Add(IssueLevel.Error, "카드 이름이 비어 있어요.");
            if (c.Kind.Count == 0) Add(IssueLevel.Warning, "종류가 비어 있어요.");
            if (c.Alias > 0 && !knownIds.Contains(c.Alias)) Add(IssueLevel.Warning, $"동명 취급 대상 {c.Alias}가 열려 있는 DB에 없어요.");
            if (c.Back > 0 && !knownIds.Contains(c.Back)) Add(IssueLevel.Warning, $"뒷면 {c.Back}이 열려 있는 DB에 없어요.");

            var text = c.IsOfficial && c.Ko.IsEmpty ? c.Ja : c.Ko;
            bool hasLb = text.LifeBurst.Trim().Length > 0;
            if (c.LifeBurst && !hasLb) Add(IssueLevel.Warning, "라이프 버스트가 켜져 있는데 LB 텍스트가 비어 있어요.");
            else if (!c.LifeBurst && hasLb) Add(IssueLevel.Warning, "LB 텍스트가 있는데 라이프 버스트가 꺼져 있어요.");

            int missing = text.AllGranted().Count(g => !text.Strs.Contains(g));
            if (missing > 0) Add(IssueLevel.Warning, $"부여 능력(「【…】」) {missing}개가 str에 없어요. 「부여 능력 추출」로 채울 수 있어요.");

            if (c.IsOfficial) continue;
            if (c.Prints.Count == 0) Add(IssueLevel.Warning, "인쇄본이 없어요.");
            foreach (var p in c.Prints)
                if (!p.Image.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !File.Exists(files.Picture(c.Id, p.Idx)))
                    Add(IssueLevel.Warning, $"인쇄본 {p.Idx}의 그림({Path.GetFileName(files.Picture(c.Id, p.Idx))})이 없어요.");
        }
        return issues;
    }
}

/// <summary>
/// WXCore's tools\texts_ko.json and tools\strings.json, which build_db.py merges into wixoss.db. Official cards are
/// translated in a copy of wixoss.db and written out here, so a rebuild keeps them. The files keep their own line breaks.
/// </summary>
public static class TranslationJson
{
    static readonly JsonSerializerOptions Out = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static string Stored(string s) => s.Replace("\r\n", "\n");

    /// <summary>texts_ko.json: cid → {name, reading, ability, life_burst}. Cards without ko are left as they are in the file.</summary>
    public static int ExportTextsKo(string path, IEnumerable<Card> cards)
    {
        var (root, style) = Load(path, "구축덱 카드 한국어 번역. 키 = 대표 cid. 아이콘 코드는 원문 그대로 둔다.");
        int n = 0;
        foreach (var c in cards.Where(c => c.Ko.Name.Length > 0))
        {
            var o = new JsonObject { ["name"] = c.Ko.Name };
            if (c.Ko.Reading.Length > 0) o["reading"] = c.Ko.Reading;
            o["ability"] = Stored(c.Ko.Ability);
            if (c.Ko.LifeBurst.Length > 0) o["life_burst"] = Stored(c.Ko.LifeBurst);
            root[c.Id.ToString()] = o;
            n++;
        }
        Save(path, root, style);
        return n;
    }

    /// <summary>The cards whose ko text the file changes, ready to write. Ability lines are split like build_db.py.</summary>
    public static List<Card> ImportTextsKo(string path, IEnumerable<Card> cards)
    {
        var map = cards.ToDictionary(c => c.Id);
        var updated = new List<Card>();
        foreach (var (key, node) in Load(path, "").Root)
        {
            if (!long.TryParse(key, out long cid) || !map.TryGetValue(cid, out var was) || node is not JsonObject o) continue;
            var c = was.Clone();
            var t = c.Ko;
            if (Str(o, "name") is { } name) t.Name = name;
            if (Str(o, "reading") is { } reading) t.Reading = reading;
            if (Str(o, "life_burst") is { } lb) t.LifeBurst = CardDb.NormalizeNewlines(lb);
            if (Str(o, "ability") is { } ability)
            {
                t.Abilities = CardDb.SplitAbilities(ability).Select(CardDb.NormalizeNewlines).ToList();
                t.Ability = string.Join("\r\n", t.Abilities);
            }
            t.Strs = WithModes(t, Extras(was.Ko));
            t.ReadLifeBurst = t.LifeBurst;
            if (!c.SameAs(was)) updated.Add(c);
        }
        return updated;
    }

    /// <summary>strings.json: cid → {ja: [...], ko: [...]}, the strs that aren't modes (prompts, granted abilities).</summary>
    public static int ExportStrings(string path, IEnumerable<Card> cards)
    {
        var (root, style) = Load(path, "모드(①②)가 아닌 str. cid → 언어별 목록. 모드 뒤에 이어 붙는다");
        int n = 0;
        foreach (var c in cards)
        {
            var o = new JsonObject();
            foreach (var (lang, t) in new[] { ("ja", c.Ja), ("ko", c.Ko) })
                if (Extras(t) is { Count: > 0 } extras) o[lang] = new JsonArray(extras.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray());
            if (o.Count == 0) continue;
            root[c.Id.ToString()] = o;
            n++;
        }
        Save(path, root, style);
        return n;
    }

    public static List<Card> ImportStrings(string path, IEnumerable<Card> cards)
    {
        var map = cards.ToDictionary(c => c.Id);
        var updated = new List<Card>();
        foreach (var (key, node) in Load(path, "").Root)
        {
            if (!long.TryParse(key, out long cid) || !map.TryGetValue(cid, out var was) || node is not JsonObject o) continue;
            var c = was.Clone();
            foreach (var (lang, t) in new[] { ("ja", c.Ja), ("ko", c.Ko) })
                if (o[lang] is JsonArray arr)
                {
                    t.Strs = WithModes(t, arr.Select(v => v?.GetValue<string>() ?? "").Select(CardDb.NormalizeNewlines).ToList());
                    t.ReadLifeBurst = t.LifeBurst;
                }
            if (!c.SameAs(was)) updated.Add(c);
        }
        return updated;
    }

    /// <summary>build_db.py: the modes of the text and the life burst, then the other strs.</summary>
    static List<string> WithModes(CardText t, List<string> extras) =>
        CardDb.Modes(Stored(t.Ability)).Concat(CardDb.Modes(Stored(t.LifeBurst))).Select(CardDb.NormalizeNewlines)
            .Concat(extras.Where(s => s.Length > 0)).Take(CardDb.MaxStr).ToList();

    /// <summary>The strs after the modes build_db.py puts first (one may itself be "①", a button label).</summary>
    static List<string> Extras(CardText t) =>
        t.Strs.Skip(CardDb.ModeCount(t.Ability, t.LifeBurst)).Where(s => s.Length > 0).Select(Stored).ToList();

    static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>The file's object and its line break style (a new file gets "\n" and a final line break).</summary>
    static (JsonObject Root, (string Nl, bool Final) Style) Load(string path, string note)
    {
        if (!File.Exists(path)) return (new JsonObject { ["_note"] = note }, ("\n", true));
        string text = File.ReadAllText(path, Encoding.UTF8);
        var root = JsonNode.Parse(text) as JsonObject ?? throw new InvalidDataException("JSON 객체가 아니에요.");
        return (root, (text.Contains("\r\n") ? "\r\n" : "\n", text.EndsWith("\n")));
    }

    /// <summary>Like Python json.dumps(ensure_ascii=False): only control characters stay \u escapes (not 　 and the like).</summary>
    static string Unescape(string json) => System.Text.RegularExpressions.Regex.Replace(json, @"(?<!\\)((?:\\\\)*)\\u([0-9A-Fa-f]{4})", m =>
    {
        int code = Convert.ToInt32(m.Groups[2].Value, 16);
        return m.Groups[1].Value + (code < 0x20 || code == '"' || code == '\\' ? m.Value[m.Groups[1].Length..] : ((char)code).ToString());
    });

    static void Save(string path, JsonObject root, (string Nl, bool Final) style)
    {
        string json = Unescape(root.ToJsonString(Out)).Replace("\r\n", "\n").Replace("\n", style.Nl);
        File.WriteAllText(path, style.Final ? json + style.Nl : json, new UTF8Encoding(false));
    }
}
