using System.Collections.ObjectModel;
using System.Windows.Input;

namespace YmmExplorer;

/// <summary>動画の種類ごとの、はじめの工程</summary>
public sealed record ProgressTemplate(string Name, (string Name, int Weight)[] Steps)
{
    public string StepsText => Steps.Length == 0 ? "工程は自分で追加します" : string.Join(" → ", Steps.Select(s => s.Name));

    public static readonly ProgressTemplate[] All =
    {
        new("ゆっくり解説", new[] { ("ネタ決め・下調べ", 1), ("台本", 3), ("ボイス・字幕", 2), ("素材集め", 1), ("立ち絵・画面づくり", 2), ("演出・エフェクト", 2), ("BGM・効果音", 1), ("最終チェック", 1), ("サムネイル", 1), ("書き出し・投稿", 1) }),
        new("ゆっくり実況", new[] { ("録画", 2), ("カット", 2), ("台本・セリフ", 3), ("ボイス・字幕", 2), ("演出・ツッコミ", 2), ("BGM・効果音", 1), ("最終チェック", 1), ("サムネイル", 1), ("書き出し・投稿", 1) }),
        new("文字PV・MV", new[] { ("曲決め・歌詞", 1), ("構成・絵コンテ", 2), ("文字のタイミング合わせ", 3), ("文字の動き", 3), ("背景・図形", 2), ("仕上げ・エフェクト", 2), ("書き出し・投稿", 1) }),
        new("ショート動画", new[] { ("ネタ決め", 1), ("台本", 2), ("編集", 3), ("字幕", 1), ("書き出し・投稿", 1) }),
        new("白紙", Array.Empty<(string, int)>()),
    };
}

/// <summary>編集進度タブの中身(選んでいる動画・絞り込みは、ウィンドウごと)</summary>
public sealed partial class ProgressBoardVm : NotifyBase, IDisposable
{
    readonly ProgressStore store;
    readonly Func<string> ymmProjectName;
    ProgressProject? selected;
    int filter;                 // 0 = 進行中 / 1 = 完了 / 2 = すべて
    string message = "", newName = "", newStepName = "", currentYmm = "";
    bool isAdding;
    Action? undo;

    public ProgressBoardVm() : this(ProgressStore.Instance, Ymm.ProjectName) { }

    public ProgressBoardVm(ProgressStore store, Func<string> ymmProjectName)
    {
        this.store = store;
        this.ymmProjectName = ymmProjectName;
        OpenAddCommand = new RelayCommand(_ => OpenAdd());
        CancelAddCommand = new RelayCommand(_ => IsAdding = false);
        CreateCommand = new RelayCommand(p => Create((p as ProgressTemplate) ?? SelectedTemplate));
        DeleteProjectCommand = new RelayCommand(_ => DeleteProject(), _ => selected != null);
        DuplicateCommand = new RelayCommand(_ => Duplicate(), _ => selected != null);
        AddStepCommand = new RelayCommand(_ => AddStep(), _ => selected != null);
        RemoveStepCommand = new RelayCommand(p => { if (p is ProgressStep s) RemoveStep(s); });
        StepUpCommand = new RelayCommand(p => { if (p is ProgressStep s) selected?.MoveStep(s, -1); });
        StepDownCommand = new RelayCommand(p => { if (p is ProgressStep s) selected?.MoveStep(s, 1); });
        WeightCommand = new RelayCommand(p => { if (p is ProgressStep s) s.Weight = s.Weight % ProgressStep.MaxWeight + 1; });
        DueShiftCommand = new RelayCommand(p =>
        {
            if (selected != null && int.TryParse(p?.ToString(), out var n)) selected.Due = (selected.Due ?? DateTime.Today).AddDays(n);
        });
        DueClearCommand = new RelayCommand(_ => { if (selected != null) selected.Due = null; });
        LinkCommand = new RelayCommand(_ => Link());
        UnlinkCommand = new RelayCommand(_ => { if (selected != null) selected.YmmProject = ""; Raise(nameof(CanLinkCurrent)); });
        UndoCommand = new RelayCommand(_ => { var u = undo; ClearMessage(); u?.Invoke(); });
        InitSessions();
        store.ListChanged += OnListChanged;
        store.ContentChanged += RaiseOverview;
        store.Saved += OnSaved;
        BuildList();
        Selected = List.FirstOrDefault(p => p.Running != null) ?? List.FirstOrDefault();
        if (store.TakeRecoveredText() is { Length: > 0 } note) Show(note);
    }

    public void Dispose()
    {
        store.Flush();
        store.ListChanged -= OnListChanged;
        store.ContentChanged -= RaiseOverview;
        store.Saved -= OnSaved;
    }

    // ---------- 動画の一覧 ----------
    public ObservableCollection<ProgressProject> List { get; } = new();

