using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace YmmExplorer;

// ---------- 保存の形 ----------
public sealed class ProgressSessionData
{
    public string Id { get; set; } = "";
    /// <summary>編集した日(yyyy-MM-dd)</summary>
    public string Date { get; set; } = "";
    /// <summary>始めた時刻(HH:mm)。無ければ空</summary>
    public string Start { get; set; } = "";
    /// <summary>作業した時間(分)</summary>
    public int Minutes { get; set; }
    /// <summary>全体の進度(始めた時 → 終わった時)</summary>
    public int From { get; set; }
    public int To { get; set; }
    /// <summary>動画が進んだ長さ(秒)</summary>
    public int VideoSeconds { get; set; }
    public string Memo { get; set; } = "";
}

/// <summary>いま計測しているセッション</summary>
public sealed class ProgressRunningData
{
    public const string TimeFormat = "yyyy-MM-ddTHH:mm:ss";

    public string Start { get; set; } = "";
    /// <summary>最後に動いていた時刻(1分ごと)。YMM4 が落ちた時は、ここまでを記録する</summary>
    public string LastSeen { get; set; } = "";
    /// <summary>計測している YMM4 のプロセス番号</summary>
    public int Pid { get; set; }
    public int From { get; set; }
    /// <summary>始めた時の、工程ごとの進度(どの工程を進めたかを書くため)</summary>
    public Dictionary<string, int> Steps { get; set; } = new();
    public string YmmProject { get; set; } = "";
    /// <summary>YMM4 のタイムラインの長さ(秒)。分からない時・別の動画を開いている時は null</summary>
    public double? VideoStart { get; set; }
    public double? VideoLast { get; set; }
}

/// <summary>YMM4 で開いているプロジェクトの名前と、動画の長さ(秒)</summary>
public readonly record struct YmmVideoInfo(string Project, double? Seconds);

/// <summary>編集1回分の記録</summary>
public sealed class ProgressSession
{
    readonly ProgressSessionData d;
    static readonly CultureInfo Ja = CultureInfo.GetCultureInfo("ja-JP");

    public ProgressSession(ProgressSessionData data)
    {
        d = data;
        if (string.IsNullOrEmpty(d.Id)) d.Id = Guid.NewGuid().ToString("N");
        d.Minutes = Math.Clamp(d.Minutes, 0, ProgressTime.MaxMinutes);
        d.From = Math.Clamp(d.From, 0, 100);
        d.To = Math.Clamp(d.To, 0, 100);
        d.VideoSeconds = Math.Max(0, d.VideoSeconds);
        d.Start ??= "";
        d.Memo ??= "";
        Date = DateTime.TryParseExact(d.Date, ProgressProject.DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : DateTime.Today;
    }

    public ProgressSessionData ToData() => new()
    {
        Id = d.Id, Date = Date.ToString(ProgressProject.DateFormat, CultureInfo.InvariantCulture), Start = d.Start,
        Minutes = d.Minutes, From = d.From, To = d.To, VideoSeconds = d.VideoSeconds, Memo = d.Memo,
    };

    public string Id => d.Id;
    public DateTime Date { get; }
    public string Start => d.Start;
    public int Minutes => d.Minutes;
    public int From => d.From;
    public int To => d.To;
    public int VideoSeconds => d.VideoSeconds;
    public string Memo => d.Memo;
    public bool HasMemo => d.Memo.Length > 0;
    public bool HasVideo => d.VideoSeconds > 0;

    /// <summary>並べる時の順番(日にち+始めた時刻)</summary>
    public DateTime SortKey => Date + (ProgressTime.ParseClock(d.Start) ?? TimeSpan.Zero);

    public string DateText => Date.ToString(Date.Year == DateTime.Today.Year ? "M月d日(ddd)" : "yyyy年M月d日(ddd)", Ja);
    public string ClockText
    {
        get
        {
            if (ProgressTime.ParseClock(d.Start) is not { } s) return "";
            var end = s + TimeSpan.FromMinutes(d.Minutes);
            return $"{s:h\\:mm}〜{end.Hours}:{end.Minutes:00}";
        }
    }
    public string WorkText => ProgressTime.WorkText(d.Minutes);
    public string ProgressText => $"{d.From}% → {d.To}%";
    public string GainText => d.To >= d.From ? $"+{d.To - d.From}%" : $"−{d.From - d.To}%";
    public string VideoText => "+" + ProgressTime.VideoText(d.VideoSeconds);
    public double FromValue => Math.Min(d.From, d.To);
    public double ToValue => d.To;
}

/// <summary>時間の読み書き</summary>
public static class ProgressTime
{
    public const int MaxMinutes = 99 * 60;

    static string Clean(string? s) => Regex.Replace((s ?? "").Normalize(NormalizationForm.FormKC), @"\s", "");

    static double Num(Group g) => g.Success ? double.Parse(g.Value, CultureInfo.InvariantCulture) : 0;

