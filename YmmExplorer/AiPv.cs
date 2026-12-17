using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace YmmExplorer;

/// <summary>
/// 文字PV(リリックビデオ)を、演出セット(スタイル)から一度に組み立てる。
/// AI は {"op":"pv","style":"エモ","title":"曲名","chorus":[5,6]} のように「ねらい」だけ書けばよく、
/// 行ごとの位置・大きさ(画面に収まるように)・登場/退場・サビの強調・背景・拍に合わせた動きは、ここで決める。
/// </summary>
public static partial class AiActions
{
    /// <summary>いまの依頼の曲(タイムライン上の位置と分析)。曲の依頼の時に AiEdit が入れる</summary>
    public sealed record SongContext(string Path, double Offset, AiMedia.SongAnalysis? Analysis);
    public static SongContext? Song { get; set; }

    sealed record PvStyle(
        string Name, string[] Aliases, string Mood,
        string[] Fonts, string Text, string Accent, string Outline, double OutlineWidth,
        string? Bg, string Orb1, string Orb2,
        string Layout, string[] Ins, string Easing,
        bool Typewriter, bool Glow, bool Shadow, bool Flash, string Band, string[] ChorusFx);

    static readonly PvStyle[] PvStyles =
    {
        new("エモ", new[] { "emo", "エモい", "切ない", "バラード", "ballad", "しっとり", "感動", "夜", "chill" }, "切ない・しっとり・夜・バラード",
            new[] { "Noto Serif JP", "源ノ明朝", "游明朝", "BIZ UDP明朝", "ＭＳ Ｐ明朝" }, "#F4F1EC", "#FFB8C9", "#141826", 6,
            "#0D1322", "#3B4D8C", "#B5527A", "alternate", new[] { "ぼかしを解除しながら登場退場", "フェードイン・アウト" }, "Sine",
            true, true, false, false, "", new[] { "反復拡大縮小" }),
        new("ポップ", new[] { "pop", "かわいい", "元気", "明るい", "kawaii", "アイドル", "楽しい" }, "明るい・元気・かわいい・アイドル",
            new[] { "HG創英角ﾎﾟｯﾌﾟ体", "851チカラヅヨク-かなB", "HG丸ｺﾞｼｯｸM-PRO", "Noto Sans JP Black", "メイリオ" }, "#FFFFFF", "#FFE45C", "#FF4F8B", 10,
            "#3A1C71", "#FF5DA2", "#FFC93C", "scatter", new[] { "拡大しながら登場退場", "回転しながら登場退場", "移動しながら登場退場" }, "Back",
            false, false, true, true, "", new[] { "反復拡大縮小" }),
        new("クール", new[] { "cool", "かっこいい", "ロック", "rock", "スタイリッシュ", "シリアス", "dark" }, "かっこいい・ロック・スタイリッシュ",
            new[] { "Noto Sans JP Black", "HGｺﾞｼｯｸE", "BIZ UDPゴシック", "メイリオ" }, "#FFFFFF", "#28E0FF", "#000000", 4,
            "#08090C", "#1C3A5E", "#28E0FF", "left", new[] { "クリッピングを解除しながら登場退場", "画面外から登場退場" }, "Expo",
            false, false, true, true, "line", new[] { "反復拡大縮小" }),
        new("サイバー", new[] { "cyber", "edm", "ボカロ", "電子", "テクノ", "近未来", "ネオン", "neon", "グリッチ" }, "電子音・ボカロ・ネオン・近未来",
            new[] { "BIZ UDPゴシック", "Noto Sans JP Black", "JFドットAyuゴシック20", "メイリオ" }, "#E6FFFF", "#FF2BD6", "#001018", 3,
            "#050816", "#00FFC8", "#7B2BFF", "scatter", new[] { "テキストをシャッフルしながら登場退場", "ランダムラインで現れながら登場退場", "クリッピングを解除しながら登場退場" }, "Expo",
            false, true, false, true, "", new[] { "色収差", "反復拡大縮小" }),
        new("和風", new[] { "japanese", "和", "和風", "侍", "着物", "古風", "演歌" }, "和風・古風・しっとり",
            new[] { "HG行書体", "HGP行書体", "HG正楷書体-PRO", "游明朝", "BIZ UDP明朝" }, "#F8F1E5", "#E8433A", "#24140C", 5,
            "#1A110B", "#8C2F1E", "#C9A23F", "vertical", new[] { "ぼかしを解除しながら登場退場" }, "Sine",
            true, false, true, false, "", new[] { "反復拡大縮小" }),
        new("シンプル", new[] { "simple", "字幕", "シンプル", "ナチュラル", "natural", "落ち着いた", "やさしい" }, "シンプル・字幕・落ち着いた",
            new[] { "Noto Sans JP", "BIZ UDPゴシック", "メイリオ", "游ゴシック" }, "#FFFFFF", "#FFD54F", "#000000", 5,
            null, "", "", "bottom", new[] { "フェードイン・アウト" }, "Sine",
            false, false, false, false, "band", Array.Empty<string>()),
        new("ドリーム", new[] { "dream", "ゆめかわ", "ふんわり", "パステル", "pastel", "ファンタジー", "fantasy" }, "ふんわり・夢・パステル・ファンタジー",
            new[] { "HG丸ｺﾞｼｯｸM-PRO", "UD デジタル 教科書体 NK", "メイリオ" }, "#FFFFFF", "#FFF3A6", "#9E7BFF", 7,
            "#2A2350", "#FF9ED8", "#8FE3FF", "center", new[] { "粒子が集まりながら登場退場", "ぼかしを解除しながら登場退場" }, "Sine",
            false, true, false, false, "", new[] { "反復拡大縮小" }),
    };

