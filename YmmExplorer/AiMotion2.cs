using System.Text.Json.Nodes;

namespace YmmExplorer;

/// <summary>
/// 画面全体の動き(グループ制御で、下のレイヤーをまとめて動かす)・入れ替わる背景・1文字ずつ並べて動かす文字。
/// {"op":"camera","motion":"beat|shake|zoomin|zoomout|sway|punch|glitch|spin|blur|hue","time":秒,"length":秒}
/// {"op":"splitText","item":"#12","layout":"line|arc|circle|wave|stairs|scatter|vertical|mix","motion":"…","idle":"bob|swing|pulse|none"}
/// </summary>
public static partial class AiActions
{
    public static readonly string[] CameraMotions = { "beat", "shake", "zoomin", "zoomout", "sway", "punch", "glitch", "spin", "blur", "hue" };
    public static readonly string[] CharLayouts = { "line", "arc", "circle", "wave", "stairs", "scatter", "vertical", "mix" };

    static (double W, double H, double fps, object? tl) Screen()
    {
        var tl = Ymm.Timeline();
        double fps = tl != null ? ProjectSnapshot.FpsOf(tl) : 60;
        var vi = tl == null ? null : Ymm.Get(tl, "VideoInfo");
        double W = ToD(Ymm.Get(vi, "Width")) is var w && w > 0 ? w : 1920, H = ToD(Ymm.Get(vi, "Height")) is var h && h > 0 ? h : 1080;
        return (W, H, fps, tl);
    }

    // ===================== 画面全体の動き =====================

    static string? NormCamera(string? m)
    {
        if (string.IsNullOrWhiteSpace(m)) return null;
        m = m.Trim().ToLowerInvariant();
        return m switch
        {
            "beat" or "pulse" or "bounce" or "拍" or "ノリ" or "脈打つ" => "beat",
            "shake" or "camerashake" or "手ぶれ" or "揺れ" or "ゆれる" or "振動" => "shake",
            "zoomin" or "zoom" or "push" or "ズームイン" or "寄る" => "zoomin",
            "zoomout" or "pull" or "ズームアウト" or "引く" => "zoomout",
            "sway" or "float" or "ゆらゆら" or "漂う" => "sway",
            "punch" or "impact" or "hit" or "衝撃" or "ドン" => "punch",
            "glitch" or "noise" or "グリッチ" or "ノイズ" => "glitch",
            "spin" or "rotate" or "回転" => "spin",
            "blur" or "radial" or "放射" or "ぼかし" => "blur",
            "hue" or "color" or "rainbow" or "色" or "虹" or "色が変わる" => "hue",
            _ => CameraMotions.Contains(m) ? m : null,
        };
    }

    /// <summary>画面全体の動きのエフェクト(グループ制御に付ける)</summary>
    static List<(string, JsonObject?)> CameraFx(IEnumerable<string> motions, double secs, double beat, double H)
    {
        var fx = new List<(string, JsonObject?)>();
        double b = beat > 0 ? beat : 0.5;
        foreach (var m in motions.Distinct())
            switch (m)
            {
                case "beat": fx.Add(("反復拡大縮小", Fx(("Zoom", 104), ("Span", Math.Round(b, 3)), ("EasingType", "Expo"), ("EasingMode", "Out")))); break;
                case "shake": fx.Add(("CameraShake", Fx(("X", Math.Round(H * 0.008)), ("Y", Math.Round(H * 0.008)), ("Roll", 1.2), ("Span", 0.08)))); break;
                case "zoomin": fx.Add(("Zoom", Fx(("Zoom", Lin(100, 100 + Math.Min(25, secs * 1.5)))))); break;
                case "zoomout": fx.Add(("Zoom", Fx(("Zoom", Lin(100 + Math.Min(25, secs * 1.5), 100))))); break;
                case "sway":
                    fx.Add(("反復回転", Fx(("Z", 1.5), ("Span", Math.Round(b * 4, 3)), ("EasingType", "Sine"), ("EasingMode", "InOut"))));
                    fx.Add(("反復移動", Fx(("X", Math.Round(H * 0.012)), ("Y", Math.Round(H * 0.008)), ("Span", Math.Round(b * 6, 3)), ("EasingType", "Sine"), ("EasingMode", "InOut"))));
                    break;
                case "punch": fx.Add(("拡大しながら登場退場", Fx(("Value", 135), ("EffectTimeSeconds", 0.35), ("IsInEffect", true), ("IsOutEffect", false), ("EasingType", "Expo"), ("EasingMode", "Out")))); break;
                case "glitch":
                    fx.Add(("StripeGlitchNoise", Fx(("Probability", 25))));
                    fx.Add(("ChromaticAberration", Fx(("Strength", 6))));
                    break;
                case "spin": fx.Add(("Rotate", Fx(("Z", Lin(0, Math.Min(360, secs * 20)))))); break;
                case "blur": fx.Add(("RadialBlur", Fx(("Blur", 15)))); break;
                case "hue": fx.Add(("ColorCorrection", Fx(("HueRotation", Lin(0, Math.Min(360, secs * 20)))))); break;
            }
        return fx;
    }

