using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;

namespace YmmExplorer;

// ---------- 保存の形(progress.json) ----------
public sealed class ProgressData
{
    public List<ProgressProjectData> Projects { get; set; } = new();
}

public sealed class ProgressProjectData
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>作った日(yyyy-MM-dd)</summary>
    public string Created { get; set; } = "";
    /// <summary>公開予定日・しめきり(yyyy-MM-dd)。無ければ空</summary>
    public string Due { get; set; } = "";
    public string Memo { get; set; } = "";
    /// <summary>ひもづけた YMM4 プロジェクトの名前(拡張子なし)</summary>
    public string YmmProject { get; set; } = "";
    public List<ProgressStepData> Steps { get; set; } = new();
    /// <summary>日ごとの全体の進度(yyyy-MM-dd → %)。その日の最後の値</summary>
    public Dictionary<string, int> History { get; set; } = new();
    /// <summary>編集セッション(編集1回ごとの記録)</summary>
    public List<ProgressSessionData> Sessions { get; set; } = new();
    /// <summary>いま計測しているセッション。無ければ null</summary>
    public ProgressRunningData? Running { get; set; }
}

public sealed class ProgressStepData
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Percent { get; set; }
    /// <summary>比重(1〜5)。全体の進度を計算する時の重さ</summary>
    public int Weight { get; set; } = 1;
}

public enum ProgressState { NotStarted, Working, Done }

/// <summary>工程1つ(台本・編集・サムネイルなど)</summary>
public sealed class ProgressStep : NotifyBase
{
    public const int MaxWeight = 5;

    string name;
    int percent, weight;
    int beforeDone;     // 「完了」を外した時に戻す値

    internal Action? Edited;

    public string Id { get; }

    public ProgressStep(ProgressStepData d)
    {
        Id = string.IsNullOrEmpty(d.Id) ? Guid.NewGuid().ToString("N") : d.Id;
        name = d.Name ?? "";
        percent = Math.Clamp(d.Percent, 0, 100);
        weight = Math.Clamp(d.Weight, 1, MaxWeight);
    }

    public ProgressStep(string name, int weight = 1) : this(new ProgressStepData { Name = name, Weight = weight }) { }

    public ProgressStepData ToData() => new() { Id = Id, Name = name, Percent = percent, Weight = weight };

    public string Name
    {
        get => name;
        set { if (Set(ref name, value ?? "")) Edited?.Invoke(); }
    }

    public int Percent
    {
        get => percent;
        set
        {
            value = Math.Clamp(value, 0, 100);
            int old = percent;
            if (!Set(ref percent, value)) return;
            if (value == 100) beforeDone = old;
            Raise(nameof(SliderValue));
            Raise(nameof(PercentText));
            Raise(nameof(State));
            Raise(nameof(StateText));
            Raise(nameof(IsDone));
            Edited?.Invoke();
        }
    }

    /// <summary>スライダー用</summary>
    public double SliderValue
    {
        get => percent;
        set => Percent = (int)Math.Round(value);
    }

    /// <summary>数字の入力欄用(「50」「50%」「５０」を受け付ける。読めない時は、元の値に戻す)</summary>
    public string PercentText
    {
        get => percent.ToString(CultureInfo.InvariantCulture);
        set
        {
            var t = (value ?? "").Normalize(System.Text.NormalizationForm.FormKC).Trim().TrimEnd('%').Trim();
            if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v))
                Percent = (int)Math.Round(Math.Clamp(v, 0, 100));
            Raise();
        }
    }

    public int Weight
    {
        get => weight;
        set
        {
            if (!Set(ref weight, Math.Clamp(value, 1, MaxWeight))) return;
            Raise(nameof(WeightText));
            Edited?.Invoke();
        }
    }

    public string WeightText => "比重 " + weight;

    public ProgressState State => percent >= 100 ? ProgressState.Done : percent > 0 ? ProgressState.Working : ProgressState.NotStarted;

    public string StateText => State switch { ProgressState.Done => "完了", ProgressState.Working => "作業中", _ => "未着手" };

    public bool IsDone
    {
        get => percent >= 100;
        set => Percent = value ? 100 : beforeDone;
    }
}

