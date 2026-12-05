using System.Windows;

namespace ArthurDriveManager.Dialogs;

public partial class InputDialog : Window
{
    private InputDialog()
    {
        InitializeComponent();
    }

    /// <summary>問一個值。按取消回傳 null；空白的答案也算取消（allowEmpty 時回傳空字串，例如「清空＝不設」）。</summary>
    public static string? Ask(DependencyObject owner, string heading, string prompt, string initial = "", string? hint = null,
        string okText = "確定", bool allowEmpty = false)
    {
        var dialog = new InputDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = heading;
        dialog.Prompt.Text = prompt;
        dialog.Prompt.Visibility = string.IsNullOrEmpty(prompt) ? Visibility.Collapsed : Visibility.Visible;
        dialog.Hint.Text = hint ?? "";
        dialog.Hint.Visibility = string.IsNullOrEmpty(hint) ? Visibility.Collapsed : Visibility.Visible;
        dialog.OkButton.Content = okText;
        dialog.Answer.Text = initial;
        dialog.Loaded += (_, _) =>
        {
            dialog.Answer.Focus();
            // 改名時先選檔名、不選副檔名，跟檔案總管一樣。
            var dot = initial.LastIndexOf('.');
            if (dot > 0) dialog.Answer.Select(0, dot);
            else dialog.Answer.SelectAll();
        };
        if (dialog.ShowDialog() != true) return null;
        var answer = dialog.Answer.Text.Trim();
        return answer.Length == 0 && !allowEmpty ? null : answer;
    }

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
