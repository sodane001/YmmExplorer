using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace YmmExplorer;

/// <summary>編集進度タブの画面</summary>
public partial class ProgressBoardView : UserControl
{
    const double SideWidth = 278;

    public static readonly DependencyProperty IsNarrowProperty = DependencyProperty.Register(
        nameof(IsNarrow), typeof(bool), typeof(ProgressBoardView), new PropertyMetadata(false));

    /// <summary>幅がせまい(工程を2段にする)</summary>
    public bool IsNarrow
    {
        get => (bool)GetValue(IsNarrowProperty);
        set => SetValue(IsNarrowProperty, value);
    }

    public ProgressBoardView() => InitializeComponent();

    ProgressBoardVm? Vm => DataContext as ProgressBoardVm;

    void Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) ListColumn.Width = new GridLength(ActualWidth < 760 ? 190 : 216);
    }

    /// <summary>幅が足りない時は、右の列(予定日・メモなど)を工程の下へ回す</summary>
    void Main_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        bool side = Main.ActualWidth >= 820;
        SideColumn.Width = new GridLength(side ? SideWidth : 0);
        Grid.SetColumn(SidePanel, side ? 1 : 0);
        Grid.SetRow(SidePanel, side ? 0 : 1);
        SidePanel.Margin = side ? new Thickness(6, 0, 0, 0) : new Thickness(0, 6, 0, 0);
        IsNarrow = Main.ActualWidth - (side ? SideWidth : 0) < 600;
    }

    /// <summary>入力欄で Enter: その場で決定する</summary>
    void Box_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box) return;
        box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        box.SelectAll();
        e.Handled = true;
    }

    void NewStep_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Vm?.AddStepCommand.Execute(null);
        e.Handled = true;
    }

    void NewName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Vm?.CreateCommand.Execute(null);
        else if (e.Key == Key.Escape) Vm?.CancelAddCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    void Session_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Vm?.SaveSessionCommand.Execute(null);
        else if (e.Key == Key.Escape) Vm?.CancelSessionCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    void AddPanel_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
            Dispatcher.BeginInvoke(new Action(() => { NewNameBox.Focus(); NewNameBox.SelectAll(); }), DispatcherPriority.Input);
    }

    void CloseMessage_Click(object sender, RoutedEventArgs e) => Vm?.ClearMessage();

    /// <summary>数字の欄を押したら、全部選ぶ(そのまま打てば置き換わる。前の数字の後ろに足されて 420 などになるのを防ぐ)</summary>
    void PercentBox_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBox box || box.IsKeyboardFocusWithin) return;
        box.Focus();
        e.Handled = true;     // 続きの処理でカーソルが置かれ、選択が外れるのを止める
    }

    void PercentBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => (sender as TextBox)?.SelectAll();

    void Calendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        // 日付を押した時だけ閉じる(動画を切り替えて日付が変わった時などは、何もしない)
        if (!CalendarPopup.IsOpen || e.AddedItems.Count == 0 || !CalendarPopup.IsMouseOver) return;
        CalendarButton.IsChecked = false;
        Mouse.Capture(null);     // カレンダーがマウスを捕まえたままになり、次の1クリックが効かなくなるのを防ぐ
    }
}