/// <summary>動画1本分の進度</summary>
public sealed class ProgressProject : NotifyBase
{
    internal const string DateFormat = "yyyy-MM-dd";

    string name, memo, ymmProject;
    DateTime? due;

    /// <summary>中身が変わった(保存が必要)</summary>
    internal Action? Edited;

    public string Id { get; }
    public DateTime Created { get; }
    public ObservableCollection<ProgressStep> Steps { get; } = new();
    public Dictionary<string, int> History { get; }

    public ProgressProject(ProgressProjectData d)
    {
        Id = string.IsNullOrEmpty(d.Id) ? Guid.NewGuid().ToString("N") : d.Id;
        name = d.Name ?? "";
        memo = d.Memo ?? "";
        ymmProject = d.YmmProject ?? "";
        Created = ParseSaved(d.Created) ?? DateTime.Today;
        due = ParseSaved(d.Due);
        History = new Dictionary<string, int>(d.History ?? new());
        foreach (var s in d.Steps ?? new()) Attach(new ProgressStep(s));
        foreach (var s in (d.Sessions ?? new()).Select(x => new ProgressSession(x)).OrderByDescending(x => x.SortKey)) Sessions.Add(s);
        Running = d.Running;
    }

    public ProgressProjectData ToData() => new()
    {
        Id = Id,
        Name = name,
        Memo = memo,
        YmmProject = ymmProject,
        Created = Created.ToString(DateFormat, CultureInfo.InvariantCulture),
        Due = due?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "",
        Steps = Steps.Select(s => s.ToData()).ToList(),
        History = new Dictionary<string, int>(History),
        Sessions = Sessions.Select(s => s.ToData()).ToList(),
        Running = Running,
    };

    // ---- 編集セッション
    /// <summary>新しい順</summary>
    public ObservableCollection<ProgressSession> Sessions { get; } = new();

    /// <summary>セッションを足す。同じ ID のものがあれば、置きかえる</summary>
    public void PutSession(ProgressSession s)
    {
        for (int i = Sessions.Count - 1; i >= 0; i--) if (Sessions[i].Id == s.Id) Sessions.RemoveAt(i);
        int at = 0;
        while (at < Sessions.Count && Sessions[at].SortKey > s.SortKey) at++;
        Sessions.Insert(at, s);
        OnSessionsEdited();
    }

    public void RemoveSession(ProgressSession s) { if (Sessions.Remove(s)) OnSessionsEdited(); }

    void OnSessionsEdited()
    {
        RaiseSessions();
        Raise(nameof(RecentDays));
        Edited?.Invoke();
    }

    internal ProgressRunningData? Running { get; private set; }

    internal void SetRunning(ProgressRunningData? r)
    {
        Running = r;
        RaiseRunning();
        Edited?.Invoke();
    }

    /// <summary>この YMM4 で計測中</summary>
    public bool IsRunning => Running?.Pid == Environment.ProcessId;
    /// <summary>同時に開いている別の YMM4 で計測中</summary>
    public bool IsRunningElsewhere => Running != null && !IsRunning;
    public bool CanStart => Running == null;

    /// <summary>計測中の時間(0:42:10)</summary>
    public string RunningText
    {
        get
        {
            if (ProgressTime.ParseStamp(Running?.Start) is not { } s) return "";
            var t = DateTime.Now - s;
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
        }
    }
    public string RunningNote => Running == null || ProgressTime.ParseStamp(Running.Start) is not { } s ? "" : $"{s:H:mm} から  {Running.From}% → {Percent}%";

    internal void RaiseRunning()
    {
        foreach (var n in new[] { nameof(IsRunning), nameof(IsRunningElsewhere), nameof(CanStart), nameof(RunningText), nameof(RunningNote), nameof(ListStateText) }) Raise(n);
    }

