using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace YmmExplorer;

/// <summary>
/// AI が作った・変えたアイテムの仕上がりを点検する(人が見て直すような所)。
/// ・文字が画面からはみ出す → 小さくする・内側へ寄せる(直す提案を作る)
/// ・文字に縁取りも影も無く、下に絵や図形がある → 縁取りを付ける(直す提案を作る)
/// ・文字どうしが重なる・出る時間が短すぎる → AI の見直しで直してもらう(気づいた事として渡す)
/// </summary>
public static class AiQuality
{
    static readonly Regex IdRe = new(@"#\d+", RegexOptions.Compiled);

    /// <summary>実行した提案から、作った・変えたアイテムを集める(いまのタイムラインにある物だけ)</summary>
    public static List<object> TouchedItems(IEnumerable<AiProposal> done)
    {
        var tl = Ymm.Timeline();
        var alive = tl == null ? new HashSet<object>() : new HashSet<object>(ProjectSnapshot.ItemsOf(tl), ReferenceEqualityComparer.Instance);
        var res = new List<object>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var p in done)
        {
            if (p.State != "done") continue;
            var ids = new List<string>();
            if (p.Op is "create" or "place" or "duplicateItem") ids.AddRange(IdRe.Matches(p.Message ?? "").Select(m => m.Value));
            else if (!string.IsNullOrEmpty(p.ItemId)) ids.Add(p.ItemId);
            foreach (var id in ids)
                if (AiItemIds.Find(id) is { } it && alive.Contains(it) && seen.Add(it)) res.Add(it);
        }
        return res;
    }

    static double D(object? v)
    {
        if (v == null) return double.NaN;
        if (AiInspector.IsAnimation(v))
        {
            var vals = AiInspector.AnimationValues(v);
            // 動いている物(値が2つ以上で違う)は、位置の点検をしない
            var nums = vals.Select(k => { try { return Convert.ToDouble(Ymm.Get(k, "Value"), CultureInfo.InvariantCulture); } catch { return double.NaN; } }).ToList();
            if (nums.Count == 0) return double.NaN;
            return nums.Distinct().Count() == 1 ? nums[0] : double.NaN;
        }
        try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return double.NaN; }
    }

    static bool IsText(object it) => Ymm.Get(it, "Text") is string && Ymm.Get(it, "FontSize") != null;
    static int I(object it, string n) { try { return Convert.ToInt32(Ymm.Get(it, n) ?? 0, CultureInfo.InvariantCulture); } catch { return 0; } }

    /// <summary>文字の箱(画面の中心が 0,0)。動いている・読めない時は null</summary>
    static (double x0, double y0, double x1, double y1, double size)? Box(object it)
    {
        double size = D(Ymm.Get(it, "FontSize")), x = D(Ymm.Get(it, "X")), y = D(Ymm.Get(it, "Y"));
        double zoom = D(Ymm.Get(it, "Zoom"));
        if (double.IsNaN(size) || double.IsNaN(x) || double.IsNaN(y)) return null;
        if (!double.IsNaN(zoom) && zoom > 0) size *= zoom / 100;
        if (double.IsNaN(D(Ymm.Get(it, "Rotation"))) ) return null;
        var text = (Ymm.Get(it, "Text") as string ?? "").Replace("\r", "");
        var lines = text.Split('\n');
        double units = lines.Max(l => l.Sum(c => c == ' ' ? 0.35 : c < 0x2E80 ? 0.6 : 1.0));
        if (units <= 0) return null;
        var bp = Ymm.Get(it, "BasePoint")?.ToString() ?? "CenterCenter";
        bool vertical = bp.StartsWith("V", StringComparison.Ordinal);
        double w = vertical ? lines.Length * size * 1.25 : units * size, h = vertical ? units * size : lines.Length * size * 1.3;
        string vpart, hpart;
        if (vertical) { var rest = bp[1..]; vpart = rest.StartsWith("Top") ? "Top" : rest.StartsWith("Bottom") ? "Bottom" : "Center"; hpart = rest.EndsWith("Right") ? "Right" : rest.EndsWith("Left") ? "Left" : "Center"; }
        else { hpart = bp.StartsWith("Left") ? "Left" : bp.StartsWith("Right") ? "Right" : "Center"; vpart = bp.EndsWith("Top") ? "Top" : bp.EndsWith("Bottom") ? "Bottom" : "Center"; }
        double x0 = hpart == "Left" ? x : hpart == "Right" ? x - w : x - w / 2;
        double y0 = vpart == "Top" ? y : vpart == "Bottom" ? y - h : y - h / 2;
        return (x0, y0, x0 + w, y0 + h, size);
    }

    static bool HasReadability(object it)
    {
        var style = Ymm.Get(it, "Style")?.ToString() ?? "Normal";
        if (style != "Normal") return true;
        foreach (var fx in AiInspector.Effects(it, true))
        {
            var n = fx.GetType().Name;
            if (n.Contains("Outline") || n.Contains("Shadow") || n.Contains("Bloom") || n.Contains("FillBackground") || n.Contains("Glow")) return true;
        }
        return false;
    }

    static double Luma(object? c)
    {
        if (c is Color col) return (0.299 * col.R + 0.587 * col.G + 0.114 * col.B) / 255.0;
        return 1;
    }

    /// <summary>点検する。直す提案(すぐ実行してよい物)と、AI に見てもらう気づき</summary>
    public static (List<AiProposal> fixes, List<string> notes) Inspect(List<object> touched)
    {
        var fixes = new List<AiProposal>();
        var notes = new List<string>();
        var tl = Ymm.Timeline();
        if (tl == null || touched.Count == 0) return (fixes, notes);
        var vi = Ymm.Get(tl, "VideoInfo");
        double W = D(Ymm.Get(vi, "Width")), H = D(Ymm.Get(vi, "Height"));
        if (double.IsNaN(W) || W <= 0) W = 1920;
        if (double.IsNaN(H) || H <= 0) H = 1080;
        double fps = ProjectSnapshot.FpsOf(tl);
        var all = ProjectSnapshot.ItemsOf(tl).ToList();
        double mx = W * 0.04, my = H * 0.04;         // 端の余白
        var boxes = new Dictionary<object, (double x0, double y0, double x1, double y1, double size)>(ReferenceEqualityComparer.Instance);

        foreach (var it in touched.Where(IsText))
        {
            var id = AiItemIds.IdOf(it);
            var b = Box(it);
            if (b == null) continue;
            var (x0, y0, x1, y1, size) = b.Value;
            double fontSize = D(Ymm.Get(it, "FontSize"));
            double w = x1 - x0, h = y1 - y0;
            // 1) はみ出し: まず小さくして収め、それでも出る分は内側へ寄せる
            double availW = W - 2 * mx, availH = H - 2 * my;
            double scale = Math.Min(1, Math.Min(availW / w, availH / h));
            bool outside = x0 < -W / 2 + mx || x1 > W / 2 - mx || y0 < -H / 2 + my || y1 > H / 2 - my;
            if (outside)
            {
                if (scale < 0.98 && !double.IsNaN(fontSize))
                {
                    double ns = Math.Round(fontSize * Math.Max(0.45, scale) * 0.98);
                    fixes.Add(Set(id, "FontSize", ns, $"仕上げ: 文字が画面に収まるように小さく({fontSize:0} → {ns:0})"));
                    double k = ns / fontSize;
                    double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
                    // 小さくすると、基準点の側へ縮む
                    double ax = D(Ymm.Get(it, "X")), ay = D(Ymm.Get(it, "Y"));
                    x0 = ax + (x0 - ax) * k; x1 = ax + (x1 - ax) * k; y0 = ay + (y0 - ay) * k; y1 = ay + (y1 - ay) * k;
                }
                double dx = 0, dy = 0;
                if (x0 < -W / 2 + mx) dx = -W / 2 + mx - x0; else if (x1 > W / 2 - mx) dx = W / 2 - mx - x1;
                if (y0 < -H / 2 + my) dy = -H / 2 + my - y0; else if (y1 > H / 2 - my) dy = H / 2 - my - y1;
                if (Math.Abs(dx) > 1) fixes.Add(Set(id, "X", Math.Round(D(Ymm.Get(it, "X")) + dx), "仕上げ: 画面の端からはみ出さないように内側へ"));
                if (Math.Abs(dy) > 1) fixes.Add(Set(id, "Y", Math.Round(D(Ymm.Get(it, "Y")) + dy), "仕上げ: 画面の端からはみ出さないように内側へ"));
                x0 += dx; x1 += dx; y0 += dy; y1 += dy;
            }
            boxes[it] = (x0, y0, x1, y1, size);

            // 2) 読みやすさ: 縁取りも影も無く、下に絵・図形・動画がある時は、縁取りを付ける
            int f = I(it, "Frame"), len = I(it, "Length"), layer = I(it, "Layer");
            bool busyBelow = all.Any(o => !ReferenceEquals(o, it) && I(o, "Layer") < layer && I(o, "Frame") < f + len && f < I(o, "Frame") + I(o, "Length")
                                          && !(Ymm.Get(o, "Text") is string) && o.GetType().Name is var tn && !tn.Contains("Audio") && !tn.Contains("Voice"));
            if (busyBelow && !HasReadability(it))
            {
                bool light = Luma(Ymm.Get(it, "FontColor")) > 0.5;
                fixes.Add(new AiProposal
                {
                    Op = "addEffect", ItemId = id, Effect = "縁取り", Video = true,
                    Params = new JsonObject { ["StrokeThickness"] = Math.Max(2, Math.Round(size * 0.06)), ["StrokeBrush"] = light ? "#000000" : "#FFFFFF" },
                    Reason = "仕上げ: 背景の上でも読めるように縁取りを付ける", Title = $"{id}: 仕上げ — 縁取りを付ける(背景の上でも読めるように)",
                });
            }

            // 2.5) 小さすぎる
            if (size < H * 0.03) notes.Add($"{id}「{Short(Ymm.Get(it, "Text") as string)}」の文字は {size:0}px で、画面の高さ {H:0}px に対して小さく、読みにくいかもしれません(字幕でも {H * 0.055:0}px ぐらい)");

            // 3) 出る時間が短すぎる(歌詞は歌に合わせるので除く)
            var text = (Ymm.Get(it, "Text") as string ?? "").Trim();
            double sec = len / fps, need = 0.5 + 0.08 * text.Length;
            if (text.Length >= 6 && sec < need * 0.6) notes.Add($"{id}「{Short(text)}」は {sec:0.0} 秒しか出ず、読み切れないかもしれません(目安 {need:0.0} 秒)");
        }

        // 4) 文字どうしの重なり(同じ時間に、同じ所に出る)
        var texts = all.Where(IsText).ToList();
        foreach (var it in boxes.Keys)
        {
            var a = boxes[it];
            int f = I(it, "Frame"), len = I(it, "Length");
            foreach (var o in texts)
            {
                if (ReferenceEquals(o, it) || I(o, "Frame") >= f + len || f >= I(o, "Frame") + I(o, "Length")) continue;
                var ob = boxes.TryGetValue(o, out var bb) ? bb : Box(o);
                if (ob == null) continue;
                var bx = ob.Value;
                double ix = Math.Min(a.x1, bx.x1) - Math.Max(a.x0, bx.x0), iy = Math.Min(a.y1, bx.y1) - Math.Max(a.y0, bx.y0);
                if (ix <= 0 || iy <= 0) continue;
                double small = Math.Min((a.x1 - a.x0) * (a.y1 - a.y0), (bx.x1 - bx.x0) * (bx.y1 - bx.y0));
                if (ix * iy > small * 0.25 && string.CompareOrdinal(AiItemIds.IdOf(it), AiItemIds.IdOf(o)) < 0 || (ix * iy > small * 0.25 && !boxes.ContainsKey(o)))
                    notes.Add($"{AiItemIds.IdOf(it)}「{Short(Ymm.Get(it, "Text") as string)}」と {AiItemIds.IdOf(o)}「{Short(Ymm.Get(o, "Text") as string)}」が、同じ時間に重なって見えます");
            }
        }

        // 5) フォントの数(3つより多いと、ばらばらに見える)
        var fonts = texts.Select(t => Ymm.Get(t, "Font") as string).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToList();
        if (fonts.Count > 3) notes.Add($"このシーンでフォントが {fonts.Count} 種類使われています({string.Join("・", fonts.Take(6))})。2〜3種類にそろえると、まとまって見えます");
        return (fixes, notes.Distinct().ToList());
    }

    static string Short(string? s) { s = (s ?? "").Replace("\n", " "); return s.Length > 14 ? s[..14] + "…" : s; }

    static AiProposal Set(string id, string prop, double v, string reason) => new()
    {
        Op = "set", ItemId = id, Prop = prop, Value = JsonValue.Create(v), Reason = reason, Title = $"{id}: {reason}",
    };

    /// <summary>見直しのために撮る時間(作った・変えたアイテムが出ている所。近い所はまとめる。最大 max 枚)</summary>
    public static List<int> ReviewFrames(List<object> touched, int max)
    {
        var tl = Ymm.Timeline();
        double fps = tl == null ? 60 : ProjectSnapshot.FpsOf(tl);
        var cands = touched.Where(t => !(t.GetType().Name.Contains("Audio") || t.GetType().Name.Contains("Voice")))
                           .Select(t => { int f = I(t, "Frame"), len = I(t, "Length"); return f + Math.Min(len - 1, Math.Max(len / 2, (int)(0.6 * fps))); })
                           .OrderBy(f => f).ToList();
        var picked = new List<int>();
        foreach (var f in cands) if (picked.Count == 0 || f - picked[^1] > fps * 1.0) picked.Add(f);
        if (picked.Count <= max) return picked;
        return Enumerable.Range(0, max).Select(k => picked[(int)Math.Round((picked.Count - 1) * (double)k / (max - 1))]).Distinct().ToList();
    }
}