    static AiProposal CameraItem(int f0, int len, int layer, int range, List<(string, JsonObject?)> fx, string reason, int? scene) =>
        new() { Op = "create", ItemType = "GroupItem", Frame = f0, Length = Math.Max(1, len), Layer = layer, Scene = scene,
                Props = Fx(("GroupRange", Math.Max(1, range)), ("IsComposite", true), ("@clean", true)), Effects = fx, Reason = reason };

    /// <summary>{"op":"camera"} 画面全体を動かす。いちばん奥の物より上(番号の小さい)レイヤーに、グループ制御を置く</summary>
    static List<AiProposal> ExpandCamera(JsonObject a, List<string> notes)
    {
        var res = new List<AiProposal>();
        var (W, H, fps, tl) = Screen();
        var motions = new List<string>();
        if (a["motion"] is JsonArray ma) foreach (var x in ma) { if (NormCamera(x?.ToString()) is { } m) motions.Add(m); }
        else foreach (var part in (Str(a, "motion", "type", "effect") ?? "beat").Split(new[] { ',', '、', '+', ' ', '・' }, StringSplitOptions.RemoveEmptyEntries)) if (NormCamera(part) is { } m) motions.Add(m);
        if (motions.Count == 0) motions.Add("beat");
        double time = TryD(a["time"] ?? a["start"], out var tv) ? tv : 0;
        var items = tl == null ? new List<object>() : ProjectSnapshot.ItemsOf(tl);
        int endF = items.Select(i => ToI(Ymm.Get(i, "Frame")) + ToI(Ymm.Get(i, "Length"))).DefaultIfEmpty((int)(10 * fps)).Max();
        double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 0.2 ? lv : Math.Max(1, endF / fps - time);
        int f0 = (int)Math.Round(time * fps), fl = Math.Max(1, (int)Math.Round(len * fps));
        // 映る物(音声以外)のうち、この時間にあるもの
        bool Visual(object i) => !i.GetType().Name.StartsWith("Audio", StringComparison.Ordinal);
        var inRange = items.Where(i => Visual(i) && ToI(Ymm.Get(i, "Frame")) < f0 + fl && f0 < ToI(Ymm.Get(i, "Frame")) + ToI(Ymm.Get(i, "Length"))).ToList();
        int top = inRange.Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(1).Min(), bottom = inRange.Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(1).Max();
        int layer = IntOf(a, "layer") ?? -1;
        if (layer < 0)
        {
            // 上の空いているレイヤー(この時間に何も無い)を探す
            for (int l = top - 1; l >= 0; l--)
                if (!items.Any(i => ToI(Ymm.Get(i, "Layer")) == l && ToI(Ymm.Get(i, "Frame")) < f0 + fl && f0 < ToI(Ymm.Get(i, "Frame")) + ToI(Ymm.Get(i, "Length")))) { layer = l; break; }
            if (layer < 0)
            {
                // 空きが無い: いちばん上の物から下を、まとめて1つ下のレイヤーへずらしてから置く
                layer = top;
                foreach (var it in items.Where(i => ToI(Ymm.Get(i, "Layer")) >= top).OrderByDescending(i => ToI(Ymm.Get(i, "Layer"))))
                    res.Add(new AiProposal { Op = "set", ItemId = AiItemIds.IdOf(it), Prop = "Layer", Value = JsonValue.Create((double)(ToI(Ymm.Get(it, "Layer")) + 1)), Reason = "画面全体の動き(グループ制御)を上に置くため、1つ下のレイヤーへずらす" });
                bottom++;
            }
        }
        var label = string.Join("・", motions);
        res.Add(CameraItem(f0, fl, layer, Math.Max(1, bottom - layer), CameraFx(motions, len, Song?.Analysis?.Beat ?? 0, H), $"画面全体の動き〔{label}〕", IntOf(a, "scene")));
        notes.Add($"画面全体の動き〔{label}〕: レイヤー {layer} のグループ制御で、その下 {Math.Max(1, bottom - layer)} 段をまとめて動かします");
        return res;
    }

