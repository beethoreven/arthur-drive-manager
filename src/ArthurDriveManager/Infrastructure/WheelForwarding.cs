using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 輸入框裡面的 ScrollViewer 會把滑鼠滾輪標成「已處理」：游標停在輸入框上時，外面整頁捲不動（設定頁一整排輸入框最明顯）。
/// 輸入框自己捲不動的時候（單行，或多行但內容沒超出），把滾輪交給外面。
/// </summary>
internal static class WheelForwarding
{
    public static void Register() =>
        EventManager.RegisterClassHandler(
            typeof(TextBox), UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel));

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not TextBox box) return;
        if (box.AcceptsReturn && box.ExtentHeight > box.ViewportHeight) return;
        if (VisualTreeHelper.GetParent(box) is not UIElement parent) return;
        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent,
            Source = box,
        });
    }
}