    public ICommand OpenAddCommand { get; }
    public ICommand CancelAddCommand { get; }
    public ICommand CreateCommand { get; }
    public ICommand DeleteProjectCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand AddStepCommand { get; }
    public ICommand RemoveStepCommand { get; }
    public ICommand StepUpCommand { get; }
    public ICommand StepDownCommand { get; }
    public ICommand WeightCommand { get; }
    public ICommand DueShiftCommand { get; }
    public ICommand DueClearCommand { get; }
    public ICommand LinkCommand { get; }
    public ICommand UnlinkCommand { get; }
    public ICommand UndoCommand { get; }

    public ProgressProject? Selected
    {
        get => selected;
        set
        {
            if (!Set(ref selected, value)) return;
            if (value != null) IsAdding = false;     // 一覧から選んだら、追加の画面は閉じる
            NewStepName = "";
            IsFormOpen = false;
            RaiseView();
        }
    }

    /// <summary>絞り込み(0 = 進行中 / 1 = 完了 / 2 = すべて)</summary>
    public int Filter
    {
        get => filter;
        set
        {
            if (!Set(ref filter, value)) return;
            var keep = selected;
            BuildList();
            Selected = keep != null && List.Contains(keep) ? keep : List.FirstOrDefault();
        }
    }

    bool InFilter(ProgressProject p) => filter switch { 0 => !p.IsDone, 1 => p.IsDone, _ => true };

    // 並び: 終わっていないもの → しめきりが近い順 → 新しく作った順
    void BuildList()
    {
        var want = store.Projects.Select((p, i) => (p, i)).Where(x => InFilter(x.p))
            .OrderBy(x => x.p.IsDone).ThenBy(x => x.p.Due ?? DateTime.MaxValue).ThenByDescending(x => x.p.Created).ThenByDescending(x => x.i)
            .Select(x => x.p).ToList();
        if (!want.SequenceEqual(List))
        {
            var keep = selected;
            List.Clear();
            foreach (var p in want) List.Add(p);
            // 一覧を作り直すと ListBox が選択を外すので、戻す
            if (keep != null && List.Contains(keep)) { selected = keep; Raise(nameof(Selected)); RaiseView(); }
        }
        RaiseOverview();
    }

    void OnListChanged()
    {
        BuildList();
        if (selected == null || !List.Contains(selected)) Selected = List.FirstOrDefault();
    }

    void RaiseOverview()
    {
        Raise(nameof(WorkingLabel));
        Raise(nameof(DoneLabel));
        Raise(nameof(AllLabel));
        Raise(nameof(OverviewText));
        Raise(nameof(IsListEmpty));
        Raise(nameof(EmptyListText));
    }

    void RaiseView()
    {
        Raise(nameof(HasSelected));
        Raise(nameof(ShowEmpty));
        Raise(nameof(CanLinkCurrent));
    }

    public string WorkingLabel => $"進行中 {store.Projects.Count(p => !p.IsDone)}";
    public string DoneLabel => $"完了 {store.Projects.Count(p => p.IsDone)}";
    public string AllLabel => $"すべて {store.Projects.Count}";
    public bool IsListEmpty => List.Count == 0;
    public string EmptyListText => store.Projects.Count == 0 ? "まだ動画がありません" : filter == 1 ? "完了した動画はまだありません" : "進行中の動画はありません";

    /// <summary>急ぐものの数(無ければ空)</summary>
    public string OverviewText
    {
        get
        {
            int over = store.Projects.Count(p => p.IsOverdue), soon = store.Projects.Count(p => p.IsDueSoon);
            var t = new List<string>();
            if (over > 0) t.Add($"予定日を過ぎた動画 {over}本");
            if (soon > 0) t.Add($"3日以内の動画 {soon}本");
            return string.Join(" / ", t);
        }
    }

    public bool HasSelected => selected != null && !isAdding;
    public bool ShowEmpty => selected == null && !isAdding;

    /// <summary>タブを開いた時: 日付・開いている YMM4 プロジェクトに合わせて出し直す</summary>
    public void Refresh()
    {
        var before = currentYmm;
        CurrentYmm = ymmProjectName();
        foreach (var p in store.Projects) p.RaiseSummary();
        BuildList();
        // 別の YMM4 プロジェクトを開いた時だけ、ひもづけた動画へ移る(自分で選んだ動画は、勝手に変えない)
        if (currentYmm.Length > 0 && currentYmm != before && store.Projects.FirstOrDefault(p => SameProject(p.YmmProject)) is { } mine)
        {
            if (!InFilter(mine)) { filter = 2; Raise(nameof(Filter)); BuildList(); }
            Selected = mine;
        }
    }

    bool SameProject(string name) => name.Length > 0 && string.Equals(name, currentYmm, StringComparison.OrdinalIgnoreCase);

    // ---------- 動画の追加・削除 ----------
    public IReadOnlyList<ProgressTemplate> Templates => ProgressTemplate.All;

    ProgressTemplate selectedTemplate = ProgressTemplate.All[0];
    public ProgressTemplate SelectedTemplate
    {
        get => selectedTemplate;
        set { if (value != null) Set(ref selectedTemplate, value); }
    }

    public bool IsAdding
    {
        get => isAdding;
        set { if (Set(ref isAdding, value)) RaiseView(); }
    }

