using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Controls;

/// <summary>
/// 填信箱的框（可以用半形逗號分隔好幾個）：打字時從人員清單找出符合的人，選了就把那一段換成他的信箱。
/// 比對規則在 Core 的 <see cref="PersonSuggest"/>。人員清單由用的地方給（<see cref="People"/>），沒給就只是一般的框。
/// </summary>
public partial class PersonEmailBox : UserControl
{
    private IReadOnlyList<PersonInfo> _people = [];
    private bool _composing;
    private Window? _window;

    public PersonEmailBox()
    {
        InitializeComponent();
        // 中文輸入法還在選字時，框裡是還沒確定的字（例如注音符號），不拿來比；選完字才比。
        TextCompositionManager.AddPreviewTextInputStartHandler(Box, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(Box, (_, _) =>
        {
            _composing = false;
            Dispatcher.BeginInvoke(new Action(Refresh));
        });
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is null) return;
            _window.Deactivated += CloseList;
            _window.LocationChanged += CloseList;
        };
        Unloaded += (_, _) =>
        {
            if (_window is null) return;
            _window.Deactivated -= CloseList;
            _window.LocationChanged -= CloseList;
            _window = null;
        };
    }

    /// <summary>可以選的人；設定後立刻照框裡現在的字重新找。</summary>
    public IReadOnlyList<PersonInfo> People
    {
        get => _people;
        set
        {
            _people = value ?? [];
            if (Box.IsKeyboardFocused) Refresh();
        }
    }

    public string Text
    {
        get => Box.Text;
        set => Box.Text = value;
    }

    public void FocusBox() => Box.Focus();

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_composing) Refresh();
    }

    private void OnSelectionChanged(object sender, RoutedEventArgs e)
    {
        // 用滑鼠或方向鍵把游標移到另一段時，清單跟著換；打字造成的移動由 TextChanged 處理
        if (Suggestions.IsOpen && !_composing) Refresh();
    }

    private void Refresh() => Refresh(requireFocus: true);

#if DEBUG
    /// <summary>開發用的截圖：視窗不在前景時拿不到鍵盤焦點，照框裡的字直接跳清單；回傳清單的畫面。</summary>
    internal FrameworkElement? ShowListForScreenshot()
    {
        Box.CaretIndex = Box.Text.Length;
        Refresh(requireFocus: false);
        return Suggestions.IsOpen ? Suggestions.Child as FrameworkElement : null;
    }
#endif

    private void Refresh(bool requireFocus)
    {
        if (_composing || (requireFocus && !Box.IsKeyboardFocused) || _people.Count == 0)
        {
            CloseList();
            return;
        }
        var found = PersonSuggest.Find(_people, Box.Text, Box.CaretIndex);
        // 這一段已經是清單裡唯一那個人的信箱時，不用再跳
        if (found.Count == 0 ||
            (found.Count == 1 && string.Equals(found[0].Email, PersonSuggest.SegmentAt(Box.Text, Box.CaretIndex).Text,
                StringComparison.OrdinalIgnoreCase)))
        {
            CloseList();
            return;
        }
        List.ItemsSource = found;
        List.SelectedIndex = 0;
        if (Suggestions.IsOpen)
        {
            // 框因為換行變高時，清單跟著移到框的下面（Popup 只在位置屬性改變時重新定位）
            Suggestions.VerticalOffset = Suggestions.VerticalOffset == 0 ? 0.01 : 0;
        }
        Suggestions.IsOpen = true;
    }

    private void CloseList(object? sender = null, EventArgs? e = null)
    {
        Suggestions.IsOpen = false;
        List.ItemsSource = null;
    }

    private void Pick(PersonSuggest.Suggestion suggestion)
    {
        var (text, caret) = PersonSuggest.Apply(Box.Text, Box.CaretIndex, suggestion.Email);
        CloseList();
        Box.Text = text;
        Box.CaretIndex = caret;
        CloseList(); // 改了內容會觸發 TextChanged；剛選完、後面是空的一段，不跳清單
        Box.Focus();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.ImeProcessed) _composing = false; // 選字被取消時不會有確定的字送進來
        if (!Suggestions.IsOpen || List.Items.Count == 0) return;
        switch (e.Key)
        {
            case Key.Down:
                List.SelectedIndex = (List.SelectedIndex + 1) % List.Items.Count;
                List.ScrollIntoView(List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up:
                List.SelectedIndex = (List.SelectedIndex - 1 + List.Items.Count) % List.Items.Count;
                List.ScrollIntoView(List.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
            case Key.Tab:
                if (List.SelectedItem is PersonSuggest.Suggestion selected)
                {
                    Pick(selected);
                    e.Handled = true;
                }
                break;
            case Key.Escape:
                CloseList(); // 只關清單，不關對話框
                e.Handled = true;
                break;
        }
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        var item = ItemsControl.ContainerFromElement(List, (DependencyObject)e.OriginalSource) as ListBoxItem;
        if (item?.DataContext is PersonSuggest.Suggestion suggestion)
        {
            Pick(suggestion);
            e.Handled = true;
        }
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _composing = false;
        CloseList();
    }
}