    /// <summary>AI に見せる、演出セットの説明</summary>
    public static string PvStylesText() => string.Join("、", PvStyles.Select(s => $"{s.Name}({s.Mood})"));

    static PvStyle PickStyle(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return PvStyles[0];
        name = name.Trim();
        return PvStyles.FirstOrDefault(s => s.Name == name)
               ?? PvStyles.FirstOrDefault(s => s.Aliases.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase)))
               ?? PvStyles.FirstOrDefault(s => name.Contains(s.Name) || s.Aliases.Any(a => name.Contains(a, StringComparison.OrdinalIgnoreCase)))
               ?? PvStyles[0];
    }

    static HashSet<string>? fontNames;
    /// <summary>この PC にあるフォントから、候補の順に選ぶ(無ければ null = YMM4 の標準のまま)</summary>
    static string? PickFont(IEnumerable<string> candidates)
    {
        if (fontNames == null)
        {
            fontNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var f in System.Windows.Media.Fonts.SystemFontFamilies)
                    foreach (var n in f.FamilyNames.Values) fontNames.Add(n);
            }
            catch { }
        }
        foreach (var c in candidates)
            if (!string.IsNullOrWhiteSpace(c) && fontNames.Contains(c.Trim())) return c.Trim();
        return null;
    }

    /// <summary>文字の幅(1文字 = 1.0、半角は 0.6)</summary>
    static double TextUnits(string t) => t.Sum(c => c == ' ' ? 0.35 : c < 0x2E80 ? 0.6 : 1.0);

    static string? Str(JsonObject a, params string[] keys)
    {
        foreach (var k in keys) if (a[k] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0) return s.Trim();
        return null;
    }

    static JsonObject Fx(params (string k, JsonNode? v)[] kv)
    {
        var o = new JsonObject();
        foreach (var (k, v) in kv) o[k] = v;
        return o;
    }

    static string Norm(string t) => new string(t.Where(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c)).ToArray());

    /// <summary>
    /// {"op":"pv","style":"エモ","lines":"auto","title":"曲名","artist":"歌った人","chorus":[5,6],
    ///  "colors":{"text":"#..","accent":"#..","outline":"#..","bg":"#.."},"font":"..","layout":"center|bottom|alternate|left|scatter|vertical",
    ///  "background":true,"flash":true,"size":1.0}
    /// </summary>
    static List<AiProposal> ExpandPv(JsonObject a, List<string> notes)
    {
        var res = new List<AiProposal>();
        var lines = ParseLyricLines(a);
        if (lines.Count == 0) { notes.Add("pv に歌詞の行がありません(「歌詞の書き起こし」が無い時は lines に [開始秒,終了秒,\"歌詞\"] を書いてください)"); return res; }
        var tl = Ymm.Timeline();
        double fps = tl != null ? ProjectSnapshot.FpsOf(tl) : 60;
        var vi = tl == null ? null : Ymm.Get(tl, "VideoInfo");
        double W = Math.Max(320, ToD(Ymm.Get(vi, "Width")) is var w && w > 0 ? w : 1920), H = Math.Max(240, ToD(Ymm.Get(vi, "Height")) is var h && h > 0 ? h : 1080);
        var st = PickStyle(Str(a, "style", "mood", "theme"));
        LastStyle = st.Name;
        var colors = a["colors"] as JsonObject ?? new JsonObject();
        string cText = Str(colors, "text") ?? Str(a, "textColor") ?? st.Text;
        string cAccent = Str(colors, "accent") ?? Str(a, "accentColor") ?? st.Accent;
        string cOutline = Str(colors, "outline") ?? st.Outline;
        string? cBg = Str(colors, "bg", "background") ?? st.Bg;
        var font = PickFont(new[] { Str(a, "font") ?? "" }.Concat(st.Fonts));
        var layout = Str(a, "layout") ?? st.Layout;
        bool vertical = layout == "vertical";
        bool wantBg = a["background"] is not JsonValue bgv || !bgv.TryGetValue<bool>(out var bgb) || bgb;
        bool flash = a["flash"] is JsonValue fv && fv.TryGetValue<bool>(out var fb) ? fb : st.Flash;
        double sizeMul = TryD(a["size"], out var sm) && sm > 0.3 && sm < 3 ? sm : 1.0;
        var song = Song;
        var an = song?.Analysis;
        double beat = an?.Beat ?? 0;
        string reasonHead = $"文字PV〔{st.Name}〕";

        // ---- サビ: AI の指定(1から数える行番号)、無ければ「くり返す行」と「音が大きい行」
        var chorus = new HashSet<int>();
        if (a["chorus"] is JsonArray ca)
            foreach (var c in ca) { if (TryD(c, out var ci) && ci >= 1 && ci <= lines.Count) chorus.Add((int)ci - 1); }
        if (a["chorus"] == null)
        {
            var counts = lines.GroupBy(l => Norm(l.text)).Where(g => g.Key.Length >= 3 && g.Count() >= 2).Select(g => g.Key).ToHashSet();
            for (int i = 0; i < lines.Count; i++) if (counts.Contains(Norm(lines[i].text))) chorus.Add(i);
            if (an != null && song != null && lines.Count >= 4)
            {
                var loud = lines.Select(l => an.LoudAt(l.st - song.Offset, l.en - song.Offset)).ToList();
                var sorted = loud.OrderBy(x => x).ToList();
                double median = sorted[sorted.Count / 2], loudTop = sorted[^1];
                for (int i = 0; i < lines.Count; i++)
                    if (loud[i] >= median + 2.5 && loud[i] >= loudTop - 3) chorus.Add(i);
            }
        }

        // ---- レイヤー: 背景 → 光の玉 → 帯 → 文字(重なる行は次の段) → フラッシュ
        int baseLayer = IntOf(a, "layer") ?? (tl == null ? 5 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(-1).Max() + 1);
        bool hasBg = wantBg && cBg != null;
        var sm0 = StyleMotion(st.Name);
        var bgPattern = Str(a, "bgPattern", "backgroundPattern", "pattern") ?? (a["background"] is JsonValue bpv && bpv.TryGetValue<string>(out var bps) ? bps : null) ?? sm0.bg;
        if (bgPattern == "none" || !BgPatterns.Contains(bgPattern)) bgPattern = "bokeh";
        // 文字ごとの動き: "chars":"chorus|all|none"、"charMotion":"spin|…"(サビは "chorusMotion")
        var charLines = Str(a, "chars", "charLines") ?? "chorus";
        var normalMotion = NormMotion(Str(a, "charMotion", "motion")) ?? sm0.normal;
        var chorusMotion = NormMotion(Str(a, "chorusMotion")) ?? NormMotion(Str(a, "charMotion", "motion")) ?? sm0.chorus;
        if (charLines == "none") { normalMotion = null; chorusMotion = null; }
        else if (charLines == "chorus" && Str(a, "charMotion", "motion") == null) { }
        else if (charLines == "chorus") normalMotion = null;
        var bgItems = new List<AiProposal>();
        int orbLayer = baseLayer;
        int bandLayer = baseLayer;
        int textLayer = bandLayer + (st.Band.Length > 0 ? 1 : 0);
        _ = orbLayer;
        var slotEnd = new List<int>();
        int SlotFor(int f, int len)
        {
            int s = 0;
            while (s < slotEnd.Count && slotEnd[s] > f) s++;
            if (s == slotEnd.Count) slotEnd.Add(0);
            slotEnd[s] = f + len;
            return s;
        }
        int F(double sec) => (int)Math.Round(sec * fps);

        double first = lines.Min(l => l.st), last = lines.Max(l => l.en);
        double songStart = song?.Offset ?? Math.Max(0, first - 3);
        double songEnd = song?.Analysis != null ? song.Offset + song.Analysis.Duration : last + 2;
        if (songEnd < last + 0.5) songEnd = last + 2;

        // ---- 区切り(背景の入れ替え・画面全体の動きに使う): 曲の始め・サビの出入り・8秒ほどごと
        var cuts = new List<double> { songStart };
        {
            bool pc = false;
            for (int i = 0; i < lines.Count; i++)
            {
                bool c = chorus.Contains(i);
                double at = Math.Max(songStart, lines[i].st - 0.1);
                if (((c != pc && i > 0) || at - cuts[^1] >= 8) && at - cuts[^1] >= 2) cuts.Add(at);
                pc = c;
            }
            if (cuts.Count > 1 && songEnd - cuts[^1] < 2) cuts.RemoveAt(cuts.Count - 1);
            cuts.Add(songEnd);
        }
        // 画面全体の動き(グループ制御)を、いちばん上のレイヤーに置く
        var camNode = a["camera"];
        bool wantCam = !(camNode is JsonValue cmv && cmv.TryGetValue<bool>(out var cmb) && !cmb) && !(camNode == null && st.Name == "シンプル");
        string? camChorus = camNode is JsonValue csv && csv.TryGetValue<string>(out var css) ? css : null;
        int bgBase = baseLayer + (wantCam ? 1 : 0);
        bandLayer = bgBase;
        textLayer = bandLayer + (st.Band.Length > 0 ? 1 : 0);

        // ---- 背景(曲の長さ全部): 図形を組み合わせて作る。区切りごとに種類と色が入れ替わる
        if (hasBg)
        {
            int bf = F(songStart), bl = Math.Max(1, F(songEnd) - bf);
            string c1 = NonEmpty(Str(colors, "a") ?? st.Orb1, cAccent), c2 = NonEmpty(Str(colors, "b") ?? st.Orb2, cText);
            bool changeBg = (Str(a, "bgChange", "backgroundChange") ?? "auto") is not ("none" or "off" or "false") && cuts.Count > 2;
            int used;
            if (changeBg) bgItems = ChangingBackground(bgPattern, cBg!, c1, c2, cAccent, cuts, fps, beat, bgBase, W, H, reasonHead + " 背景", IntOf(a, "scene"), out used);
            else { bgItems = BuildBackground(bgPattern, cBg!, c1, c2, cAccent, bf, bl, bgBase, W, H, fps, beat, reasonHead + $" 背景({bgPattern})", IntOf(a, "scene")); used = bgItems.Count; }
            res.AddRange(bgItems);
            bandLayer = bgBase + used;
            textLayer = bandLayer + (st.Band.Length > 0 ? 1 : 0);
        }

        // ---- タイトル(曲の始まりから、最初の歌詞の前まで)
        var title = Str(a, "title");
        if (title != null && first - songStart >= 1.2)
        {
            double ts = songStart + 0.2, te = Math.Min(first - 0.15, ts + 5);
            double size = Math.Min(H * 0.15, W * 0.8 / Math.Max(1, TextUnits(title))) * sizeMul;
            var props = Fx(("FontSize", size), ("FontColor", cAccent), ("X", 0), ("Y", -H * 0.04), ("Bold", true));
            if (font != null) props["Font"] = font;
            var fx = new List<(string, JsonObject?)>
            {
                ("縁取り", Fx(("StrokeThickness", st.OutlineWidth + 2), ("StrokeBrush", cOutline))),
                ("ぼかしを解除しながら登場退場", Fx(("Value", 30), ("EffectTimeSeconds", 0.8), ("IsOutEffect", false), ("EasingType", "Sine"))),
                ("フェードイン・アウト", Fx(("IsInEffect", false), ("EffectTimeSeconds", 0.5))),
                ("発光", Fx(("Strength", 40), ("Blur", 30))),
            };
            int f0 = F(ts), len = Math.Max(1, F(te) - f0);
            res.Add(new AiProposal { Op = "create", ItemType = "text", Text = title, Frame = f0, Length = len, Layer = textLayer + SlotFor(f0, len),
                Props = props, Effects = fx, Reason = reasonHead + " タイトル" });
            var artist = Str(a, "artist", "singer");
            if (artist != null)
            {
                var ap = Fx(("FontSize", size * 0.32), ("FontColor", cText), ("X", 0), ("Y", -H * 0.04 + size * 0.85));
                if (font != null) ap["Font"] = font;
                int af = f0 + F(0.4), al = Math.Max(1, len - F(0.4));
                res.Add(new AiProposal { Op = "create", ItemType = "text", Text = artist, Frame = af, Length = al, Layer = textLayer + SlotFor(af, al),
                    Props = ap, Effects = new() { ("縁取り", Fx(("StrokeThickness", 3), ("StrokeBrush", cOutline))), ("フェードイン・アウト", Fx(("EffectTimeSeconds", 0.5))) },
                    Reason = reasonHead + " 歌った人" });
            }
        }

        // ---- 歌詞の行
        bool prevChorus = false;
        for (int i = 0; i < lines.Count; i++)
        {
            var (s, e, text, lp, lay) = lines[i];
            bool ch = chorus.Contains(i);
            double dur = Math.Max(0.3, e - s);
            double next = i + 1 < lines.Count ? lines[i + 1].st : double.MaxValue;
            // 少し前から出して、次の行の少し前まで残す(同じ場所に出す配置では重ねない)
            double lead = Math.Min(0.15, dur * 0.2);
            bool samePlace = layout is "center" or "bottom" || ch;
            double tail = samePlace ? Math.Clamp(next - e - 0.05, 0, 0.5) : Math.Clamp(next - e + 0.3, 0.2, 0.9);
            double ts = Math.Max(0, s - lead), te = e + tail;
            if (te - ts < 0.6) te = ts + 0.6;
            double fxTime = Math.Clamp((te - ts) * 0.16, 0.15, 0.45);

            // 位置と大きさ(画面に収まるように)
            double baseSize = H * (vertical ? 0.085 : layout == "bottom" ? 0.07 : 0.095) * sizeMul * (ch ? 1.3 : 1.0);
            double units = Math.Max(1, TextUnits(text));
            string basePoint = "CenterCenter";
            double x = 0, y = 0, rot = 0, maxLen;
            var pos = ch && layout is not ("bottom" or "vertical") ? "center" : layout;
            switch (pos)
            {
                case "bottom": y = H * 0.36; maxLen = W * 0.88; break;
                case "alternate":
                    if (i % 2 == 0) { basePoint = "LeftCenter"; x = -W * 0.42; y = -H * 0.13; }
                    else { basePoint = "RightCenter"; x = W * 0.42; y = H * 0.15; }
                    maxLen = W * 0.80; break;
                case "left": basePoint = "LeftCenter"; x = -W * 0.43; y = ((i % 3) - 1) * H * 0.14; maxLen = W * 0.80; break;
                case "scatter":
                {
                    uint hsh = (uint)(i * 2654435761u + 12345u);
                    double r1 = (hsh % 1000) / 1000.0, r2 = (hsh / 1000 % 1000) / 1000.0, r3 = (hsh / 1000000 % 1000) / 1000.0;
                    x = (r1 - 0.5) * W * 0.30; y = (r2 - 0.5) * H * 0.50; rot = (r3 - 0.5) * 10;
                    maxLen = W * 0.86 - Math.Abs(x) * 2; break;
                }
                case "vertical":
                    basePoint = "VCenterCenter"; x = W * 0.30 - (i % 4) * W * 0.17; y = 0; maxLen = H * 0.86; break;
                default: maxLen = W * 0.86; break;
            }
            double size = Math.Min(baseSize, maxLen / units);
            size = Math.Max(H * 0.03, Math.Round(size));

            var props = Fx(("FontSize", size), ("FontColor", ch ? cAccent : cText), ("X", Math.Round(x)), ("Y", Math.Round(y)), ("BasePoint", basePoint));
            if (font != null) props["Font"] = font;
            if (rot != 0) props["Rotation"] = Math.Round(rot, 1);
            if (st.Typewriter && !ch) props["DisplayInterval"] = Math.Round(Math.Clamp(dur * 0.35 / Math.Max(1, text.Length), 0.02, 0.09), 3);
            if (lp != null) foreach (var (k, v) in lp) props[k] = v?.DeepClone();

            // エフェクト: 縁取り → (影) → 登場 → 退場(フェード) → (光・サビの動き)
            var fx = new List<(string, JsonObject?)> { ("縁取り", Fx(("StrokeThickness", st.OutlineWidth * (ch ? 1.3 : 1)), ("StrokeBrush", ch ? st.Outline : cOutline))) };
            if (st.Shadow) fx.Add(("影", Fx(("X", size * 0.06), ("Y", size * 0.06), ("Opacity", 55), ("Blur", 4), ("Brush", "#000000"))));
            var inName = Str(a, "in") ?? st.Ins[i % st.Ins.Length];
            fx.Add((inName, InParams(inName, fxTime, st.Easing, pos, i, size, font)));
            if (inName != "フェードイン・アウト") fx.Add(("フェードイン・アウト", Fx(("IsInEffect", false), ("EffectTimeSeconds", Math.Min(0.3, fxTime)))));
            if (st.Glow || ch) fx.Add(("発光", Fx(("Strength", ch ? 55 : 30), ("Blur", ch ? 30 : 20), ("IsColorizationEnabled", true), ("Color", cAccent))));
            if (ch)
                foreach (var c in st.ChorusFx)
                    fx.Add(c == "反復拡大縮小" ? (c, Fx(("Zoom", 104), ("Span", beat > 0 ? beat : 0.5))) : (c, null));

            int f0 = F(ts), len = Math.Max(1, F(te) - f0);
            int layer = lay ?? textLayer + SlotFor(f0, len);
            var lineReason = $"{reasonHead} 歌詞 {i + 1}/{lines.Count} 行" + (ch ? "(サビ)" : "");
            var motion = charLines == "all" ? (ch ? chorusMotion : normalMotion ?? chorusMotion) : ch ? chorusMotion : normalMotion;
            if (motion == "scatter" && (vertical || basePoint != "CenterCenter")) motion = "pop";
            if (motion == "scatter")
            {
                // 1文字ずつ別のアイテムにして、ばらばらの所から集まる
                props["DisplayInterval"] = 0;
                res.AddRange(ScatterChars(text, f0, len, -1000, x, y, size, fps, props, fx, W, H, i, IntOf(a, "scene"), lineReason + " 文字ごと"));
            }
            else
            {
                var tp = new AiProposal { Op = "create", ItemType = "text", Text = text, Frame = f0, Length = len, Layer = layer,
                    Props = props, Effects = fx, Scene = IntOf(a, "scene"), Reason = lineReason + (motion != null && motion != "none" ? $"(文字ごと: {motion})" : "") };
                if (motion != null && motion != "none") UseCharMotion(tp, motion, size, te - ts, i);
                res.Add(tp);
            }

            // 帯・下線
            double tw = Math.Min(maxLen, units * size), bx = basePoint == "LeftCenter" ? x + tw / 2 : basePoint == "RightCenter" ? x - tw / 2 : x;
            if (st.Band == "band" && !vertical)
                res.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = "四角形", Frame = f0, Length = len, Layer = bandLayer,
                    Props = Fx(("Color", "#000000"), ("Width", Math.Round(tw + size * 1.2)), ("Height", Math.Round(size * 1.6)), ("X", Math.Round(bx)), ("Y", Math.Round(y)), ("Opacity", 50)),
                    Effects = new() { ("フェードイン・アウト", Fx(("EffectTimeSeconds", fxTime))) }, Reason = reasonHead + $" 歌詞 {i + 1} 行の帯" });
            else if (st.Band == "line" && !vertical)
                res.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = "四角形", Frame = f0, Length = len, Layer = bandLayer,
                    Props = Fx(("Color", cAccent), ("Width", Math.Round(tw)), ("Height", Math.Max(4, Math.Round(size * 0.07))), ("X", Math.Round(bx)), ("Y", Math.Round(y + size * 0.72))),
                    Effects = new() { ("クリッピングを解除しながら登場退場", Fx(("InCropDirection", basePoint == "RightCenter" ? "Right" : "Left"), ("OutCropDirection", "Right"), ("EffectDuration", fxTime * 1.5))) },
                    Reason = reasonHead + $" 歌詞 {i + 1} 行の下線" });

            // サビに入る瞬間のフラッシュ
            if (flash && ch && !prevChorus)
            {
                int ff = F(Math.Max(0, s - 0.03)), fl = Math.Max(2, F(0.35));
                res.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = "四角形", Frame = ff, Length = fl, Layer = -1,
                    Props = Fx(("Color", "#FFFFFF"), ("Width", W * 1.1), ("Height", H * 1.1), ("Opacity", 60), ("Blend", "Add")),
                    Effects = new() { ("フェードイン・アウト", Fx(("IsInEffect", false), ("EffectTimeSeconds", 0.3))) }, Reason = reasonHead + " サビの入りのフラッシュ" });
            }
            prevChorus = ch;
        }
        // フラッシュは文字よりも上
        int top = textLayer + Math.Max(1, slotEnd.Count);
        // 演出セットで作る物は、YMM4 の標準アイテムのエフェクト(標準の縁取りなど)を外してから作る
        foreach (var pr in res) if (pr.Props != null) pr.Props["@clean"] = true;
        for (int i = 0; i < res.Count; i++) if (res[i].Layer == -1) res[i] = res[i].With(res[i].Frame, res[i].Length, top, res[i].Scene, res[i].Text, res[i].Reason);
        // 1文字ずつのアイテムは、フラッシュよりも下・ほかの文字よりも上の段に、1文字1段で置く(時間がちがう行は同じ段を使い回す)
        if (res.Any(r => r.Layer is >= -1000 and < -900))
        {
            for (int i = 0; i < res.Count; i++) if (res[i].Layer == top) res[i] = res[i].With(res[i].Frame, res[i].Length, top + 60, res[i].Scene, res[i].Text, res[i].Reason);
            for (int i = 0; i < res.Count; i++) if (res[i].Layer is >= -1000 and < -900) res[i] = res[i].With(res[i].Frame, res[i].Length, top + (res[i].Layer!.Value + 1000), res[i].Scene, res[i].Text, res[i].Reason);
            int maxChar = res.Where(r => r.Layer < top + 60).Select(r => r.Layer ?? 0).DefaultIfEmpty(top).Max();
            for (int i = 0; i < res.Count; i++) if (res[i].Layer == top + 60) res[i] = res[i].With(res[i].Frame, res[i].Length, maxChar + 1, res[i].Scene, res[i].Text, res[i].Reason);
        }

        // ---- 画面全体の動き: 区切りごとに、ふつうの所は ゆっくり、サビは 拍に合わせて強く
        if (wantCam)
        {
            int maxLayer = res.Select(r => r.Layer ?? 0).DefaultIfEmpty(baseLayer + 1).Max();
            var (verseCam, chorusCam) = StyleCamera(st.Name);
            if (camChorus != null) chorusCam = camChorus.Split(new[] { ',', '、', '+', ' ', '・' }, StringSplitOptions.RemoveEmptyEntries).Select(NormCamera).Where(x => x != null).Select(x => x!).DefaultIfEmpty("beat").ToArray();
            for (int i = 0; i + 1 < cuts.Count; i++)
            {
                double cs = cuts[i], ce = cuts[i + 1];
                bool chSec = lines.Select((l, k) => (l, k)).Any(t => chorus.Contains(t.k) && t.l.st >= cs - 0.2 && t.l.st < ce);
                var ms = chSec ? chorusCam : verseCam.Select(m => i % 2 == 1 && m == "zoomin" ? "zoomout" : m).ToArray();
                if (ms.Length == 0) continue;
                res.Add(CameraItem(F(cs), F(ce) - F(cs), baseLayer, maxLayer - baseLayer, CameraFx(ms, ce - cs, beat, H), reasonHead + $" 画面全体の動き〔{string.Join("・", ms)}〕" + (chSec ? "(サビ)" : ""), IntOf(a, "scene")));
            }
        }

        notes.Add($"文字PV「{st.Name}」: 歌詞 {lines.Count} 行(サビ {chorus.Count} 行)・区切り {cuts.Count - 1}" + (font != null ? $"・フォント {font}" : "") + (beat > 0 ? $"・拍 {60 / beat:0} BPM" : "") + $"・アイテム {res.Count} 個");
        return res;
    }

    /// <summary>登場エフェクトの設定(退場はフェードにそろえる)</summary>
    static JsonObject? InParams(string name, double time, string easing, string pos, int i, double size, string? font)
    {
        var o = Fx(("EffectTimeSeconds", time), ("IsOutEffect", false), ("EasingType", easing), ("EasingMode", "Out"));
        switch (name)
        {
            case "ぼかしを解除しながら登場退場": o["Value"] = Math.Round(size * 0.25); break;
            case "拡大しながら登場退場": o["Value"] = 0; o["EasingType"] = "Back"; break;
            case "回転しながら登場退場": o["ValueZ"] = i % 2 == 0 ? -25 : 25; o["EasingType"] = "Back"; break;
            case "移動しながら登場退場": o["Value"] = 0; o["Value2"] = Math.Round(size * 0.9); break;
            case "画面外から登場退場": o["Value"] = pos is "alternate" && i % 2 == 1 ? "Right" : "Left"; break;
            case "クリッピングを解除しながら登場退場":
                o.Remove("EffectTimeSeconds"); o.Remove("IsOutEffect");
                o["EffectDuration"] = time * 1.4; o["InCropDirection"] = pos is "alternate" && i % 2 == 1 ? "Right" : "Left"; o["OutCropDirection"] = "None"; break;
            case "テキストをシャッフルしながら登場退場":
                o = Fx(("EffectEnter", true), ("EffectExit", false), ("T", Math.Max(0.3, time * 1.5)), ("Katakana", true), ("Kanji", true), ("Hirakana", true));
                if (font != null) o["Font"] = font;
                break;
            case "ランダムラインで現れながら登場退場": o["Direction"] = i % 2 == 0 ? "Horizontal" : "Vertical"; break;
            case "粒子が集まりながら登場退場": o["EffectTimeSeconds"] = Math.Max(0.4, time * 1.4); break;
            case "フェードイン・アウト": o["IsOutEffect"] = true; break;
        }
        return o;
    }

    /// <summary>演出セットごとの、画面全体の動き(ふつうの所・サビ)</summary>
    static (string[] verse, string[] chorus) StyleCamera(string style) => style switch
    {
        "エモ" => (new[] { "sway" }, new[] { "beat", "zoomin" }),
        "ポップ" => (new[] { "sway" }, new[] { "punch", "beat" }),
        "クール" => (new[] { "zoomin" }, new[] { "punch", "shake" }),
        "サイバー" => (new[] { "zoomin" }, new[] { "punch", "beat", "glitch" }),
        "和風" => (new[] { "zoomin" }, new[] { "beat" }),
        "ドリーム" => (new[] { "sway" }, new[] { "beat", "hue" }),
        _ => (Array.Empty<string>(), Array.Empty<string>()),
    };

    static string OrbShape()
    {
        try
        {
            var list = Shapes();
            return list.FirstOrDefault(s => s.Name == "円")?.Name ?? list.FirstOrDefault(s => s.Name.Contains("円") && !s.Name.Contains("楕"))?.Name ?? "四角形";
        }
        catch { return "四角形"; }
    }

    static double ToD(object? v) { try { return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return 0; } }
}