    /// <summary>左の一覧に出す状態</summary>
    public string ListStateText => Running != null ? "● 編集中" : StateText;

    // ---- セッションのまとめ
    int TotalMinutes => Sessions.Sum(s => s.Minutes);
    public bool HasSessions => Sessions.Count > 0;
    public string SessionLabel => Sessions.Count == 0 ? "編集セッション" : $"編集セッション {Sessions.Count}";
    public string TotalWorkText => HasSessions ? ProgressTime.WorkText(TotalMinutes) : "—";
    public string TotalVideoText => Sessions.Sum(s => s.VideoSeconds) is > 0 and var v ? ProgressTime.VideoText(v) : "—";

    /// <summary>作業1分あたりに進んだ %。記録が足りない時(合計10分まで)は、当てにならないので 0</summary>
    double PercentPerMinute => TotalMinutes >= 10 ? Sessions.Sum(s => Math.Max(0, s.To - s.From)) / (double)TotalMinutes : 0;
    public string SpeedText => PercentPerMinute > 0 ? $"約 {PercentPerMinute * 60:0.#}%" : "—";

    /// <summary>これまでの速さで続けた時の、残りの作業時間</summary>
    public string RemainText
    {
        get
        {
            if (IsDone) return "完了";
            if (PercentPerMinute <= 0) return "—";
            double m = (100 - Percent) / PercentPerMinute;
            if (m > ProgressTime.MaxMinutes) return "99時間以上";
            return "約 " + ProgressTime.WorkText(m < 60 ? Math.Max(5, (int)Math.Round(m / 5) * 5) : (int)Math.Round(m / 10) * 10);
        }
    }

    void RaiseSessions()
    {
        foreach (var n in new[] { nameof(HasSessions), nameof(SessionLabel), nameof(TotalWorkText), nameof(TotalVideoText), nameof(SpeedText), nameof(RemainText) }) Raise(n);
    }

