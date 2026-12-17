using System.Globalization;
using System.Text.RegularExpressions;

namespace YmmExplorer;

/// <summary>
/// AI の提案の item に書ける「まとめ指定」。1つの操作を、当てはまるアイテム全部に広げる。
/// 例: "selected" / "all" / "type:テキスト" / "type:ボイス&amp;chara:霊夢" / "layer:3-5" / "time:10-20" / "#12-#20" / "#3,#5"
/// </summary>
public static class AiTargets
{
    public const int MaxItems = 300;

    /// <summary>AI に伝える書き方</summary>
    public const string Help =
        "## まとめ指定と相対値(短い指示で、たくさんのアイテムをまとめて変える)\n" +
        "・item には #番号 のほかに、次の「まとめ指定」を書ける。当てはまるアイテム全部に同じ操作をする(1つずつ書かなくてよい)\n" +
        "  selected(選択中のアイテム) / all(いまのシーンの全部) / now(再生位置で画面に出ているもの)\n" +
        "  type:テキスト・ボイス・画像・動画・音声・図形・立ち絵・グループ制御・映像エフェクト(種類) / chara:霊夢(キャラクター) / text:こんにちは(文字を含む)\n" +
        "  layer:3 / layer:3-5(レイヤー) / time:10-20(その秒数にかかっているもの) / scene:2(シーン番号。書かなければ、いま開いているシーン)\n" +
        "  #12-#20(番号の範囲) / \"#3,#5,#9\" または [\"#3\",\"#5\"](いくつか)\n" +
        "  & でつなぐと、全部に当てはまるものだけ(例: \"type:ボイス&chara:霊夢\"、\"type:テキスト&time:0-30\")。先頭に ! を付けると「当てはまらないもの」(例: \"type:テキスト&!layer:0\")\n" +
        "・value に \"+=数\" \"-=数\" \"*=倍率\" \"/=数\" を書くと、いまの値からの相対で変える(アイテムごとに今の値がちがっても、それぞれに効く)。\n" +
        "  例: 少し大きく → \"*=1.2\"、右へ200 → \"+=200\"、2秒後ろへ → Frame に \"+=(2×fps)\"。アニメーションしている値は、すべてのキーの値に効く\n" +
        "・例: 「字幕を全部大きく」→ {\"op\":\"set\",\"item\":\"type:テキスト\",\"prop\":\"FontSize\",\"value\":\"*=1.25\"}\n" +
        "      「霊夢のセリフに縁取り」→ {\"op\":\"addEffect\",\"item\":\"type:ボイス&chara:霊夢\",\"kind\":\"video\",\"effect\":\"縁取り\"}\n" +
        "      「選んだものを1秒遅らせて」→ {\"op\":\"set\",\"item\":\"selected\",\"prop\":\"Frame\",\"value\":\"+=60\"}(60fps の時)\n" +
        "・create・place に \"each\":\"まとめ指定\" を書くと、当てはまるアイテム1つずつに合わせて作る(1行で何個でも)。\n" +
        "  frame・length を書かなければ、そのアイテムと同じ時間。layer を書かなければ、そのアイテムの1つ手前(+1)。\"+=数\" \"-=数\" は、そのアイテムからの相対(例: \"layer\":\"-=1\" で1つ奥、\"frame\":\"+=30\" で少し後)\n" +
        "  text の {text} はそのアイテムの文字(セリフ)、{chara} はキャラクター名に置きかわる\n" +
        "  「全部の〜の後ろに帯」「各セリフに名前」のように、アイテムごとに何かを作る時は、1つずつ書かずに必ず each を使う\n" +
        "  例: 「セリフを全部テロップに」→ {\"op\":\"create\",\"each\":\"type:ボイス\",\"type\":\"text\",\"text\":\"{text}\",\"props\":{\"Y\":400,\"FontSize\":48}}\n" +
        "      「歌詞の後ろに半透明の帯」→ {\"op\":\"create\",\"each\":\"type:テキスト\",\"type\":\"shape\",\"shape\":\"四角形\",\"layer\":\"-=1\",\"props\":{\"Opacity\":50}}(帯は文字より奥=レイヤー番号が小さい方。空いていなければ、文字を手前へずらすか、別の奥のレイヤーを使う)\n" +
        "      「字幕の上に名前を出して」→ {\"op\":\"create\",\"each\":\"type:ボイス\",\"type\":\"text\",\"text\":\"{chara}\",\"length\":60,\"props\":{\"Y\":300}}\n";

