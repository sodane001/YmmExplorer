using System.Globalization;
using System.Windows.Input;

namespace YmmExplorer;

/// <summary>編集進度タブのうち、編集セッション(編集1回ごとの記録)の部分</summary>
public sealed partial class ProgressBoardVm
{
    int view;                       // 0 = 工程 / 1 = 編集セッション
    bool isFormOpen;
    ProgressSession? editing;       // 直しているセッション(新しく足す時は null)
    string formDate = "", formStart = "", formWork = "", formFrom = "", formTo = "", formVideo = "", formMemo = "", formError = "";

    public ICommand StartCommand { get; private set; } = null!;
    public ICommand StopCommand { get; private set; } = null!;
    public ICommand OpenSessionFormCommand { get; private set; } = null!;
    public ICommand EditSessionCommand { get; private set; } = null!;
    public ICommand RemoveSessionCommand { get; private set; } = null!;
    public ICommand SaveSessionCommand { get; private set; } = null!;
    public ICommand CancelSessionCommand { get; private set; } = null!;

    void InitSessions()
    {
        StartCommand = new RelayCommand(_ => StartSession(), _ => selected?.CanStart == true);
        StopCommand = new RelayCommand(_ => StopSession(), _ => selected?.IsRunning == true);
        OpenSessionFormCommand = new RelayCommand(_ => OpenForm(null), _ => selected != null);
        EditSessionCommand = new RelayCommand(p => { if (p is ProgressSession s) OpenForm(s); });
        RemoveSessionCommand = new RelayCommand(p => { if (p is ProgressSession s) RemoveSession(s); });
        SaveSessionCommand = new RelayCommand(_ => SaveSession(), _ => selected != null && isFormOpen);
        CancelSessionCommand = new RelayCommand(_ => IsFormOpen = false);
    }

    /// <summary>下の欄に出すもの(0 = 工程 / 1 = 編集セッション)</summary>
    public int View
    {
        get => view;
        set
        {
            if (!Set(ref view, value)) return;
            Raise(nameof(ShowSteps));
            Raise(nameof(ShowSessions));
        }
    }
    public bool ShowSteps => view == 0;
    public bool ShowSessions => view == 1;

    // ---------- 計測 ----------
    void StartSession()
    {
        if (selected is not { } p) return;
        ClearMessage();
        // 計測できるのは1本だけ。ほかの動画を計測していたら、そこまでを記録してから始める
        var before = store.Projects.FirstOrDefault(x => x.IsRunning);
        if (before != null && before != p)
        {
            var s = store.StopSession(before);
            Show($"「{before.DisplayName}」の編集は、ここまで({s?.WorkText})で記録しました");
        }
        store.StartSession(p);
        CommandManager.InvalidateRequerySuggested();
    }

    void StopSession()
    {
        if (selected is not { } p || store.StopSession(p) is not { } s) return;
        View = 1;
        OpenForm(s);
        Show($"編集セッションを記録しました({s.WorkText}、{s.GainText})。直す所があれば、下で直せます", () => DropSession(p, s), "記録しない");
    }

    void DropSession(ProgressProject p, ProgressSession s)
    {
        p.RemoveSession(p.Sessions.FirstOrDefault(x => x.Id == s.Id) ?? s);
        if (editing?.Id == s.Id) IsFormOpen = false;
    }