    static DateTime? ParseSaved(string? s)
        => DateTime.TryParseExact(s, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // ---- 工程
    void Attach(ProgressStep s, int index = -1)
    {
        s.Edited = OnStepEdited;
        if (index < 0 || index > Steps.Count) Steps.Add(s); else Steps.Insert(index, s);
    }

    public void AddStep(ProgressStep s, int index = -1) { Attach(s, index); OnStepEdited(); }

    public void RemoveStep(ProgressStep s)
    {
        if (!Steps.Remove(s)) return;
        s.Edited = null;
        OnStepEdited();
    }

    public void MoveStep(ProgressStep s, int delta)
    {
        int i = Steps.IndexOf(s), j = i + delta;
        if (i < 0 || j < 0 || j >= Steps.Count) return;
        Steps.Move(i, j);
        OnStepEdited();
    }

    void OnStepEdited()
    {
        RaiseSummary();
        Edited?.Invoke();
    }

    // ---- 入力する内容
    public string Name
    {
        get => name;
        set
        {
            if (!Set(ref name, value ?? "")) return;
            Raise(nameof(DisplayName));
            Edited?.Invoke();
        }
    }

    public string DisplayName => string.IsNullOrWhiteSpace(name) ? "(名前なし)" : name.Trim();

    public string Memo
    {
        get => memo;
        set { if (Set(ref memo, value ?? "")) Edited?.Invoke(); }
    }

    public string YmmProject
    {
        get => ymmProject;
        set
        {
            if (!Set(ref ymmProject, value ?? "")) return;
            Raise(nameof(HasYmmProject));
            Raise(nameof(YmmProjectText));
            Edited?.Invoke();
        }
    }

    public bool HasYmmProject => ymmProject.Length > 0;
    public string YmmProjectText => HasYmmProject ? ymmProject + ".ymmp" : "ひもづけていません";

    public DateTime? Due
    {
        get => due;
        set
        {
            if (!Set(ref due, value?.Date)) return;
            RaiseDue();
            Edited?.Invoke();
        }
    }

    /// <summary>日付の入力欄用。読めない時は、元の値に戻す</summary>
    public string DueInput
    {
        get => due?.ToString("yyyy/M/d", CultureInfo.InvariantCulture) ?? "";
        set
        {
            if (string.IsNullOrWhiteSpace(value)) Due = null;
            else if (ParseDate(value, DateTime.Today) is { } d) Due = d;
            Raise();
        }
    }

    /// <summary>「12/25」「2026/12/25」「12月25日」「今日」「明日」「3日後」「2週間後」を読む</summary>
    public static DateTime? ParseDate(string text, DateTime today)
    {
        var t = text.Normalize(System.Text.NormalizationForm.FormKC).Trim();
        switch (t)
        {
            case "今日": return today;
            case "明日": return today.AddDays(1);
            case "明後日" or "あさって": return today.AddDays(2);
        }
        var after = Regex.Match(t, @"^(\d{1,3})\s*(日|週間?)後$");
        if (after.Success) return today.AddDays(int.Parse(after.Groups[1].Value) * (after.Groups[2].Value == "日" ? 1 : 7));

        var m = Regex.Match(t, @"^(?:(\d{4})\s*[/\-.年]\s*)?(\d{1,2})\s*[/\-.月]\s*(\d{1,2})\s*日?$");
        if (!m.Success) return null;
        int month = int.Parse(m.Groups[2].Value), day = int.Parse(m.Groups[3].Value);
        int year = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : today.Year;
        if (!Make(year, month, day, out var d)) return null;
        // 年を書かない時: 2か月より前になるなら、来年の日付とみなす(12月に「1/10」など)
        if (!m.Groups[1].Success && d < today.AddMonths(-2) && Make(year + 1, month, day, out var next)) d = next;
        return d;

        static bool Make(int y, int mo, int da, out DateTime r)
        {
            r = default;
            if (y is < 1 or > 9998 || mo is < 1 or > 12 || da < 1 || da > DateTime.DaysInMonth(y, mo)) return false;
            r = new DateTime(y, mo, da);
            return true;
        }
    }

    // ---- 計算して出す内容
    /// <summary>全体の進度(比重つきの平均)。すべて終わるまでは 100 にしない</summary>
    public int Percent
    {
        get
        {
            int w = Steps.Sum(s => s.Weight);
            if (w == 0) return 0;
            int sum = Steps.Sum(s => s.Percent * s.Weight);
            if (Steps.All(s => s.IsDone)) return 100;
            return Math.Min(99, sum > 0 ? Math.Max(1, (int)Math.Round((double)sum / w)) : 0);
        }
    }

    public string PercentText => Percent + "%";
    public bool IsDone => Steps.Count > 0 && Steps.All(s => s.IsDone);
    public ProgressState State => IsDone ? ProgressState.Done : Percent > 0 ? ProgressState.Working : ProgressState.NotStarted;
    public string StateText => State switch { ProgressState.Done => "完了", ProgressState.Working => "作業中", _ => "未着手" };
    public string StepCountText => $"{Steps.Count(s => s.IsDone)} / {Steps.Count}";

    /// <summary>次にやる工程: 作業中のもの、無ければ、まだ終わっていない最初の工程</summary>
    public string NextText
    {
        get
        {
            if (Steps.Count == 0) return "工程を追加してください";
            var s = Steps.FirstOrDefault(x => x.State == ProgressState.Working) ?? Steps.FirstOrDefault(x => !x.IsDone);
            return s == null ? "すべて完了しました" : string.IsNullOrWhiteSpace(s.Name) ? "(名前のない工程)" : s.Name.Trim();
        }
    }

    public int? DaysLeft => due is { } d ? (d - DateTime.Today).Days : null;

    /// <summary>しめきりを過ぎた(まだ終わっていない)</summary>
    public bool IsOverdue => !IsDone && DaysLeft < 0;
    /// <summary>しめきりまで3日以内(まだ終わっていない)</summary>
    public bool IsDueSoon => !IsDone && DaysLeft is >= 0 and <= 3;

    public string DueShort => due is not { } d ? "予定日なし"
        : IsDone ? $"{d:M/d} 予定"
        : DaysLeft switch { < 0 => $"{-DaysLeft}日 過ぎています", 0 => "今日まで", 1 => "明日まで", _ => $"あと{DaysLeft}日" };

    public string DueDateText => due is { } d ? d.ToString("yyyy年M月d日(ddd)", CultureInfo.GetCultureInfo("ja-JP")) : "日付を入れると、残りの日数とペースを出します";

    /// <summary>間に合わせるための、1日あたりのペース(今日も数に入れる)</summary>
    public string PaceText
    {
        get
        {
            if (IsDone) return "おつかれさまでした";
            if (DaysLeft is not { } left) return "—";
            if (left < 0) return "予定日を見直してください";
            int perDay = (int)Math.Ceiling((100 - Percent) / (double)(left + 1));
            return $"1日 {perDay}% ずつ";
        }
    }

    void RaiseDue()
    {
        foreach (var n in new[] { nameof(DueInput), nameof(DaysLeft), nameof(IsOverdue), nameof(IsDueSoon), nameof(DueShort), nameof(DueDateText), nameof(PaceText) }) Raise(n);
    }

    /// <summary>計算して出す内容を、すべて出し直す(日付が変わった時も)</summary>
    public void RaiseSummary()
    {
        foreach (var n in new[] { nameof(Percent), nameof(PercentText), nameof(IsDone), nameof(State), nameof(StateText), nameof(StepCountText), nameof(NextText), nameof(ListStateText), nameof(RunningNote), nameof(RemainText) }) Raise(n);
        RaiseDue();
    }

    /// <summary>今日の進度を記録する。変わったら true</summary>
    internal bool RecordToday()
    {
        var key = DateTime.Today.ToString(DateFormat, CultureInfo.InvariantCulture);
        int now = Percent;
        if (History.TryGetValue(key, out var old) && old == now) return false;
        // 一度も進んでいない動画に、0% の記録は残さない
        if (now == 0 && History.Count == 0) return false;
        History[key] = now;
        Raise(nameof(History));
        Raise(nameof(RecentDays));
        return true;
    }

    /// <summary>今日までの14日間の進度(記録の無い日は、前の日と同じ。作る前の日は null)</summary>
    public IReadOnlyList<ProgressDay> RecentDays
    {
        get
        {
            const int days = 14;
            var start = DateTime.Today.AddDays(1 - days);
            int? value = null;
            // 日ごとの進度: セッションの終わりの進度(あとから入れた日も出る)。自動の記録がある日は、そちらを使う
            var known = new SortedDictionary<DateTime, int>();
            foreach (var s in Sessions.Reverse()) known[s.Date] = s.To;
            foreach (var kv in History) if (ParseSaved(kv.Key) is { } d) known[d] = kv.Value;
            foreach (var kv in known) if (kv.Key < start) value = kv.Value;
            var work = Sessions.Where(s => s.Date >= start).GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.Sum(s => s.Minutes));
            int max = work.Count > 0 ? Math.Max(60, work.Values.Max()) : 60;
            var list = new List<ProgressDay>();
            for (int i = 0; i < days; i++)
            {
                var d = start.AddDays(i);
                if (known.TryGetValue(d, out var v)) value = v;
                else if (value == null && d >= Created) value = 0;
                int min = work.GetValueOrDefault(d);
                list.Add(new ProgressDay(d, value, min, 100.0 * min / max));
            }
            return list;
        }
    }
}

