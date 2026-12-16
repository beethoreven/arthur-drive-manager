using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using ArthurDriveManager.Pages;

namespace ArthurDriveManager.Controls;

/// <summary>
/// 清單的右鍵選單：照那一頁上方對「選到的那一列」動作的按鈕產生，不另外寫一份動作。
/// 文字、能不能按都在打開選單的那一刻照按鈕現在的樣子（例如「改成檢視／改成編輯」、灰掉的「重新套用…」），
/// 點了就等於按那個按鈕，所以按鈕跟選單一定對得上。
/// </summary>
public static class RowMenu
{
    /// <param name="buttons">選單的項目，照順序；null 是分隔線。</param>
    public static void Attach(DataGrid grid, params Button?[] buttons)
    {
        var onRow = false;
        grid.ContextMenu = new ContextMenu();
        grid.PreviewMouseRightButtonDown += (_, e) =>
        {
            // 按右鍵時先選取那一列，選單的動作才會作用在它上面。不是按在某一列上就不開選單。
            var row = e.OriginalSource is DependencyObject source ? FilesPage.FindParent<DataGridRow>(source) : null;
            onRow = row is not null;
            if (row is not null) row.IsSelected = true;
        };
        grid.ContextMenuOpening += (_, e) =>
        {
            var byKeyboard = e.CursorLeft < 0 && e.CursorTop < 0; // 鍵盤的選單鍵、Shift+F10
            var wanted = byKeyboard ? grid.SelectedItem is not null : onRow;
            onRow = false;
            if (!wanted)
            {
                e.Handled = true;
                return;
            }
            var menu = grid.ContextMenu!;
            menu.Items.Clear();
            foreach (var button in buttons)
            {
                if (button is null)
                {
                    if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator());
                    continue;
                }
                if (button.Visibility != Visibility.Visible) continue;
                var item = new MenuItem { Header = button.Content, IsEnabled = button.IsEnabled };
                var target = button;
                item.Click += (_, _) => target.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, target));
                menu.Items.Add(item);
            }
            // 一項都不能按（例如紀錄頁不是刪除的那幾筆）就不開。
            if (!menu.Items.OfType<MenuItem>().Any(item => item.IsEnabled)) e.Handled = true;
        };
    }
}
