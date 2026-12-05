using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

/// <summary>「看細節…」的加人：填一個或好幾個信箱（可以從人員清單選），回傳原樣交給服務檢查的文字。</summary>
public partial class AddPeopleDialog : Window
{
    private AddPeopleDialog()
    {
        InitializeComponent();
    }

    public static string? Ask(DependencyObject owner, AdminClient admin, string heading, string hint)
    {
        var dialog = new AddPeopleDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = heading;
        dialog.Hint.Text = hint;
        dialog.Loaded += (_, _) =>
        {
            dialog.EmailBox.FocusBox();
            ShareDialog.LoadPeople(admin, dialog.EmailBox);
        };
        return dialog.ShowDialog() == true ? dialog.EmailBox.Text.Trim() : null;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!ShareDialog.ResolveNames(this, EmailBox)) return;
        if (!EmailBox.Text.Contains('@'))
        {
            Ui.ShowError(this, "請填對方的 Google 帳號");
            return;
        }
        DialogResult = true;
    }
}
