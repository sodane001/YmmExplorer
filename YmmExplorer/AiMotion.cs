using System.Text.Json.Nodes;

namespace YmmExplorer;

/// <summary>
/// 図形を組み合わせた背景と、文字ごとに分けた動き(回転・落下・拡大・散らばりなど)。
/// {"op":"background","pattern":"geo|rings|grid|stripes|wa|sparkle|bokeh","time":秒,"length":秒,"style":"演出セット","colors":{"bg":"#..","a":"#..","b":"#..","accent":"#.."}}
/// {"op":"kinetic","text":"言葉","time":秒,"length":秒,"motion":"spin|flip|pop|drop|rise|blur|shake|type|scatter","position":"center|top|bottom","style":…}
/// </summary>
public static partial class AiActions
{
    public static readonly string[] BgPatterns = { "geo", "rings", "grid", "stripes", "wa", "sparkle", "bokeh" };
    public static readonly string[] CharMotions = { "spin", "flip", "pop", "drop", "rise", "blur", "shake", "type", "scatter" };

    /// <summary>演出セットごとの、背景の組み方と、文字ごとの動き(ふつうの行・サビ)</summary>
    static (string bg, string? normal, string? chorus) StyleMotion(string style) => style switch
    {
        "エモ" => ("rings", "blur", "rise"),
        "ポップ" => ("geo", "pop", "spin"),
        "クール" => ("stripes", null, "flip"),
        "サイバー" => ("grid", null, "scatter"),
        "和風" => ("wa", null, "blur"),
        "ドリーム" => ("sparkle", null, "pop"),
        _ => ("none", null, null),
    };

    static string? NormMotion(string? m)
    {
        if (string.IsNullOrWhiteSpace(m)) return null;
        m = m.Trim().ToLowerInvariant();
        return m switch
        {
            "spin" or "rotate" or "回転" or "くるくる" => "spin",
            "flip" or "3d" or "めくる" or "反転" => "flip",
            "pop" or "zoom" or "bounce" or "ポップ" or "拡大" or "ぽん" => "pop",
            "drop" or "fall" or "落下" or "落ちる" => "drop",
            "rise" or "up" or "slide" or "浮かぶ" or "せり上がる" => "rise",
            "blur" or "ぼかし" or "にじむ" => "blur",
            "shake" or "jitter" or "glitch" or "震える" or "揺れる" => "shake",
            "type" or "typewriter" or "タイプ" or "1文字ずつ" => "type",
            "scatter" or "assemble" or "explode" or "散らばる" or "集まる" or "バラバラ" => "scatter",
            "none" or "off" or "なし" => "none",
            _ => CharMotions.Contains(m) ? m : null,
        };
    }

    // ===================== 文字ごとの動き =====================

    /// <summary>1文字ずつの登場エフェクト(YMM4 の「文字ごとに分割」で、1文字ずつにかかる)</summary>
    static List<(string, JsonObject?)> CharInFx(string motion, double size, double t, int seed)
    {
        var fx = new List<(string, JsonObject?)>();
        JsonObject In(params (string k, JsonNode? v)[] kv)
        {
            var o = Fx(("EffectTimeSeconds", Math.Round(t, 3)), ("IsInEffect", true), ("IsOutEffect", false), ("EasingMode", "Out"));
            foreach (var (k, v) in kv) o[k] = v;
            return o;
        }
        switch (motion)
        {
            case "spin":
                fx.Add(("回転しながら登場退場", In(("ValueZ", seed % 2 == 0 ? 360 : -360), ("EasingType", "Cubic"))));
                fx.Add(("拡大しながら登場退場", In(("Value", 0), ("EasingType", "Back"))));
                break;
            case "flip":
                fx.Add(("回転しながら登場退場", In(("ValueY", 90), ("Is3D", true), ("EasingType", "Back"))));
                break;
            case "pop":
                fx.Add(("拡大しながら登場退場", In(("Value", 0), ("EasingType", "Back"))));
                break;
            case "drop":
                fx.Add(("移動しながら登場退場", In(("Value", 0), ("Value2", -Math.Round(size * 1.6)), ("EasingType", "Bounce"))));
                break;
            case "rise":
                fx.Add(("移動しながら登場退場", In(("Value", 0), ("Value2", Math.Round(size * 0.7)), ("EasingType", "Cubic"))));
                break;
            case "blur":
                fx.Add(("ぼかしを解除しながら登場退場", In(("Value", Math.Round(size * 0.3)), ("EasingType", "Sine"))));
                break;
            case "shake":
                fx.Add(("拡大しながら登場退場", In(("Value", 160), ("EasingType", "Expo"))));
                fx.Add(("RandomMove", Fx(("X", Math.Round(size * 0.035)), ("Y", Math.Round(size * 0.035)))));
                break;
        }
        // どの動きでも、1文字ずつふわっと出る
        fx.Add(("フェードイン・アウト", Fx(("EffectTimeSeconds", Math.Round(Math.Min(t, 0.3), 3)), ("IsInEffect", true), ("IsOutEffect", true))));
        return fx;
    }