    static readonly (string key, string[] words)[] Kinds =
    {
        ("Text", new[] { "テキスト", "text", "字幕", "テロップ", "文字" }),
        ("Voice", new[] { "ボイス", "voice", "セリフ", "台詞", "声" }),
        ("Image", new[] { "画像", "image", "picture", "静止画" }),
        ("Video", new[] { "動画", "video", "movie" }),
        ("Audio", new[] { "音声", "audio", "sound", "bgm", "効果音", "se", "音楽" }),
        ("Shape", new[] { "図形", "shape" }),
        ("Tachie", new[] { "立ち絵", "tachie", "character" }),
        ("TachieFace", new[] { "表情", "face" }),
        ("Scene", new[] { "シーン", "sceneitem" }),
        ("Group", new[] { "グループ制御", "グループ", "group" }),
        ("Effect", new[] { "映像エフェクト", "effectitem", "エフェクト" }),
        ("Frame", new[] { "画面の分割", "frameitem" }),
    };

    static readonly Regex Range = new(@"^#?(\d+)\s*[-~〜–]\s*#?(\d+)$");

    /// <summary>まとめ指定か(# 1つだけの普通の番号は false)</summary>
    public static bool IsSelector(string raw)
    {
        var s = raw.Trim();
        if (s.Length == 0) return false;
        if (Regex.IsMatch(s, @"^#?\d+$")) return false;
        return true;
    }