public sealed record ProgressDay(DateTime Date, int? Percent, int WorkMinutes, double WorkValue)
{
    public string WorkToolTip => $"{Date:M月d日}  {(WorkMinutes > 0 ? ProgressTime.WorkText(WorkMinutes) : "作業の記録なし")}";
    public double Value => Percent ?? 0;
    public string ToolTipText => Percent is { } v ? $"{Date:M月d日}  {v}%" : $"{Date:M月d日}  記録なし";
}

/// <summary>編集進度の保存先。%AppData%\YmmExplorer\progress.json。全ウィンドウで同じ内容を使う</summary>
public sealed class ProgressStore
{
    static ProgressStore? instance;
    public static ProgressStore Instance => instance ??= new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YmmExplorer", "progress.json"), YmmVideo);

    /// <summary>YMM4 で開いているプロジェクトと、その長さ(いちばん後ろのアイテムの終わりまで)</summary>
    static YmmVideoInfo YmmVideo()
    {
        var name = Ymm.ProjectName();
        try
        {
            if (Ymm.Timeline() is not { } tl) return new(name, null);
            var vi = Ymm.Get(tl, "VideoInfo");
            double fps = Convert.ToDouble(Ymm.Get(vi, "FPS") ?? Ymm.Get(vi, "Fps") ?? 0, CultureInfo.InvariantCulture);
            if (fps <= 0) return new(name, null);
            static long I(object o, string n) => Convert.ToInt64(Ymm.Get(o, n) ?? 0, CultureInfo.InvariantCulture);
            return new(name, ProjectSnapshot.ItemsOf(tl).Select(i => I(i, "Frame") + I(i, "Length")).DefaultIfEmpty(0).Max() / fps);
        }
        catch { return new(name, null); }
    }

