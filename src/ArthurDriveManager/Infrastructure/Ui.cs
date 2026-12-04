using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Infrastructure;

internal static class Ui
{
    public const string AppTitle = "阿舍雲管理";

    /// <summary>
    /// 做一件會呼叫服務的事：做的時候整頁暫時不能按（看得出來在處理），失敗就用對話框說明原因。
    /// 回傳成功與否，讓呼叫的地方決定要不要重新整理。
    /// </summary>
    public static async Task<bool> RunAsync(FrameworkElement owner, Func<Task> action)
    {
        var wasEnabled = owner.IsEnabled;
        owner.IsEnabled = false;
        try
        {
            await action();
            return true;
        }
        catch (AdminException ex)
        {
            ShowError(owner, ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception or ExternalException)
        {
            ShowError(owner, ex.Message);
            return false;
        }
        finally
        {
            owner.IsEnabled = wasEnabled;
        }
    }

    public static void ShowError(DependencyObject owner, string message) =>
        Show(owner, message, MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void ShowInfo(DependencyObject owner, string message) =>
        Show(owner, message, MessageBoxButton.OK, MessageBoxImage.Information);

    public static bool Confirm(DependencyObject owner, string message) =>
        Show(owner, message, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    public static bool ConfirmDanger(DependencyObject owner, string message) =>
        Show(owner, message, MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;

    /// <summary>是／否／取消。訊息裡要寫清楚三個按鈕各代表什麼。</summary>
    public static MessageBoxResult AskYesNoCancel(DependencyObject owner, string message) =>
        Show(owner, message, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.Cancel);

    private static MessageBoxResult Show(
        DependencyObject owner, string message, MessageBoxButton buttons, MessageBoxImage image,
        MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        var window = Window.GetWindow(owner);
        return window is { IsVisible: true }
            ? MessageBox.Show(window, message, AppTitle, buttons, image, defaultResult)
            : MessageBox.Show(message, AppTitle, buttons, image, defaultResult);
    }

    /// <summary>在檔案總管打開資料夾。</summary>
    public static void OpenFolder(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { folder }, UseShellExecute = false });

    /// <summary>在檔案總管打開所在的資料夾並選取它。</summary>
    public static void ShowInFolder(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });

    /// <summary>用預設的程式開啟。</summary>
    public static void OpenFile(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    public static void OpenUrl(string url) =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>複製到剪貼簿。剪貼簿偶爾被別的程式占著，重試幾次。</summary>
    public static void Copy(DependencyObject owner, string text)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return;
            }
            catch (ExternalException) when (attempt < 4)
            {
                Thread.Sleep(50);
            }
            catch (ExternalException)
            {
                ShowError(owner, "剪貼簿被其他程式占用，請再試一次");
                return;
            }
        }
    }
}