    /// <summary>作るテキストの提案を「文字ごとに分割」にして、登場の動きを1文字ずつの物に置きかえる</summary>
    static void UseCharMotion(AiProposal p, string motion, double size, double dur, int seed)
    {
        if (p.Props == null || p.Effects == null || string.IsNullOrEmpty(p.Text)) return;
        int n = Math.Max(1, p.Text.Count(c => !char.IsWhiteSpace(c)));
        double interval = Math.Clamp(dur * 0.35 / n, 0.025, 0.08);
        double t = motion is "drop" or "spin" ? 0.55 : 0.4;
        p.Props["IsDevidedPerCharacter"] = true;
        p.Props["DisplayInterval"] = Math.Round(interval, 3);
        // 前の登場・退場の動きを外す(縁取り・影・発光・反復などは残す)
        p.Effects.RemoveAll(e => e.name.Contains("登場") || e.name.Contains("フェード") || e.name.Contains("Shuffle") || e.name.Contains("シャッフル"));
        p.Effects.AddRange(CharInFx(motion, size, t, seed));
    }

    /// <summary>1文字ずつ別のアイテムにして、ばらばらの所から集まってくる(散らばって消える)</summary>
    static List<AiProposal> ScatterChars(string text, int f0, int len, int layer, double x, double y, double size, double fps,
                                         JsonObject baseProps, List<(string, JsonObject?)> baseFx, double W, double H, int seed, int? scene, string reason)
    {
        var res = new List<AiProposal>();
        var chars = text.Where(c => c != '\n').ToList();
        double total = chars.Sum(c => TextUnits(c.ToString())) * size;
        double cx = x - total / 2;
        int n = Math.Max(1, chars.Count(c => !char.IsWhiteSpace(c)));
        int stepF = Math.Max(1, (int)Math.Round(Math.Clamp(len / fps * 0.3 / n, 0.03, 0.07) * fps));
        int k = 0;
        foreach (var c in chars)
        {
            double cw = TextUnits(c.ToString()) * size;
            double mid = cx + cw / 2;
            cx += cw;
            if (char.IsWhiteSpace(c)) continue;
            uint h = (uint)((seed + 1) * 7919 + k * 2654435761u);
            double r1 = (h % 1000) / 1000.0 - 0.5, r2 = (h / 1000 % 1000) / 1000.0 - 0.5, r3 = (h / 1000000 % 1000) / 1000.0 - 0.5;
            int f = f0 + k * stepF, l = Math.Max(1, f0 + len - f);
            var props = (JsonObject)baseProps.DeepClone();
            props["X"] = Math.Round(mid); props["Y"] = Math.Round(y); props["BasePoint"] = "CenterCenter"; props["Bold"] = true;
            props.Remove("DisplayInterval"); props.Remove("IsDevidedPerCharacter");
            var fx = baseFx.Where(e => !(e.Item1.Contains("登場") || e.Item1.Contains("フェード"))).Select(e => (e.Item1, e.Item2?.DeepClone() as JsonObject)).ToList();
            double t = 0.6;
            fx.Add(("移動しながら登場退場", Fx(("Value", Math.Round(r1 * W * 0.5)), ("Value2", Math.Round(r2 * H * 0.6)), ("EffectTimeSeconds", t), ("IsInEffect", true), ("IsOutEffect", true), ("EasingType", "Expo"), ("EasingMode", "Out"))));
            fx.Add(("回転しながら登場退場", Fx(("ValueZ", Math.Round(r3 * 400)), ("EffectTimeSeconds", t), ("IsInEffect", true), ("IsOutEffect", true), ("EasingType", "Expo"), ("EasingMode", "Out"))));
            fx.Add(("フェードイン・アウト", Fx(("EffectTimeSeconds", 0.25), ("IsInEffect", true), ("IsOutEffect", true))));
            res.Add(new AiProposal { Op = "create", ItemType = "text", Text = c.ToString(), Frame = f, Length = l, Layer = layer + k, Scene = scene,
                Props = props, Effects = fx, Reason = $"{reason}「{c}」" });
            k++;
        }
        return res;
    }