    public static string WorkText(int minutes)
        => minutes < 60 ? $"{minutes}分" : minutes % 60 == 0 ? $"{minutes / 60}時間" : $"{minutes / 60}時間{minutes % 60}分";

    public static string VideoText(int seconds)
    {
        int h = seconds / 3600, m = seconds / 60 % 60, s = seconds % 60;
        var t = (h > 0 ? $"{h}時間" : "") + (m > 0 ? $"{m}分" : "") + (s > 0 ? $"{s}秒" : "");
        return t.Length > 0 ? t : "0秒";
    }

    /// <summary>作業した時間を分で読む: 「1時間30分」「1時間半」「90分」「1:30」「1.5時間」「90」(= 分)</summary>
    public static int? ParseWork(string? text)
    {
        var t = Clean(text);
        double min;
        var m = Regex.Match(t, @"^(\d{1,2}):([0-5]\d)$");
        if (m.Success) min = Num(m.Groups[1]) * 60 + Num(m.Groups[2]);
        else if ((m = Regex.Match(t, @"^(\d{1,4})$")).Success) min = Num(m.Groups[1]);
        else
        {
            m = Regex.Match(t, @"^(?:(\d{1,2}(?:\.\d{1,2})?)時間(半)?)?(?:(\d{1,4})分)?$");
            if (!m.Success || t.Length == 0) return null;
            min = Num(m.Groups[1]) * 60 + (m.Groups[2].Success ? 30 : 0) + Num(m.Groups[3]);
        }
        return min is > 0 and <= MaxMinutes ? (int)Math.Round(min) : null;
    }

    /// <summary>動画の長さを秒で読む: 「1:20」「1:02:03」「1分20秒」「90秒」「2分」「2」(= 分)。空は 0</summary>
    public static int? ParseVideo(string? text)
    {
        var t = Clean(text).TrimStart('+');
        if (t.Length == 0) return 0;
        var m = Regex.Match(t, @"^(?:(\d{1,2}):)?(\d{1,3}):([0-5]\d)$");
        if (m.Success) return (int)(Num(m.Groups[1]) * 3600 + Num(m.Groups[2]) * 60 + Num(m.Groups[3]));
        if (Regex.IsMatch(t, @"^\d{1,3}$")) return int.Parse(t) * 60;
        m = Regex.Match(t, @"^(?:(\d{1,2})時間)?(?:(\d{1,3})分)?(?:(\d{1,5})秒)?$");
        return m.Success ? (int)(Num(m.Groups[1]) * 3600 + Num(m.Groups[2]) * 60 + Num(m.Groups[3])) : null;
    }

    /// <summary>時刻を読む: 「21:00」「21時」「21時30分」「午後9時」</summary>
    public static TimeSpan? ParseClock(string? text)
    {
        var m = Regex.Match(Clean(text), @"^(午前|午後)?(\d{1,2})(?::([0-5]\d)|時(?:([0-5]?\d)分|(半))?)$");
        if (!m.Success) return null;
        int h = (int)Num(m.Groups[2]);
        if (m.Groups[1].Success)
        {
            if (h > 12) return null;
            h = h % 12 + (m.Groups[1].Value == "午後" ? 12 : 0);
        }
        if (h > 23) return null;
        return new TimeSpan(h, m.Groups[5].Success ? 30 : (int)(Num(m.Groups[3]) + Num(m.Groups[4])), 0);
    }

    /// <summary>進度(%)を読む</summary>
    public static int? ParsePercent(string? text)
        => int.TryParse(Clean(text).TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v <= 100 ? v : null;

    /// <summary>編集した日を読む。年を書かない時は、今日までで いちばん近い日にする</summary>
    public static DateTime? ParsePastDate(string? text, DateTime today)
    {
        var t = Clean(text);
        if (t == "昨日") return today.AddDays(-1);
        if (t is "おととい" or "一昨日") return today.AddDays(-2);
        if (ProgressProject.ParseDate(t, today) is not { } d) return null;
        if (d <= today) return d;
        return Regex.IsMatch(t, @"^\d{4}") || t.EndsWith("後") || t.StartsWith('明') || t.StartsWith('あ') ? null : d.AddYears(-1);
    }

    internal static DateTime? ParseStamp(string? s)
        => DateTime.TryParseExact(s, ProgressRunningData.TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    internal static string Stamp(DateTime t) => t.ToString(ProgressRunningData.TimeFormat, CultureInfo.InvariantCulture);

    /// <summary>そのプロセスが、今も動いている別の YMM4 か</summary>
    internal static bool IsOtherYmmAlive(int pid)
    {
        if (pid <= 0 || pid == Environment.ProcessId) return false;
        try
        {
            using var me = Process.GetCurrentProcess();
            using var p = Process.GetProcessById(pid);
            return !p.HasExited && p.ProcessName == me.ProcessName;
        }
        catch { return false; }
    }
}