    // ===================== 1文字ずつ並べて動かす =====================

    static string? NormLayout(string? l)
    {
        if (string.IsNullOrWhiteSpace(l)) return null;
        l = l.Trim().ToLowerInvariant();
        return l switch
        {
            "line" or "横" or "一列" => "line",
            "arc" or "弧" or "アーチ" or "curve" => "arc",
            "circle" or "ring" or "円" or "輪" => "circle",
            "wave" or "波" or "なみ" => "wave",
            "stairs" or "diagonal" or "階段" or "斜め" => "stairs",
            "scatter" or "random" or "バラバラ" or "ばらばら" or "散らす" => "scatter",
            "vertical" or "縦" or "縦書き" => "vertical",
            "mix" or "jump" or "大小" or "でこぼこ" => "mix",
            _ => CharLayouts.Contains(l) ? l : null,
        };
    }

    /// <summary>文字ごとの位置・傾き・大きさ(中心 cx,cy)</summary>
    static List<(char c, double x, double y, double rot, double scale)> LayoutChars(string text, string layout, double cx, double cy, double size, double W, double H, int seed)
    {
        var chars = text.Where(c => c != '\n' && c != '\r').ToList();
        var res = new List<(char, double, double, double, double)>();
        int n = chars.Count;
        double total = chars.Sum(c => TextUnits(c.ToString())) * size;
        double R(int i, int k) { uint x = (uint)((seed + 7) * 2654435761u + (uint)i * 40503u + (uint)k * 9176u); x ^= x >> 13; x *= 0x5bd1e995; x ^= x >> 15; return (x % 10000) / 10000.0; }
        double acc = -total / 2;
        for (int i = 0; i < n; i++)
        {
            var c = chars[i];
            double cw = TextUnits(c.ToString()) * size, mid = acc + cw / 2;
            acc += cw;
            double t = n <= 1 ? 0.5 : i / (double)(n - 1);
            switch (layout)
            {
                case "vertical": res.Add((c, cx, cy - (n - 1) * size * 0.55 + i * size * 1.1, 0, 1)); break;
                case "arc":
                {
                    double span = Math.Min(Math.PI * 0.9, total / (H * 0.45)), rad = total / Math.Max(0.3, span);
                    double ang = -span / 2 + span * t;
                    res.Add((c, cx + Math.Sin(ang) * rad, cy - Math.Cos(ang) * rad + rad * 0.85, ang * 180 / Math.PI, 1));
                    break;
                }
                case "circle":
                {
                    double rad = Math.Max(size * 1.2, n * size * 1.05 / (2 * Math.PI));
                    double ang = 2 * Math.PI * i / Math.Max(1, n) - Math.PI / 2;
                    res.Add((c, cx + Math.Cos(ang) * rad, cy + Math.Sin(ang) * rad, ang * 180 / Math.PI + 90, 1));
                    break;
                }
                case "wave": res.Add((c, cx + mid, cy + Math.Sin(i * 0.9) * size * 0.35, Math.Cos(i * 0.9) * 8, 1)); break;
                case "stairs": res.Add((c, cx + mid, cy + (i - (n - 1) / 2.0) * size * 0.3, 0, 1)); break;
                case "scatter":
                    res.Add((c, cx + (R(i, 1) - 0.5) * Math.Min(W * 0.7, total * 1.6), cy + (R(i, 2) - 0.5) * H * 0.45, (R(i, 3) - 0.5) * 30, 0.75 + R(i, 4) * 0.6));
                    break;
                case "mix": res.Add((c, cx + mid * 1.05, cy + (i % 2 == 0 ? -1 : 1) * size * 0.12, (i % 2 == 0 ? -1 : 1) * 6, i % 3 == 0 ? 1.3 : i % 3 == 1 ? 0.85 : 1.05)); break;
                default: res.Add((c, cx + mid, cy, 0, 1)); break;
            }
        }
        return res;
    }

