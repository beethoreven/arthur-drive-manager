using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

public partial class ShareDialog : Window
{
    private ShareDialog()
    {
        InitializeComponent();
        FormatHint.Text = ShareBatch.FormatHint;
    }

    /// <summary>打開時向服務要一次人員清單給信箱框選人；要不到就照舊手打。</summary>
    internal static async void LoadPeople(AdminClient admin, Controls.PersonEmailBox box)
    {
        try
        {
            box.People = (await admin.PeopleAsync()).People;
        }
        catch (Exception)
        {
            // 服務沒在跑或暫時要不到：不跳清單，信箱照樣可以手打
        }
    }

    /// <summary>還有打了名字、沒從清單選的，換成信箱；換不了就說明並回傳 false。</summary>
    internal static bool ResolveNames(Window owner, Controls.PersonEmailBox box)
    {
        var (text, problems) = PersonSuggest.ResolveNames(box.Text, box.People);
        if (problems.Count > 0)
        {
            Ui.ShowError(owner, "這些名字對不到人：\n\n" + string.Join("\n", problems) + "\n\n打名字的開頭，從跳出來的清單選；或直接填信箱。");
            return false;
        }
        box.Text = text;
        return true;
    }

#if DEBUG
    internal static ShareDialog CreateForScreenshot() => new();
#endif

    /// <summary>Email：一個或好幾個信箱（半形逗號分隔），原樣交給服務檢查。</summary>
    public sealed record Answer(string Path, string Email, string Role);

    public static Answer? Ask(DependencyObject owner, AdminClient admin, string path)
    {
        var dialog = new ShareDialog { Owner = Window.GetWindow(owner) };
        dialog.PathBox.Text = path;
        dialog.Loaded += (_, _) =>
        {
            if (path.Length == 0) dialog.PathBox.Focus();
            else dialog.EmailBox.FocusBox();
            LoadPeople(admin, dialog.EmailBox);
        };
        if (dialog.ShowDialog() != true) return null;
        return new Answer(
            Inputs.CloudPath(dialog.PathBox.Text),
            dialog.EmailBox.Text.Trim(),
            dialog.EditorRadio.IsChecked == true ? "editor" : "viewer");
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Inputs.CloudPath(PathBox.Text).Length == 0)
        {
            Ui.ShowError(this, "請填要分享的位置（不能分享整個雲端資料夾）");
            return;
        }
        if (!ResolveNames(this, EmailBox)) return;
        if (!EmailBox.Text.Contains('@'))
        {
            Ui.ShowError(this, "請填對方的 Google 帳號");
            return;
        }
        DialogResult = true;
    }
}