    /// <summary>{"op":"kinetic"} 1つの言葉を、文字ごとの動きで出す</summary>
    static List<AiProposal> ExpandKinetic(JsonObject a, List<string> notes)
    {
        var res = new List<AiProposal>();
        var text = Str(a, "text") ?? "";
        if (text.Length == 0) { notes.Add("kinetic に text がありません"); return res; }
        var tl = Ymm.Timeline();
        double fps = tl != null ? ProjectSnapshot.FpsOf(tl) : 60;
        var vi = tl == null ? null : Ymm.Get(tl, "VideoInfo");
        double W = ToD(Ymm.Get(vi, "Width")) is var w && w > 0 ? w : 1920, H = ToD(Ymm.Get(vi, "Height")) is var h && h > 0 ? h : 1080;
        var st = PickStyle(Str(a, "style", "mood", "theme") ?? LastStyle);
        LastStyle = st.Name;
        var colors = a["colors"] as JsonObject ?? new JsonObject();
        var motion = NormMotion(Str(a, "motion", "anim", "animation")) ?? StyleMotion(st.Name).chorus ?? "pop";
        var font = PickFont(new[] { Str(a, "font") ?? "" }.Concat(st.Fonts));
        double time = TryD(a["time"] ?? a["start"] ?? a["at"], out var tv) ? tv : Ymm.CurrentFrame() / fps;
        double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 0.3 ? lv : Math.Clamp(1.2 + 0.12 * text.Length, 2, 6);
        var pos = Str(a, "position") ?? "center";
        double size = TryD(a["size"] ?? a["FontSize"], out var sv) && sv > 4 ? sv : Math.Min(H * (pos == "center" ? 0.12 : 0.08), W * 0.84 / Math.Max(1, TextUnits(text)));
        double x = TryD(a["x"] ?? a["X"], out var xv) ? xv : 0;
        double y = TryD(a["y"] ?? a["Y"], out var yv) ? yv : pos == "top" ? -H * 0.33 : pos == "bottom" ? H * 0.33 : 0;
        int baseLayer = IntOf(a, "layer") ?? (tl == null ? 5 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(-1).Max() + 1);
        string color = Str(a, "color") ?? Str(colors, "text") ?? st.Accent;
        string outline = Str(colors, "outline") ?? st.Outline;
        int f0 = (int)Math.Round(time * fps), fl = Math.Max(1, (int)Math.Round(len * fps));
        var props = Fx(("FontSize", Math.Round(size)), ("FontColor", color), ("X", Math.Round(x)), ("Y", Math.Round(y)), ("BasePoint", "CenterCenter"), ("Bold", true), ("@clean", true));
        if (font != null) props["Font"] = font;
        var fx = new List<(string, JsonObject?)> { ("縁取り", Fx(("StrokeThickness", Math.Max(3, st.OutlineWidth)), ("StrokeBrush", outline))) };
        if (st.Shadow) fx.Add(("影", Fx(("X", size * 0.05), ("Y", size * 0.05), ("Opacity", 50), ("Blur", 5), ("Brush", "#000000"))));
        if (st.Glow) fx.Add(("発光", Fx(("Strength", 35), ("Blur", 24), ("IsColorizationEnabled", true), ("Color", st.Accent))));
        string head = $"文字の動き〔{st.Name}・{motion}〕";
        var layout = NormLayout(Str(a, "layout", "arrange"));
        var idle = NormIdle(Str(a, "idle", "loop"));
        if ((layout != null && layout != "line") || (idle != null && idle != "none"))
            res.AddRange(CharItems(text, f0, fl, baseLayer, x, y, size, layout ?? "line", motion, idle, props, fx, W, H, fps, Song?.Analysis?.Beat ?? 0, text.Length, IntOf(a, "scene"), head + (layout != null ? $"〔{layout}〕" : "")));
        else if (motion == "scatter")
            res.AddRange(ScatterChars(text, f0, fl, baseLayer, x, y, size, fps, props, fx, W, H, text.Length, IntOf(a, "scene"), head));
        else
        {
            var p = new AiProposal { Op = "create", ItemType = "text", Text = text, Frame = f0, Length = fl, Layer = baseLayer, Scene = IntOf(a, "scene"), Props = props, Effects = fx, Reason = head };
            if (motion != "none") UseCharMotion(p, motion, size, len, text.Length);
            res.Add(p);
        }
        notes.Add($"{head}: アイテム {res.Count} 個");
        return res;
    }