    /// <summary>1文字1アイテムで、並べて動かす。layerBase から1文字1段</summary>
    static List<AiProposal> CharItems(string text, int f0, int len, int layerBase, double cx, double cy, double size, string layout, string motion, string? idle,
                                      JsonObject baseProps, List<(string, JsonObject?)> baseFx, double W, double H, double fps, double beat, int seed, int? scene, string reason)
    {
        var res = new List<AiProposal>();
        var pos = LayoutChars(text, layout, cx, cy, size, W, H, seed).Where(p => !char.IsWhiteSpace(p.c)).ToList();
        int n = Math.Max(1, pos.Count);
        int stepF = Math.Max(1, (int)Math.Round(Math.Clamp(len / fps * 0.3 / n, 0.03, 0.08) * fps));
        double b = beat > 0 ? beat : 0.5;
        for (int k = 0; k < pos.Count; k++)
        {
            var (c, x, y, rot, scale) = pos[k];
            int f = f0 + k * stepF, l = Math.Max(1, f0 + len - f);
            var props = (JsonObject)baseProps.DeepClone();
            props["X"] = Math.Round(x); props["Y"] = Math.Round(y); props["BasePoint"] = "CenterCenter"; props["Bold"] = true;
            props["FontSize"] = Math.Round(size * scale);
            if (Math.Abs(rot) > 0.1) props["Rotation"] = Math.Round(rot, 1);
            props.Remove("DisplayInterval"); props.Remove("IsDevidedPerCharacter"); props.Remove("Text");
            var fx = baseFx.Where(e => !(e.Item1.Contains("登場") || e.Item1.Contains("フェード"))).Select(e => (e.Item1, e.Item2?.DeepClone() as JsonObject)).ToList();
            if (motion == "scatter")
            {
                uint h = (uint)((seed + 1) * 7919 + k * 2654435761u);
                double r1 = (h % 1000) / 1000.0 - 0.5, r2 = (h / 1000 % 1000) / 1000.0 - 0.5, r3 = (h / 1000000 % 1000) / 1000.0 - 0.5;
                fx.Add(("移動しながら登場退場", Fx(("Value", Math.Round(r1 * W * 0.5)), ("Value2", Math.Round(r2 * H * 0.6)), ("EffectTimeSeconds", 0.6), ("IsInEffect", true), ("IsOutEffect", true), ("EasingType", "Expo"), ("EasingMode", "Out"))));
                fx.Add(("回転しながら登場退場", Fx(("ValueZ", Math.Round(r3 * 400)), ("EffectTimeSeconds", 0.6), ("IsInEffect", true), ("IsOutEffect", true), ("EasingType", "Expo"), ("EasingMode", "Out"))));
                fx.Add(("フェードイン・アウト", Fx(("EffectTimeSeconds", 0.25), ("IsInEffect", true), ("IsOutEffect", true))));
            }
            else fx.AddRange(CharInFx(motion == "none" ? "type" : motion, size * scale, motion is "drop" or "spin" ? 0.55 : 0.4, k));
            // 出た後もずっと動く(1文字ずつ出る時間がちがうので、動きがずれて波のようになる)
            switch (idle)
            {
                case "bob": fx.Add(("反復移動", Fx(("X", 0), ("Y", Math.Round(size * 0.1)), ("Span", Math.Round(b * 2, 3)), ("EasingType", "Sine"), ("EasingMode", "InOut")))); break;
                case "swing": fx.Add(("反復回転", Fx(("Z", 10), ("Span", Math.Round(b * 2, 3)), ("EasingType", "Sine"), ("EasingMode", "InOut")))); break;
                case "pulse": fx.Add(("反復拡大縮小", Fx(("Zoom", 112), ("Span", Math.Round(b, 3)), ("EasingType", "Expo"), ("EasingMode", "Out")))); break;
                case "spin": fx.Add(("Rotate", Fx(("Z", Lin(0, 360))))); break;
            }
            res.Add(new AiProposal { Op = "create", ItemType = "text", Text = c.ToString(), Frame = f, Length = l, Layer = layerBase + k, Scene = scene,
                Props = props, Effects = fx, Reason = $"{reason}「{c}」" });
        }
        return res;
    }

