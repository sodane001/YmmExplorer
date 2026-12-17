using System.Text.Json.Nodes;

namespace YmmExplorer;

/// <summary>
/// タイトル・テロップ・エンドロールを、演出セット(文字PV と同じ 7 種類)から整った形で作る。
/// {"op":"title","text":"動画のタイトル","sub":"小さい文字","style":"クール","time":秒,"length":秒}
/// {"op":"telop","text":"強調したい言葉","time":秒,"length":秒,"position":"bottom|top|center","style":…}
/// {"op":"ending","lines":["制作 …","音楽 …"],"time":秒,"length":秒,"style":…}
/// </summary>
public static partial class AiActions
{
    /// <summary>この会話で最後に使った演出セット(タイトル・テロップを、文字PV とそろえるため)</summary>
    public static string? LastStyle { get; set; }

    static List<AiProposal> ExpandCard(string kind, JsonObject a, List<string> notes)
    {
        var res = new List<AiProposal>();
        var tl = Ymm.Timeline();
        double fps = tl != null ? ProjectSnapshot.FpsOf(tl) : 60;
        var vi = tl == null ? null : Ymm.Get(tl, "VideoInfo");
        double W = ToD(Ymm.Get(vi, "Width")) is var w && w > 0 ? w : 1920, H = ToD(Ymm.Get(vi, "Height")) is var h && h > 0 ? h : 1080;
        var st = PickStyle(Str(a, "style", "mood", "theme") ?? LastStyle);
        LastStyle = st.Name;
        var colors = a["colors"] as JsonObject ?? new JsonObject();
        string cText = Str(colors, "text") ?? st.Text, cAccent = Str(colors, "accent") ?? st.Accent, cOutline = Str(colors, "outline") ?? st.Outline;
        var font = PickFont(new[] { Str(a, "font") ?? "" }.Concat(st.Fonts));
        int F(double sec) => (int)Math.Round(sec * fps);
        double time = TryD(a["time"] ?? a["start"] ?? a["at"], out var tv) ? tv : Ymm.CurrentFrame() / fps;
        int baseLayer = IntOf(a, "layer") ?? (tl == null ? 5 : ProjectSnapshot.ItemsOf(tl).Select(i => ToI(Ymm.Get(i, "Layer"))).DefaultIfEmpty(-1).Max() + 1);
        int? scene = IntOf(a, "scene");
        string head = $"{(kind == "title" ? "タイトル" : kind == "telop" ? "テロップ" : "エンドロール")}〔{st.Name}〕";

        JsonObject TextProps(double size, string color, double x, double y, string basePoint = "CenterCenter")
        {
            var p = Fx(("FontSize", Math.Round(size)), ("FontColor", color), ("X", Math.Round(x)), ("Y", Math.Round(y)), ("BasePoint", basePoint), ("@clean", true));
            if (font != null) p["Font"] = font;
            return p;
        }

        switch (kind)
        {
            case "title":
            {
                var text = Str(a, "text", "title") ?? "";
                if (text.Length == 0) { notes.Add("title に text(タイトルの文字)がありません"); return res; }
                var sub = Str(a, "sub", "subtitle", "caption");
                double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 0.5 ? lv : 4;
                double size = Math.Min(H * 0.13, W * 0.82 / Math.Max(1, TextUnits(text)));
                int f0 = F(time), fl = Math.Max(1, F(len));
                double fxT = Math.Clamp(len * 0.12, 0.3, 0.7);
                // 帯(アクセントの色の細い線)→ 主タイトル → 小さい文字
                res.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = "四角形", Frame = f0 + F(0.15), Length = Math.Max(1, fl - F(0.15)), Layer = baseLayer, Scene = scene,
                    Props = Fx(("Color", cAccent), ("Width", Math.Round(Math.Min(W * 0.86, TextUnits(text) * size * 1.08))), ("Height", Math.Max(4, Math.Round(size * 0.06))), ("Y", Math.Round(size * 0.68)), ("@clean", true)),
                    Effects = new() { ("クリッピングを解除しながら登場退場", Fx(("InCropDirection", "Left"), ("OutCropDirection", "Right"), ("EffectDuration", fxT * 1.3), ("EasingType", "Expo"))) },
                    Reason = head + " 下線" });
                res.Add(new AiProposal { Op = "create", ItemType = "text", Text = text, Frame = f0, Length = fl, Layer = baseLayer + 1, Scene = scene,
                    Props = TextProps(size, cText, 0, 0),
                    Effects = new()
                    {
                        ("縁取り", Fx(("StrokeThickness", st.OutlineWidth + 2), ("StrokeBrush", cOutline))),
                        ("影", Fx(("X", size * 0.05), ("Y", size * 0.05), ("Opacity", 50), ("Blur", 6), ("Brush", "#000000"))),
                        (st.Ins[0], InParams(st.Ins[0], fxT, st.Easing, "center", 0, size, font)),
                        ("フェードイン・アウト", Fx(("IsInEffect", false), ("EffectTimeSeconds", fxT))),
                    },
                    Reason = head + " 主タイトル" });
                if (sub != null)
                {
                    double ss = Math.Min(size * 0.36, W * 0.8 / Math.Max(1, TextUnits(sub)));
                    res.Add(new AiProposal { Op = "create", ItemType = "text", Text = sub, Frame = f0 + F(0.35), Length = Math.Max(1, fl - F(0.35)), Layer = baseLayer + 2, Scene = scene,
                        Props = TextProps(ss, cAccent, 0, size * 0.68 + ss * 1.1),
                        Effects = new() { ("縁取り", Fx(("StrokeThickness", Math.Max(2, st.OutlineWidth * 0.6)), ("StrokeBrush", cOutline))), ("フェードイン・アウト", Fx(("EffectTimeSeconds", fxT))) },
                        Reason = head + " 小さい文字" });
                }
                break;
            }
            case "telop":
            {
                var text = Str(a, "text") ?? "";
                if (text.Length == 0) { notes.Add("telop に text がありません"); return res; }
                double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 0.3 ? lv : Math.Clamp(0.8 + 0.12 * text.Length, 1.5, 5);
                var pos = Str(a, "position") ?? "bottom";
                double size = Math.Min(H * (pos == "center" ? 0.11 : 0.075), W * 0.84 / Math.Max(1, TextUnits(text)));
                double y = pos == "top" ? -H * 0.36 : pos == "center" ? 0 : H * 0.34;
                int f0 = F(time), fl = Math.Max(1, F(len));
                double fxT = Math.Clamp(len * 0.12, 0.2, 0.4);
                double tw = Math.Min(W * 0.92, TextUnits(text) * size);
                // 帯(半透明の黒) → 文字(強調は少し跳ねて出る)
                res.Add(new AiProposal { Op = "create", ItemType = "shape", Shape = "四角形", Frame = f0, Length = fl, Layer = baseLayer, Scene = scene,
                    Props = Fx(("Color", "#000000"), ("Opacity", 55), ("Width", Math.Round(tw + size * 1.4)), ("Height", Math.Round(size * 1.7)), ("Y", Math.Round(y)), ("@clean", true)),
                    Effects = new() { ("クリッピングを解除しながら登場退場", Fx(("InCropDirection", "Left"), ("OutCropDirection", "Right"), ("EffectDuration", fxT), ("EasingType", "Expo"))) },
                    Reason = head + " 帯" });
                res.Add(new AiProposal { Op = "create", ItemType = "text", Text = text, Frame = f0 + F(0.08), Length = Math.Max(1, fl - F(0.08)), Layer = baseLayer + 1, Scene = scene,
                    Props = TextProps(size, Str(a, "color") ?? (a["emphasis"] is JsonValue ev && ev.TryGetValue<bool>(out var eb) && eb ? cAccent : cText), 0, y),
                    Effects = new()
                    {
                        ("縁取り", Fx(("StrokeThickness", Math.Max(3, st.OutlineWidth)), ("StrokeBrush", cOutline))),
                        ("拡大しながら登場退場", Fx(("Value", 60), ("EffectTimeSeconds", fxT), ("IsOutEffect", false), ("EasingType", "Back"), ("EasingMode", "Out"))),
                        ("フェードイン・アウト", Fx(("IsInEffect", false), ("EffectTimeSeconds", fxT))),
                    },
                    Reason = head + " 文字" });
                break;
            }
            default:     // ending: 下から上へ流れるエンドロール
            {
                var lines = a["lines"] is JsonArray la ? la.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList()
                          : (Str(a, "text") ?? "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                if (lines.Count == 0) { notes.Add("ending に lines(流す文字の行)がありません"); return res; }
                double len = TryD(a["length"] ?? a["duration"], out var lv) && lv > 2 ? lv : Math.Clamp(lines.Count * 1.6, 6, 40);
                double size = Math.Min(H * 0.05, W * 0.8 / Math.Max(1, lines.Max(TextUnits)));
                double blockH = lines.Count * size * 1.6;
                var props = TextProps(size, cText, 0, 0);
                props["Y"] = new JsonObject { ["type"] = "直線移動", ["from"] = Math.Round(H / 2 + blockH / 2 + size), ["to"] = Math.Round(-H / 2 - blockH / 2 - size) };
                res.Add(new AiProposal { Op = "create", ItemType = "text", Text = string.Join("\n", lines), Frame = F(time), Length = Math.Max(1, F(len)), Layer = baseLayer, Scene = scene,
                    Props = props, Effects = new() { ("縁取り", Fx(("StrokeThickness", Math.Max(2, st.OutlineWidth * 0.6)), ("StrokeBrush", cOutline))) },
                    Reason = head + $" {lines.Count} 行" });
                break;
            }
        }
        notes.Add($"{head}: アイテム {res.Count} 個" + (font != null ? $"・フォント {font}" : ""));
        return res;
    }
}