    readonly string file;
    readonly DispatcherTimer timer;
    readonly DispatcherTimer clock;
    readonly Func<YmmVideoInfo>? video;
    bool dirty;

    /// <summary>前回、計測したまま YMM4 が閉じられたので、記録したセッションの知らせ。無ければ空</summary>
    string recovered = "";
    public string TakeRecoveredText() { var t = recovered; recovered = ""; return t; }

    public ObservableCollection<ProgressProject> Projects { get; } = new();

    /// <summary>動画が増えた・減った</summary>
    public event Action? ListChanged;
    /// <summary>どれかの中身が変わった</summary>
    public event Action? ContentChanged;
    /// <summary>保存の結果(成功 = true)</summary>
    public event Action<bool>? Saved;

    public ProgressStore(string file, Func<YmmVideoInfo>? video = null)
    {
        this.file = file;
        this.video = video;
        foreach (var d in SafeStore.Load(file, () => new ProgressData(), Opt).Projects ?? new()) Attach(new ProgressProject(d));
        // スライダーを動かしている間に何度も書かないように、手が止まってから保存する
        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        timer.Tick += (_, _) => Flush();
        clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => OnClock();
        if (System.Windows.Application.Current is { } app) app.Exit += (_, _) => { if (Running is { } p) Touch(p, false); Flush(); };
        Recover();
    }

    // ---------- 編集セッションの計測 ----------
    ProgressProject? Running => Projects.FirstOrDefault(p => p.IsRunning);

    YmmVideoInfo Video()
    {
        try { return video?.Invoke() ?? new("", null); } catch { return new("", null); }
    }

    public void StartSession(ProgressProject p)
    {
        if (!p.CanStart) return;
        var v = Video();
        // ほかの動画のプロジェクトを開いている時は、長さを測らない
        bool mine = !p.HasYmmProject || string.Equals(p.YmmProject, v.Project, StringComparison.OrdinalIgnoreCase);
        var now = ProgressTime.Stamp(DateTime.Now);
        p.SetRunning(new ProgressRunningData
        {
            Start = now, LastSeen = now, Pid = Environment.ProcessId, From = p.Percent,
            Steps = p.Steps.ToDictionary(s => s.Id, s => s.Percent),
            YmmProject = v.Project, VideoStart = mine ? v.Seconds : null, VideoLast = mine ? v.Seconds : null,
        });
        clock.Start();
        Flush();
    }

    /// <summary>計測を終えて、セッションとして記録する</summary>
    public ProgressSession? StopSession(ProgressProject p)
    {
        if (!p.IsRunning) return null;
        Touch(p, true);
        var s = Finish(p);
        clock.Stop();
        Flush();
        return s;
    }