    static string? NormIdle(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().ToLowerInvariant();
        return s switch
        {
            "bob" or "float" or "ふわふわ" or "上下" or "跳ねる" => "bob",
            "swing" or "sway" or "ゆらゆら" or "揺れる" => "swing",
            "pulse" or "beat" or "拍" or "脈打つ" => "pulse",
            "spin" or "回る" or "回転" => "spin",
            "none" or "なし" => "none",
            _ => null,
        };
    }

    /// <summary>{"op":"splitText"} 今あるテキストを1文字ずつのアイテムに分けて、並べて動かす(元のテキストは消す)</summary>
    static List<AiProposal> ExpandSplitText(JsonObject a, List<string> notes)
    {
        var res = new List<AiProposal>();
        var (W, H, fps, tl) = Screen();
        var id = Str(a, "item", "id", "target") ?? "";
        if (id.Length > 0 && !id.StartsWith('#')) id = "#" + id;
        var src = id.Length > 0 ? AiItemIds.Find(id) : null;
        if (id.Length > 0 && src == null) { notes.Add($"splitText: {id} はもう無いので、分けませんでした(すでに分けた後かもしれません)"); return res; }
        string text = Str(a, "text") ?? (src != null ? Ymm.Get(src, "Text") as string ?? "" : "");
        if (text.Trim().Length == 0) { notes.Add("splitText: 分ける文字(item に #番号 か text)がありません"); return res; }
        // 同じ文字を、少しの間に2回分けない(AI が同じ指示を2回書いた時)
        lock (recentSplits)
        {
            recentSplits.RemoveAll(r => (DateTime.Now - r.at).TotalSeconds > 90);
            if (recentSplits.Any(r => r.key == id + "|" + text)) { notes.Add($"splitText: 「{Short(text)}」はもう分けたので、2回目は飛ばしました"); return res; }
            recentSplits.Add((id + "|" + text, DateTime.Now));
        }
        var st = PickStyle(Str(a, "style") ?? LastStyle);
        double First(object? v) => AiInspector.IsAnimation(v) ? AiInspector.AnimationValues(v!).Select(k => ToD(Ymm.Get(k, "Value"))).DefaultIfEmpty(0).First() : ToD(v);
        int f0 = src != null ? ToI(Ymm.Get(src, "Frame")) : (int)Math.Round((TryD(a["time"], out var tt) ? tt : Ymm.CurrentFrame() / fps) * fps);
        int len = src != null ? ToI(Ymm.Get(src, "Length")) : (int)Math.Round((TryD(a["length"], out var ll) ? ll : 3) * fps);
        double size = TryD(a["size"], out var sz) && sz > 4 ? sz : src != null ? First(Ymm.Get(src, "FontSize")) : H * 0.1;
        double x = TryD(a["x"], out var xv) ? xv : src != null ? First(Ymm.Get(src, "X")) : 0;
        double y = TryD(a["y"], out var yv) ? yv : src != null ? First(Ymm.Get(src, "Y")) : 0;
        // 左揃え・右揃えだった時は、中心に直す
        var bp = src != null ? Ymm.Get(src, "BasePoint")?.ToString() ?? "" : "";
        double tw = text.Sum(c => TextUnits(c.ToString())) * size;
        if (bp.StartsWith("Left")) x += tw / 2; else if (bp.StartsWith("Right")) x -= tw / 2;
        var layout = NormLayout(Str(a, "layout", "arrange", "shape")) ?? "line";
        var motion = NormMotion(Str(a, "motion", "anim")) ?? "pop";
        var idle = NormIdle(Str(a, "idle", "loop"));
        var props = Fx(("FontColor", Str(a, "color") ?? (src != null ? Ymm.Get(src, "FontColor")?.ToString() : null) ?? st.Text), ("@clean", true));
        var font = Str(a, "font") ?? (src != null ? Ymm.Get(src, "Font") as string : null) ?? PickFont(st.Fonts);
        if (font != null) props["Font"] = font;
        var fx = new List<(string, JsonObject?)> { ("縁取り", Fx(("StrokeThickness", Math.Max(3, st.OutlineWidth)), ("StrokeBrush", st.Outline))) };
        if (st.Shadow) fx.Add(("影", Fx(("X", size * 0.05), ("Y", size * 0.05), ("Opacity", 50), ("Blur", 5), ("Brush", "#000000"))));
        int layerBase = IntOf(a, "layer") ?? (tl == null ? 5 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(-1).Max() + 1);
        var head = $"1文字ずつ〔{layout}・{motion}" + (idle != null ? "・" + idle : "") + "〕";
        if (src != null) res.Add(new AiProposal { Op = "deleteItem", ItemId = id, Reason = head + " 元のテキストを、1文字ずつのアイテムに置きかえる" });
        res.AddRange(CharItems(text, f0, Math.Max(1, len), layerBase, x, y, size, layout, motion, idle, props, fx, W, H, fps, Song?.Analysis?.Beat ?? 0, text.Length, IntOf(a, "scene"), head));
        notes.Add($"{head}: 「{Short(text)}」を {res.Count(r => r.Op == "create")} 個のアイテムに分けました(レイヤー {layerBase}〜)");
        return res;
    }