    /// <summary>create のテキストに、エフェクトに無い「文字ごとの動き」(バラバラに集まる・落ちてくる など)が書いてあれば、kinetic の形に直す</summary>
    static JsonObject? KineticFromCreate(JsonObject a)
    {
        if (a["text"] is not JsonValue tv || !tv.TryGetValue<string>(out var text) || text.Trim().Length == 0) return null;
        var fxText = a["effects"]?.ToJsonString() ?? "";
        string? motion = NormMotion(Str(a, "motion", "charMotion"));
        if (motion == null)
        {
            if (System.Text.RegularExpressions.Regex.IsMatch(System.Text.RegularExpressions.Regex.Unescape(fxText), "バラバラ|ばらばら|集ま|散って|散らば|scatter", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) motion = "scatter";
            else return null;
        }
        var props = a["props"] as JsonObject ?? new JsonObject();
        var k = new JsonObject { ["op"] = "kinetic", ["text"] = text, ["motion"] = motion };
        double fps = Ymm.Timeline() is { } tl ? ProjectSnapshot.FpsOf(tl) : 60;
        if (TryD(a["time"] ?? a["seconds"] ?? a["at"], out var t)) k["time"] = t;
        else if (TryD(a["frame"] ?? a["start"], out var f)) k["time"] = f / fps;
        if (TryD(a["length"] ?? a["frames"], out var l) && l > 0) k["length"] = l / fps;
        if (TryD(a["layer"], out var ly)) k["layer"] = ly;
        if (TryD(props["FontSize"], out var fs)) k["size"] = fs;
        if (TryD(props["X"], out var x)) k["x"] = x;
        if (TryD(props["Y"], out var y)) k["y"] = y;
        if (Str(props, "FontColor") is { } c) k["color"] = c;
        if (Str(props, "Font") is { } fo) k["font"] = fo;
        if (Str(a, "style") is { } st) k["style"] = st;
        if (a["scene"] != null) k["scene"] = a["scene"]!.DeepClone();
        return k;
    }

    // ===================== 図形を組み合わせた背景 =====================

    static string ShapeName(string want)
    {
        try { return Shapes().Any(s => s.Name == want) ? want : "四角形"; } catch { return "四角形"; }
    }

    static JsonObject Lin(double from, double to) => new() { ["type"] = "直線移動", ["from"] = Math.Round(from, 1), ["to"] = Math.Round(to, 1) };

    /// <summary>{"op":"background"} 図形を組み合わせた背景だけを作る</summary>
    static List<AiProposal> ExpandBackground(JsonObject a, List<string> notes)
    {
        var tl = Ymm.Timeline();
        double fps = tl != null ? ProjectSnapshot.FpsOf(tl) : 60;
        var vi = tl == null ? null : Ymm.Get(tl, "VideoInfo");
        double W = ToD(Ymm.Get(vi, "Width")) is var w && w > 0 ? w : 1920, H = ToD(Ymm.Get(vi, "Height")) is var h && h > 0 ? h : 1080;
        var st = PickStyle(Str(a, "style", "mood", "theme") ?? LastStyle);
        LastStyle = st.Name;
        var colors = a["colors"] as JsonObject ?? new JsonObject();
        var pattern = Str(a, "pattern", "type", "kind") ?? StyleMotion(st.Name).bg;
        if (pattern == "none") pattern = "bokeh";
        double time = TryD(a["time"] ?? a["start"], out var tv) ? tv : 0;
        int endF = tl == null ? 0 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Frame")) + ToI(Ymm.Get(i, "Length"))).DefaultIfEmpty(0).Max();
        double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 0.5 ? lv : Math.Max(5, endF / fps - time);
        // 背景はいちばん奥に置きたいので、レイヤーの指定が無い時は、空いている一番上の段から使う(重ね順は後で AI が直せる)
        int baseLayer = IntOf(a, "layer") ?? (tl == null ? 1 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(-1).Max() + 1);
        var res = BuildBackground(pattern, Str(colors, "bg") ?? st.Bg ?? "#101018", Str(colors, "a") ?? NonEmpty(st.Orb1, st.Accent), Str(colors, "b") ?? NonEmpty(st.Orb2, st.Text),
                                  Str(colors, "accent") ?? st.Accent, (int)Math.Round(time * fps), Math.Max(1, (int)Math.Round(len * fps)), baseLayer, W, H, fps, Song?.Analysis?.Beat ?? 0,
                                  $"背景〔{st.Name}・{pattern}〕", IntOf(a, "scene"));
        foreach (var pr in res) if (pr.Props != null) pr.Props["@clean"] = true;
        notes.Add($"背景〔{st.Name}・{pattern}〕: 図形 {res.Count} 個(レイヤー {baseLayer}〜{baseLayer + res.Count - 1})");
        return res;
    }

    static string NonEmpty(string a, string b) => string.IsNullOrEmpty(a) ? b : a;

    /// <summary>図形を組み合わせた背景。1つの図形に1つのレイヤーを使い、layer0 から奥→手前の順に置く</summary>
    static List<AiProposal> BuildBackground(string pattern, string bg, string c1, string c2, string accent, int f0, int len, int layer0,
                                            double W, double H, double fps, double beat, string head, int? scene)
    {
        var r = new List<AiProposal>();
        int L = layer0;
        double secs = len / fps;
        void Add(string shape, JsonObject props, string what, List<(string, JsonObject?)>? fx = null, int? f = null, int? l = null)
            => r.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = ShapeName(shape), Frame = f ?? f0, Length = l ?? len, Layer = L++, Scene = scene,
                                      Props = props, Effects = fx ?? new(), Reason = $"{head} {what}" });
        List<(string, JsonObject?)> Pulse(double zoom, double span) => new() { ("反復拡大縮小", Fx(("Zoom", zoom), ("Span", Math.Round(span, 3)))) };
        double pulse = beat > 0 ? beat : 0.5;
        double Hash(int i, int k) { uint x = (uint)(i * 2654435761u + (uint)k * 40503u + 977u); x ^= x >> 13; x *= 0x5bd1e995; x ^= x >> 15; return (x % 10000) / 10000.0; }