    void OnClock()
    {
        if (Running is not { } p) { clock.Stop(); return; }
        p.RaiseRunning();
        if (ProgressTime.ParseStamp(p.Running!.LastSeen) is { } last && (DateTime.Now - last).TotalSeconds < 60) return;
        Touch(p, true);
        OnEdited();
    }

    // ここまで動いていた、という印をつける
    void Touch(ProgressProject p, bool readVideo)
    {
        var r = p.Running!;
        r.LastSeen = ProgressTime.Stamp(DateTime.Now);
        dirty = true;
        if (!readVideo || r.VideoStart == null) return;
        var v = Video();
        if (v.Seconds != null && string.Equals(v.Project, r.YmmProject, StringComparison.OrdinalIgnoreCase)) r.VideoLast = v.Seconds;
    }

    static ProgressSession? Finish(ProgressProject p)
    {
        var r = p.Running!;
        ProgressSession? s = null;
        if (ProgressTime.ParseStamp(r.Start) is { } start)
        {
            var end = ProgressTime.ParseStamp(r.LastSeen) is { } e && e > start ? e : start;
            // どの工程を進めたか
            var moved = p.Steps.Where(x => x.Percent != r.Steps.GetValueOrDefault(x.Id)).Select(x => $"{x.Name} {r.Steps.GetValueOrDefault(x.Id)}→{x.Percent}%");
            s = new ProgressSession(new ProgressSessionData
            {
                Date = start.ToString(ProgressProject.DateFormat, CultureInfo.InvariantCulture),
                Start = start.ToString("HH:mm", CultureInfo.InvariantCulture),
                Minutes = Math.Max(1, (int)Math.Round(Math.Min((end - start).TotalMinutes, ProgressTime.MaxMinutes))),
                From = r.From,
                To = p.Percent,
                VideoSeconds = r.VideoStart is { } a && r.VideoLast is { } b ? (int)Math.Clamp(Math.Round(b - a), 0, 359999) : 0,
                Memo = string.Join("、", moved),
            });
            p.PutSession(s);
        }
        p.SetRunning(null);
        return s;
    }

    // 計測したまま閉じられていたら、最後に動いていた時刻までを記録する
    void Recover()
    {
        foreach (var p in Projects.Where(p => p.Running != null && !ProgressTime.IsOtherYmmAlive(p.Running.Pid)).ToList())
            if (Finish(p) is { } s) recovered = $"前回の「{p.DisplayName}」の編集を、YMM4 を閉じた所まで({s.WorkText})で記録しました";
    }

    static JsonSerializerOptions Opt => new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    void Attach(ProgressProject p, int index = -1)
    {
        p.Edited = OnEdited;
        if (index < 0 || index > Projects.Count) Projects.Add(p); else Projects.Insert(index, p);
    }

    void OnEdited()
    {
        dirty = true;
        timer.Stop();
        timer.Start();
        ContentChanged?.Invoke();
    }

    public void Add(ProgressProject p, int index = -1)
    {
        Attach(p, index);
        if (p.IsRunning) clock.Start();     // 計測中の動画を消して、元に戻した時
        OnEdited();
        ListChanged?.Invoke();
    }

    /// <summary>消して、元の場所を返す(「元に戻す」用)</summary>
    public int Remove(ProgressProject p)
    {
        int i = Projects.IndexOf(p);
        if (i < 0) return -1;
        Projects.RemoveAt(i);
        OnEdited();
        ListChanged?.Invoke();
        return i;
    }

    /// <summary>まだ保存していない変更を、すぐ保存する</summary>
    public void Flush()
    {
        timer.Stop();
        if (!dirty) return;
        foreach (var p in Projects) p.RecordToday();
        bool ok = SafeStore.Save(file, new ProgressData { Projects = Projects.Select(p => p.ToData()).ToList() }, Opt);
        dirty = !ok;
        Saved?.Invoke(ok);
    }
}