    // ---------- 入力欄 ----------
    public bool IsFormOpen
    {
        get => isFormOpen;
        set
        {
            if (!value) editing = null;
            Set(ref isFormOpen, value);
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string FormTitle => editing == null ? "セッションを追加" : "セッションを直す";
    public string FormSaveText => editing == null ? "追加する" : "保存する";

    public string FormDate { get => formDate; set { if (Set(ref formDate, value ?? "")) { FormError = ""; Raise(nameof(FormDateNote)); } } }
    public string FormStart { get => formStart; set { if (Set(ref formStart, value ?? "")) { FormError = ""; Raise(nameof(FormStartNote)); } } }
    public string FormWork { get => formWork; set { if (Set(ref formWork, value ?? "")) { FormError = ""; Raise(nameof(FormWorkNote)); } } }
    public string FormFrom { get => formFrom; set { if (Set(ref formFrom, value ?? "")) { FormError = ""; Raise(nameof(FormProgressNote)); } } }
    public string FormTo { get => formTo; set { if (Set(ref formTo, value ?? "")) { FormError = ""; Raise(nameof(FormProgressNote)); } } }
    public string FormVideo { get => formVideo; set { if (Set(ref formVideo, value ?? "")) { FormError = ""; Raise(nameof(FormVideoNote)); } } }
    public string FormMemo { get => formMemo; set => Set(ref formMemo, value ?? ""); }
    public string FormError { get => formError; private set { if (Set(ref formError, value)) Raise(nameof(HasFormError)); } }
    public bool HasFormError => formError.Length > 0;

    // 読み取った内容を、入力欄の下にその場で出す
    const string Bad = "読み取れません";
    public string FormDateNote => ProgressTime.ParsePastDate(formDate, DateTime.Today) is { } d ? d.ToString("yyyy年M月d日(ddd)", CultureInfo.GetCultureInfo("ja-JP")) : Bad;
    public string FormStartNote => formStart.Trim().Length == 0 ? "書かなくてもかまいません" : ProgressTime.ParseClock(formStart) is { } t ? $"{t.Hours}時{t.Minutes:00}分から" : Bad;
    public string FormWorkNote => formWork.Trim().Length == 0 ? "1時間30分 ・ 90分 ・ 1:30" : ProgressTime.ParseWork(formWork) is { } m ? "= " + ProgressTime.WorkText(m) : Bad;
    public string FormVideoNote => formVideo.Trim().Length == 0 ? "1:20 ・ 90秒 ・ 2分" : ProgressTime.ParseVideo(formVideo) is { } s ? "= " + ProgressTime.VideoText(s) : Bad;
    public string FormProgressNote => ProgressTime.ParsePercent(formFrom) is { } a && ProgressTime.ParsePercent(formTo) is { } b ? (b >= a ? $"+{b - a}% 進んだ" : $"{a - b}% もどった") : "0〜100 の数字";

    void OpenForm(ProgressSession? s)
    {
        if (selected is not { } p) return;
        View = 1;
        editing = s;
        FormDate = (s?.Date ?? DateTime.Today).ToString("yyyy/M/d", CultureInfo.InvariantCulture);
        FormStart = s?.Start ?? "";
        FormWork = s?.WorkText ?? "";
        // 新しく足す時: 前のセッションの終わりから、今の進度まで
        FormFrom = (s?.From ?? Math.Min(p.Sessions.FirstOrDefault()?.To ?? 0, p.Percent)).ToString(CultureInfo.InvariantCulture);
        FormTo = (s?.To ?? p.Percent).ToString(CultureInfo.InvariantCulture);
        FormVideo = s is { HasVideo: true } ? ProgressTime.VideoText(s.VideoSeconds) : "";
        FormMemo = s?.Memo ?? "";
        FormError = "";
        IsFormOpen = true;
        Raise(nameof(FormTitle));
        Raise(nameof(FormSaveText));
    }

    void SaveSession()
    {
        if (selected is not { } p) return;
        var date = ProgressTime.ParsePastDate(formDate, DateTime.Today);
        var clock = ProgressTime.ParseClock(formStart);
        var work = ProgressTime.ParseWork(formWork);
        int? from = ProgressTime.ParsePercent(formFrom), to = ProgressTime.ParsePercent(formTo), video = ProgressTime.ParseVideo(formVideo);
        FormError = date == null ? "日にちを確かめてください(例: 12/17 ・ 昨日)。今日より後の日は入れられません"
            : clock == null && formStart.Trim().Length > 0 ? "始めた時刻を確かめてください(例: 21:00)"
            : work == null ? "作業した時間を入れてください(例: 1時間30分 ・ 90分)"
            : from == null || to == null ? "進捗は、0〜100 の数字で入れてください"
            : video == null ? "進んだ時間を確かめてください(例: 1:20 ・ 90秒)"
            : "";
        if (HasFormError) return;
        var s = new ProgressSession(new ProgressSessionData
        {
            Id = editing?.Id ?? "",
            Date = date!.Value.ToString(ProgressProject.DateFormat, CultureInfo.InvariantCulture),
            Start = clock is { } c ? $"{c.Hours:00}:{c.Minutes:00}" : "",
            Minutes = work!.Value,
            From = from!.Value,
            To = to!.Value,
            VideoSeconds = video!.Value,
            Memo = formMemo.Trim(),
        });
        p.PutSession(s);
        IsFormOpen = false;
        ClearMessage();
    }

    void RemoveSession(ProgressSession s)
    {
        if (selected is not { } p) return;
        if (editing?.Id == s.Id) IsFormOpen = false;
        p.RemoveSession(s);
        Show($"{s.DateText} のセッションを削除しました", () => p.PutSession(s));
    }
}