    public string NewName
    {
        get => newName;
        set => Set(ref newName, value ?? "");
    }

    string newDue = "";
    public string NewDue
    {
        get => newDue;
        set => Set(ref newDue, value ?? "");
    }

    string CurrentYmm
    {
        get => currentYmm;
        set
        {
            currentYmm = value ?? "";
            Raise(nameof(HasCurrentYmm));
            Raise(nameof(LinkNewText));
            Raise(nameof(CanLinkCurrent));
        }
    }

    public bool HasCurrentYmm => currentYmm.Length > 0;
    public string LinkNewText => $"今の YMM4 プロジェクト「{currentYmm}」とひもづける";
    public bool CanLinkCurrent => HasCurrentYmm && selected != null && !SameProject(selected.YmmProject);

    bool linkNew = true;
    public bool LinkNew
    {
        get => linkNew;
        set => Set(ref linkNew, value);
    }

    void OpenAdd()
    {
        CurrentYmm = ymmProjectName();
        // 開いているプロジェクトがまだ登録されていなければ、その名前を初めから入れておく
        bool known = store.Projects.Any(p => SameProject(p.YmmProject));
        NewName = HasCurrentYmm && !known ? currentYmm : "";
        LinkNew = HasCurrentYmm && !known;
        NewDue = "";
        IsAdding = true;
    }

    void Create(ProgressTemplate t)
    {
        DateTime? due = null;
        if (!string.IsNullOrWhiteSpace(newDue))
        {
            due = ProgressProject.ParseDate(newDue, DateTime.Today);
            if (due == null) { Show("公開予定日が読み取れません。「12/25」「3日後」のように入力してください"); return; }
        }
        var p = new ProgressProject(new ProgressProjectData
        {
            Name = string.IsNullOrWhiteSpace(newName) ? $"動画 {DateTime.Today:M月d日}" : newName.Trim(),
            YmmProject = linkNew && HasCurrentYmm ? currentYmm : "",
            Steps = t.Steps.Select(s => new ProgressStepData { Name = s.Name, Weight = s.Weight }).ToList(),
        }) { Due = due };
        ClearMessage();
        AddAndSelect(p);
    }

    void AddAndSelect(ProgressProject p)
    {
        if (!InFilter(p)) { filter = p.IsDone ? 2 : 0; Raise(nameof(Filter)); }
        store.Add(p);
        Selected = p;
        IsAdding = false;
    }

    /// <summary>同じ工程で、新しい動画を作る(進度は 0% から)</summary>
    void Duplicate()
    {
        if (selected is not { } src) return;
        var p = new ProgressProject(new ProgressProjectData
        {
            Name = src.DisplayName + " のコピー",
            Steps = src.Steps.Select(s => new ProgressStepData { Name = s.Name, Weight = s.Weight }).ToList(),
        });
        AddAndSelect(p);
        Show("同じ工程で、新しい動画を作りました(進度は 0% からです)");
    }

    void DeleteProject()
    {
        if (selected is not { } p) return;
        int at = store.Remove(p);
        if (at < 0) return;
        Show($"「{p.DisplayName}」を削除しました", () =>
        {
            store.Add(p, at);
            if (!InFilter(p)) Filter = 2;
            Selected = p;
        });
    }

    // ---------- 工程 ----------
    public string NewStepName
    {
        get => newStepName;
        set => Set(ref newStepName, value ?? "");
    }

    void AddStep()
    {
        if (selected == null) return;
        var name = newStepName.Trim();
        selected.AddStep(new ProgressStep(name.Length > 0 ? name : $"工程 {selected.Steps.Count + 1}"));
        NewStepName = "";
    }

    void RemoveStep(ProgressStep s)
    {
        if (selected is not { } p) return;
        int at = p.Steps.IndexOf(s);
        if (at < 0) return;
        p.RemoveStep(s);
        Show($"工程「{s.Name}」を削除しました", () => p.AddStep(s, at));
    }

    void Link()
    {
        CurrentYmm = ymmProjectName();
        if (selected == null) return;
        if (!HasCurrentYmm) { Show("YMM4 のプロジェクトがまだ保存されていないので、ひもづけられません"); return; }
        selected.YmmProject = currentYmm;
        Raise(nameof(CanLinkCurrent));
    }

    // ---------- 知らせ ----------
    public string Message => message;
    public bool HasMessage => message.Length > 0;
    public bool CanUndo => undo != null;
    public string UndoText { get; private set; } = "元に戻す";

    void Show(string text, Action? undoAction = null, string undoText = "元に戻す")
    {
        UndoText = undoText;
        message = text;
        undo = undoAction;
        Raise(nameof(Message));
        Raise(nameof(HasMessage));
        Raise(nameof(CanUndo));
        Raise(nameof(UndoText));
    }

    public void ClearMessage() => Show("");

    void OnSaved(bool ok)
    {
        if (!ok) Show("進度を保存できませんでした。少し待ってから、もう一度変更してください");
    }
}