    /// <summary>まとめ指定を、アイテムの #番号 に広げる。当てはまらなければ空(err に理由)</summary>
    public static List<string> Expand(string raw, out string? err)
    {
        err = null;
        var s = raw.Trim();
        // 「#3,#5」のような並び
        if (s.Contains(',') || s.Contains('、'))
        {
            var all = new List<string>();
            foreach (var part in s.Split(new[] { ',', '、' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (!IsSelector(p)) { all.Add(p.StartsWith('#') ? p : "#" + p); continue; }
                all.AddRange(Expand(p, out var e2));
                if (e2 != null) err = e2;
            }
            return all.Distinct().ToList();
        }
        var m = Range.Match(s);
        if (m.Success)
        {
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
            if (a > b) (a, b) = (b, a);
            b = Math.Min(b, a + 200000);
            // 消したアイテムの番号は入れない(いまどれかのシーンにあるものだけ)
            var alive = new HashSet<object>(ReferenceEqualityComparer.Instance);
            try { foreach (var sc in ProjectSnapshot.FindScenes(out _)) foreach (var it in ProjectSnapshot.ItemsOf(ProjectSnapshot.TimelineOf(sc))) alive.Add(it); } catch { }
            var list = new List<string>();
            for (int i = a; i <= b && list.Count < MaxItems; i++) if (AiItemIds.Find("#" + i) is { } o && (alive.Count == 0 || alive.Contains(o))) list.Add("#" + i);
            if (list.Count == 0) err = $"「{raw}」の番号のアイテムがありません";
            return list;
        }

        // 条件(& でつなぐ)
        var conds = s.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int? sceneNo = null;
        foreach (var c in conds)
            if (TrySplit(c, out var k, out var v, out var neg) && !neg && k is "scene" or "シーン" && int.TryParse(v, out var sn)) sceneNo = sn;
        List<object> scenes = new();
        try { scenes = ProjectSnapshot.FindScenes(out _); } catch { }
        object? tl;
        if (sceneNo is int no)
        {
            if (no < 1 || no > scenes.Count) { err = $"シーン{no} がありません"; return new(); }
            tl = ProjectSnapshot.TimelineOf(scenes[no - 1]);
        }
        else tl = Ymm.Timeline();
        if (tl == null) { err = "タイムラインが見つかりません"; return new(); }
        IEnumerable<object> items = ProjectSnapshot.ItemsOf(tl);
        double fps = ProjectSnapshot.FpsOf(tl);

        foreach (var c in conds)
        {
            if (!TrySplit(c, out var key, out var val, out var neg)) { err = $"「{c}」は分からないまとめ指定です"; return new(); }
            Func<object, bool>? f = key switch
            {
                "selected" or "selection" or "選択中" or "選択" => Selected(),
                "all" or "すべて" or "全部" or "scene" or "シーン" => _ => true,
                "now" or "visible" or "いま" or "画面" => Visible(tl),
                "type" or "kind" or "種類" => KindIs(val),
                "chara" or "character" or "キャラ" or "キャラクター" => it => Ymm.Get(it, "CharacterName") is string n && n.Contains(val, StringComparison.OrdinalIgnoreCase),
                "text" or "文字" => it => ((Ymm.Get(it, "Serif") as string) ?? (Ymm.Get(it, "Text") as string) ?? "").Contains(val, StringComparison.OrdinalIgnoreCase),
                "layer" or "レイヤー" => NumRange(val, it => ToD(Ymm.Get(it, "Layer")), it => ToD(Ymm.Get(it, "Layer")), 1),
                "time" or "時間" or "秒" => NumRange(val, it => ToD(Ymm.Get(it, "Frame")) / fps, it => (ToD(Ymm.Get(it, "Frame")) + ToD(Ymm.Get(it, "Length"))) / fps, 0),
                "frame" or "フレーム" => NumRange(val, it => ToD(Ymm.Get(it, "Frame")), it => ToD(Ymm.Get(it, "Frame")) + ToD(Ymm.Get(it, "Length")), 0),
                "file" or "ファイル" => it => Ymm.Get(it, "FilePath") is string p && System.IO.Path.GetFileName(p).Contains(val, StringComparison.OrdinalIgnoreCase),
                _ => null,
            };
            if (f == null) { err = $"「{c}」は分からないまとめ指定です"; return new(); }
            var ff = f;
            items = neg ? items.Where(it => !ff(it)) : items.Where(ff);
        }
        var ids = items.OrderBy(it => ToD(Ymm.Get(it, "Frame"))).ThenBy(it => ToD(Ymm.Get(it, "Layer")))
                       .Where(it => Ymm.Get(it, "IsLocked") is not true)
                       .Take(MaxItems + 1).Select(AiItemIds.IdOf).ToList();
        if (ids.Count > MaxItems) { err = $"「{raw}」に当てはまるアイテムが多すぎます({MaxItems} 個まで)"; return ids.Take(MaxItems).ToList(); }
        if (ids.Count == 0) err = $"「{raw}」に当てはまるアイテムがありません";
        return ids;
    }

    static bool TrySplit(string c, out string key, out string val, out bool neg)
    {
        neg = false; key = ""; val = "";
        c = c.Trim();
        if (c.StartsWith('!') || c.StartsWith('！')) { neg = true; c = c[1..].Trim(); }
        if (c.Length == 0) return false;
        // L03 / L3-5
        var lm = Regex.Match(c, @"^[Ll](\d+(?:\s*[-~〜]\s*[Ll]?\d+)?)$");
        if (lm.Success) { key = "layer"; val = lm.Groups[1].Value.Replace("L", "").Replace("l", ""); return true; }
        int i = c.IndexOfAny(new[] { ':', '：', '=' });
        if (i < 0) { key = c.ToLowerInvariant(); return true; }
        key = c[..i].Trim().ToLowerInvariant();
        val = c[(i + 1)..].Trim().Trim('"', '「', '」');
        if (key == "all" && val.Length > 0) key = "type";      // all:text
        return true;
    }

    static Func<object, bool> Selected()
    {
        var sel = new HashSet<object>(ReferenceEqualityComparer.Instance);
        try { foreach (var x in Ymm.SelectedItems()) sel.Add(x); } catch { }
        return it => sel.Contains(it);
    }

    static Func<object, bool> Visible(object tl)
    {
        int f = Ymm.CurrentFrame();
        var vis = new HashSet<object>(ProjectSnapshot.VisibleAt(tl, f), ReferenceEqualityComparer.Instance);
        return it => vis.Contains(it);
    }

    static Func<object, bool> KindIs(string val)
    {
        var v = val.Trim().ToLowerInvariant();
        var keys = Kinds.Where(k => k.key.Equals(v, StringComparison.OrdinalIgnoreCase) || k.words.Any(w => w.Equals(v, StringComparison.OrdinalIgnoreCase))).Select(k => k.key).ToHashSet();
        if (keys.Count == 0) keys = Kinds.Where(k => k.words.Any(w => w.Contains(v, StringComparison.OrdinalIgnoreCase) || v.Contains(w, StringComparison.OrdinalIgnoreCase))).Select(k => k.key).ToHashSet();
        return it =>
        {
            var n = it.GetType().Name;
            if (n.EndsWith("Item", StringComparison.Ordinal)) n = n[..^4];
            return keys.Contains(n) || ProjectSnapshot.KindName(it).Equals(val, StringComparison.OrdinalIgnoreCase) || n.Equals(val, StringComparison.OrdinalIgnoreCase);
        };
    }

    /// <summary>「3」「3-5」「10〜」「-20」のような範囲。アイテムの [start, end) が範囲にかかれば当てはまる</summary>
    static Func<object, bool> NumRange(string val, Func<object, double> start, Func<object, double> end, double inclusiveAdd)
    {
        var v = val.Replace("L", "").Replace("l", "").Replace("秒", "").Trim();
        double lo = double.NegativeInfinity, hi = double.PositiveInfinity;
        var m = Regex.Match(v, @"^(-?[\d.]*)\s*[-~〜–]\s*([\d.]*)$");
        if (m.Success && (m.Groups[1].Value.Length > 0 || m.Groups[2].Value.Length > 0) && !Regex.IsMatch(v, @"^-[\d.]+$"))
        {
            if (m.Groups[1].Value.Length > 0) lo = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (m.Groups[2].Value.Length > 0) hi = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        }
        else if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var one)) { lo = one; hi = one; }
        else return _ => false;
        if (inclusiveAdd > 0) return it => { var x = start(it); return x >= lo && x <= hi; };     // レイヤー: 番号そのもの
        if (lo == hi) return it => start(it) <= lo && lo < end(it);                                // 時間1点: その瞬間に出ている
        return it => start(it) < hi && end(it) > lo;                                               // 時間の範囲: かかっている
    }

    static double ToD(object? v) { try { return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; } }

    // ---------------------------------------------------------------- 相対値("+=10" "*=1.2" など)
    static readonly Regex Rel = new(@"^\s*(\+=|-=|\*=|/=|x=|×=|\+)\s*(-?\d+(?:\.\d+)?)\s*(%?)\s*$");

    public static bool TryRelative(System.Text.Json.Nodes.JsonNode? value, out char op, out double n)
    {
        op = ' '; n = 0;
        if (value is not System.Text.Json.Nodes.JsonValue jv || !jv.TryGetValue<string>(out var s)) return false;
        var m = Rel.Match(s);
        if (!m.Success) return false;
        n = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var o = m.Groups[1].Value;
        op = o switch { "+=" or "+" => '+', "-=" => '-', "/=" => '/', _ => '*' };
        if (m.Groups[3].Value == "%" && op == '*') n /= 100.0;      // "*=120%" = 1.2 倍
        return !(op == '/' && n == 0);
    }

    public static double ApplyRelative(double cur, char op, double n) => op switch { '+' => cur + n, '-' => cur - n, '/' => cur / n, _ => cur * n };
}