        Add("四角形", Fx(("Color", bg), ("Width", Math.Round(W * 1.05)), ("Height", Math.Round(H * 1.05))), "地の色");
        switch (pattern)
        {
            case "geo":     // ポップ: 回る三角形・輪・星・斜めの帯・点
                Add("四角形", Fx(("Color", c2), ("Width", Math.Round(W * 1.7)), ("Height", Math.Round(H * 0.16)), ("Opacity", 22), ("Rotation", -18), ("Y", Lin(-H * 0.55, H * 0.55))), "斜めの帯");
                Add("三角形", Fx(("Color", c1), ("Size", Math.Round(H * 0.95)), ("X", Math.Round(-W * 0.33)), ("Y", Math.Round(H * 0.12)), ("Opacity", 40), ("Rotation", Lin(-10, -10 + secs * 8))), "大きい三角形");
                Add("三角形", Fx(("Color", accent), ("Size", Math.Round(H * 0.55)), ("StrokeThickness", Math.Round(H * 0.018)), ("X", Math.Round(W * 0.31)), ("Y", Math.Round(-H * 0.16)), ("Opacity", 70), ("Rotation", Lin(20, 20 - secs * 12))), "三角形の枠");
                Add("円", Fx(("Color", c2), ("Size", Math.Round(H * 0.36)), ("StrokeThickness", Math.Round(H * 0.022)), ("X", Math.Round(W * 0.37)), ("Y", Math.Round(H * 0.3)), ("Opacity", 75)), "輪", Pulse(108, pulse));
                Add("星", Fx(("Color", accent), ("Size", Math.Round(H * 0.13)), ("X", Math.Round(-W * 0.4)), ("Y", Math.Round(-H * 0.33)), ("Opacity", 90), ("Rotation", Lin(0, secs * 30))), "星", Pulse(115, pulse));
                for (int i = 0; i < 4; i++)
                    Add("円", Fx(("Color", i % 2 == 0 ? c1 : accent), ("Size", Math.Round(H * (0.025 + Hash(i, 1) * 0.03))), ("X", Math.Round((Hash(i, 2) - 0.5) * W * 0.9)), ("Y", Math.Round((Hash(i, 3) - 0.5) * H * 0.85)), ("Opacity", 80)),
                        "点", new() { ("反復移動", Fx(("X", 0), ("Y", Math.Round(H * 0.03)), ("Span", 2 + i))) });
                break;
            case "rings":   // エモ: ぼかした光 + ゆっくり脈打つ同心円 + 昇っていく粒
                AddOrbs();
                for (int i = 0; i < 3; i++)
                    Add("円", Fx(("Color", i == 1 ? c2 : c1), ("Size", Math.Round(H * (0.45 + i * 0.33))), ("StrokeThickness", Math.Max(2, Math.Round(H * 0.004))), ("Opacity", 30 - i * 6)),
                        $"輪 {i + 1}", Pulse(104 + i, pulse * (2 + i)));
                for (int i = 0; i < 6; i++)
                    Add("円", Fx(("Color", "#FFFFFF"), ("Size", Math.Round(H * (0.006 + Hash(i, 4) * 0.01))), ("X", Math.Round((Hash(i, 5) - 0.5) * W * 0.9)), ("Y", Lin(H * (0.3 + Hash(i, 6) * 0.25), -H * (0.3 + Hash(i, 7) * 0.25))), ("Opacity", 55)),
                        "昇る粒", new() { ("ぼかし", Fx(("Blur", Math.Round(H * 0.003)))) });
                break;
            case "grid":    // サイバー: 格子 + 回る六角形 + 走る線
                for (int i = 0; i <= 6; i++)
                    Add("四角形", Fx(("Color", c1), ("Width", Math.Max(2, Math.Round(H * 0.002))), ("Height", Math.Round(H * 1.05)), ("X", Math.Round(-W / 2 + i * W / 6)), ("Opacity", 16)), "縦の線");
                for (int i = 0; i <= 4; i++)
                    Add("四角形", Fx(("Color", c1), ("Width", Math.Round(W * 1.05)), ("Height", Math.Max(2, Math.Round(H * 0.002))), ("Y", Lin(-H / 2 + i * H / 4, -H / 2 + (i + 1) * H / 4)), ("Opacity", 16)), "横の線");
                Add("六角形", Fx(("Color", c1), ("Size", Math.Round(H * 0.8)), ("StrokeThickness", Math.Round(H * 0.006)), ("Opacity", 55), ("Rotation", Lin(0, secs * 12))), "六角形",
                    new() { ("発光", Fx(("Strength", 40), ("Blur", 20))) });
                Add("六角形", Fx(("Color", c2), ("Size", Math.Round(H * 0.56)), ("StrokeThickness", Math.Round(H * 0.004)), ("Opacity", 45), ("Rotation", Lin(30, 30 - secs * 18))), "内側の六角形", Pulse(106, pulse));
                for (int i = 0; i < 3; i++)
                {
                    double yy = (Hash(i, 8) - 0.5) * H * 0.8;
                    int ff = f0 + (int)(len * (0.1 + i * 0.3)), fl = Math.Max(1, (int)Math.Round(fps * 1.2));
                    if (ff + fl <= f0 + len)
                        Add("四角形", Fx(("Color", i == 1 ? c2 : accent), ("Width", Math.Round(W * 0.35)), ("Height", Math.Max(3, Math.Round(H * 0.004))), ("Y", Math.Round(yy)), ("X", Lin(-W * 0.75, W * 0.75)), ("Opacity", 80)),
                            "走る光の線", new() { ("発光", Fx(("Strength", 60), ("Blur", 16))) }, ff, fl);
                }
                break;
            case "stripes": // クール: 斜めの細い線が流れる + 画面の枠 + 大きい輪
                for (int i = 0; i < 4; i++)
                    Add("四角形", Fx(("Color", i % 2 == 0 ? c1 : accent), ("Width", Math.Round(W * 1.4)), ("Height", Math.Max(3, Math.Round(H * (0.006 + i * 0.003)))), ("Rotation", -24),
                        ("X", Lin(-W * 0.25 + i * W * 0.1, W * 0.25 + i * W * 0.1)), ("Y", Math.Round((i - 1.5) * H * 0.22)), ("Opacity", 35)), "斜めの線");
                Add("円", Fx(("Color", c2), ("Size", Math.Round(H * 1.1)), ("StrokeThickness", Math.Round(H * 0.01)), ("X", Math.Round(W * 0.42)), ("Opacity", 30), ("Rotation", Lin(0, secs * 6))), "大きい輪");
                {
                    double m = H * 0.045, t = Math.Max(3, Math.Round(H * 0.004));
                    Add("四角形", Fx(("Color", accent), ("Width", Math.Round(W - m * 2)), ("Height", t), ("Y", Math.Round(-H / 2 + m)), ("Opacity", 60)), "枠(上)");
                    Add("四角形", Fx(("Color", accent), ("Width", Math.Round(W - m * 2)), ("Height", t), ("Y", Math.Round(H / 2 - m)), ("Opacity", 60)), "枠(下)");
                }
                break;
            case "wa":      // 和風: 日の丸のような円 + 流れる雲 + 金の線 + 扇
                Add("円", Fx(("Color", c1), ("Size", Math.Round(H * 0.72)), ("X", Math.Round(W * 0.24)), ("Y", Math.Round(-H * 0.08)), ("Opacity", 75)), "日", new() { ("ぼかし", Fx(("Blur", Math.Round(H * 0.004)))) });
                Add("扇形", Fx(("Color", c2), ("Size", Math.Round(H * 0.6)), ("X", Math.Round(-W * 0.42)), ("Y", Math.Round(H * 0.42)), ("Opacity", 35), ("Rotation", -30)), "扇");
                for (int i = 0; i < 3; i++)
                    Add("円", Fx(("Color", i == 1 ? "#FFFFFF" : c2), ("Width", Math.Round(W * (0.3 + i * 0.08))), ("Height", Math.Round(H * 0.05)), ("Y", Math.Round(H * (0.05 + i * 0.12))),
                        ("X", Lin(-W * (0.3 - i * 0.2), -W * (0.3 - i * 0.2) + W * 0.12)), ("Opacity", 25)), "雲");
                Add("四角形", Fx(("Color", c2), ("Width", Math.Round(W * 0.9)), ("Height", Math.Max(2, Math.Round(H * 0.003))), ("Y", Math.Round(H * 0.4)), ("Opacity", 60)), "金の線");
                break;
            case "sparkle": // ドリーム: 光 + またたく星
                AddOrbs();
                for (int i = 0; i < 10; i++)
                    Add("星", Fx(("Color", i % 3 == 0 ? accent : "#FFFFFF"), ("Size", Math.Round(H * (0.015 + Hash(i, 9) * 0.035))), ("X", Math.Round((Hash(i, 10) - 0.5) * W * 0.92)), ("Y", Math.Round((Hash(i, 11) - 0.5) * H * 0.88)),
                        ("Opacity", 85), ("Rotation", Lin(0, (Hash(i, 12) - 0.5) * secs * 40))), "星", new() { ("RepeatOpacity", Fx(("Opacity", 70), ("Span", Math.Round(1.2 + Hash(i, 13) * 2, 2)))) });
                break;
            default:        // bokeh: ぼかした光 + 漂う玉
                AddOrbs();
                for (int i = 0; i < 6; i++)
                    Add("円", Fx(("Color", i % 2 == 0 ? c1 : c2), ("Size", Math.Round(H * (0.05 + Hash(i, 14) * 0.08))), ("X", Math.Round((Hash(i, 15) - 0.5) * W * 0.9)), ("Y", Lin(H * 0.2, -H * 0.2)), ("Opacity", 30)),
                        "漂う玉", new() { ("ぼかし", Fx(("Blur", Math.Round(H * 0.012)))) });
                break;
        }
        return r;

        void AddOrbs()
        {
            var orbs = new[] { (c1, -W * 0.28, -H * 0.18, 38.0, H * 0.95), (c2, W * 0.30, H * 0.22, 24.0, H * 0.7) };
            int k = 0;
            foreach (var (col, x, y, op, size) in orbs)
            {
                var fx = new List<(string, JsonObject?)>
                {
                    ("ぼかし", Fx(("Blur", H * 0.12))),
                    ("反復移動", Fx(("X", k == 0 ? W * 0.06 : -W * 0.05), ("Y", k == 0 ? H * 0.04 : -H * 0.05), ("Span", 6.0 + k * 2))),
                };
                Add("円", Fx(("Color", col), ("Size", size), ("X", x), ("Y", y), ("Opacity", op)), "ぼかした光", fx);
                k++;
            }
        }
    }
}