    static string Short(string s) => s.Length > 16 ? s[..16] + "…" : s;
    static readonly List<(string key, DateTime at)> recentSplits = new();

    // ===================== 入れ替わる背景 =====================

    /// <summary>曲の区切り(サビの出入り・8秒ほど)ごとに、背景の種類と色を入れ替える。2つの段を交互に使い、重ねてなめらかに切り替える</summary>
    static List<AiProposal> ChangingBackground(string firstPattern, string bg, string c1, string c2, string accent, List<double> cuts, double fps, double beat,
                                               int layer0, double W, double H, string head, int? scene, out int layersUsed)
    {
        var res = new List<AiProposal>();
        var order = new List<string> { firstPattern };
        foreach (var p in new[] { "geo", "rings", "grid", "stripes", "sparkle", "bokeh", "wa" }) if (!order.Contains(p)) order.Add(p);
        // 色: 元の色 → アクセントと入れ替え → 色相を回した物 …
        var palettes = new List<(string bg, string a, string b, string acc)>
        {
            (bg, c1, c2, accent), (Shade(c1, 0.25), accent, c2, c1), (Shade(c2, 0.22), c1, accent, c2), (Shade(accent, 0.2), c2, c1, accent),
        };
        int band = 0, maxN = 0;
        double fade = 0.4;
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            double s = cuts[i], e = cuts[i + 1] + (i + 2 < cuts.Count ? fade : 0);
            var pal = palettes[i % palettes.Count];
            // 同じ種類が続かないように、元の種類と、ほかの種類を交互に
            string pattern = i % 2 == 0 ? firstPattern : order[1 + (i / 2) % (order.Count - 1)];
            int f0 = (int)Math.Round(s * fps), len = Math.Max(1, (int)Math.Round((e - s) * fps));
            var items = BuildBackground(pattern, pal.bg, pal.a, pal.b, pal.acc, f0, len, layer0 + band * 40, W, H, fps, beat, $"{head} 区切り{i + 1}({pattern})", scene);
            // 切り替わりは、上の段がふわっと出る/消える
            if (i > 0)
                foreach (var it in items) it.Effects!.Add(("フェードイン・アウト", Fx(("EffectTimeSeconds", fade), ("IsInEffect", true), ("IsOutEffect", i + 2 < cuts.Count))));
            maxN = Math.Max(maxN, items.Count);
            res.AddRange(items);
            band ^= 1;
        }
        // 段の番号を詰める(1つめの段: layer0〜、2つめの段: その次)
        for (int i = 0; i < res.Count; i++)
            if (res[i].Layer >= layer0 + 40) res[i] = res[i].With(res[i].Frame, res[i].Length, res[i].Layer - 40 + maxN, res[i].Scene, res[i].Text, res[i].Reason);
        layersUsed = cuts.Count > 2 ? maxN * 2 : maxN;
        return res;
    }

    /// <summary>色を暗くした物(背景の地の色に使う)</summary>
    static string Shade(string hex, double k)
    {
        try
        {
            var h = hex.TrimStart('#');
            if (h.Length == 8) h = h[2..];
            int r = Convert.ToInt32(h[..2], 16), g = Convert.ToInt32(h[2..4], 16), b = Convert.ToInt32(h[4..6], 16);
            return $"#{(int)(r * k):X2}{(int)(g * k):X2}{(int)(b * k):X2}";
        }
        catch { return "#101018"; }
    }
}
