#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Pages;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 開發用：把每一頁畫成 PNG，用來檢查版面。只在 Debug 版、用 <c>--screenshots &lt;資料夾&gt;</c> 啟動時執行。
/// 會在服務裡建立示範用的資料（資料夾、程式、分享、連結、垃圾桶），所以一定要搭配開發用的設定資料夾
/// （ARTHUR_DRIVE_MANAGER_DEV_HOME），不能碰真的設定。
/// </summary>
internal static class Screenshots
{
    public static async Task RunAsync(MainWindow window, AppServices services, string folder, Func<Task> exit)
    {
        Directory.CreateDirectory(folder);
        try
        {
            if (DevelopmentOverride.Get("ARTHUR_DRIVE_MANAGER_DEV_HOME") is null)
            {
                throw new InvalidOperationException("截圖會建立示範資料，只能搭配 ARTHUR_DRIVE_MANAGER_DEV_HOME（開發用的設定資料夾）使用");
            }
            window.Width = 1180;
            window.Height = 760;
            await UntilAsync(() => services.Host.Status.State == HostState.Running, TimeSpan.FromMinutes(3), "服務沒有啟動");
            await IdleAsync();
            if (services.Host.Status.ServiceState == "setup_required")
            {
                await UntilAsync(() => window.CurrentPage is SetupPage, TimeSpan.FromSeconds(10), "沒有顯示第一次設定");
                await CaptureAsync(window, folder, "00-setup");
                await services.Admin.SetupAsync(Path.Combine(services.Home.Path, "cloud"));
                await UntilAsync(() => window.CurrentPage is OverviewPage, TimeSpan.FromSeconds(30), "設定完沒有回到總覽");
            }
            var scratch = Path.Combine(services.Home.Path, "screenshot-files");
            Directory.CreateDirectory(scratch);
            await SeedAsync(services.Admin, scratch);
            // 備份頁：備份到設定資料夾旁邊（不能在設定資料夾或雲端資料夾裡面），先跑一輪。
            var backupTarget = Path.Combine(Directory.GetParent(services.Home.Path)!.FullName, "screenshot-backup");
            await Quietly(() => services.Admin.PutBackupAsync(true, backupTarget, 6));
            await Quietly(() => services.Admin.RunBackupAsync());
            await Task.Delay(1500);

            var index = 1;
            foreach (var entry in window.Entries)
            {
                window.Navigate(entry.Key);
                await window.RefreshCurrentAsync();
                if (entry.Key == "checks") await UntilAsync(() => !IsChecking(window), TimeSpan.FromMinutes(2), "檢查沒有結束");
                SelectFirstRow(window.CurrentPage);
                await CaptureAsync(window, folder, $"{index++:00}-{entry.Key}");
                if (entry.Key == "settings")
                {
                    FindVisual<ScrollViewer>(window.CurrentPage)?.ScrollToEnd();
                    await CaptureAsync(window, folder, $"{index++:00}-settings-bottom");
                }
                if (entry.Key == "files" && window.CurrentPage is FilesPage files)
                {
                    await files.ShowFolderAsync("相片");
                    SelectFirstRow(files);
                    await CaptureAsync(window, folder, $"{index++:00}-files-folder");
                }
            }

            index = await CaptureShareSuggestionsAsync(window, services.Admin, folder, index);

            await services.Host.StopAsync();
            await CaptureAsync(window, folder, $"{index:00}-stopped");
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "error.txt"), ex.ToString());
        }
        finally
        {
            await exit();
        }
    }

    /// <summary>示範資料。重複執行時，已經有的（409）或已經刪掉的（404）就跳過。</summary>
    private static async Task SeedAsync(AdminClient admin, string scratch)
    {
        await Quietly(() => admin.PatchSettingsAsync(new Dictionary<string, object?>
        {
            ["owner_email"] = "owner@example.com",
            ["google_client_id"] = "1234567890-example.apps.googleusercontent.com",
            ["web_url"] = "https://example.github.io/arthur-drive-web/",
        }));
        await Quietly(() => admin.AddAppAsync("diary", null));
        await Quietly(() => admin.AddAppAsync("camera-backup", null));
        foreach (var path in new[] { "相片", "相片/2026 夏天", "文件", "文件/報稅" })
        {
            await Quietly(() => admin.MkdirAsync(path));
        }
        var files = new (string Path, int Size)[]
        {
            ("文件/會議紀錄.txt", 2_400),
            ("文件/報稅/扣繳憑單.pdf", 180_000),
            ("相片/海邊.jpg", 2_600_000),
            ("相片/2026 夏天/山上.jpg", 3_100_000),
            ("說明.txt", 800),
            ("舊的草稿.txt", 1_200),
        };
        foreach (var (path, size) in files)
        {
            var local = Path.Combine(scratch, Guid.NewGuid().ToString("N"));
            await File.WriteAllBytesAsync(local, new byte[size]);
            await Quietly(() => admin.UploadAsync(path, local, overwrite: false));
        }
        await Quietly(() => admin.AddShareAsync("相片", "friend@example.com", "viewer"));
        await Quietly(() => admin.AddShareAsync("相片", "cousin@example.com", "viewer"));
        await Quietly(() => admin.SetPersonNameAsync("cousin@example.com", "表妹"));
        await Quietly(() => admin.AddShareAsync("文件", "family@example.com", "editor"));
        await Quietly(() => admin.AddLinkAsync("相片/海邊.jpg", 30));
        await Quietly(() => admin.AddLinkAsync("相片", 30, "editor", 1L << 30, "signed_in"));
        await Quietly(() => admin.DeleteAsync("舊的草稿.txt"));
    }

    /// <summary>分享對話框：打英文與打中文時，從人員清單跳出來的人。</summary>
    private static async Task<int> CaptureShareSuggestionsAsync(Window window, AdminClient admin, string folder, int index)
    {
        var people = (await admin.PeopleAsync()).People;
        foreach (var (typed, name) in new[] { ("f", "share-suggest-english"), ("表", "share-suggest-chinese") })
        {
            var dialog = ShareDialog.CreateForScreenshot();
            dialog.Owner = window;
            dialog.PathBox.Text = "相片";
            dialog.Show();
            dialog.EmailBox.People = people;
            dialog.EmailBox.Text = typed;
            await IdleAsync();
            await CaptureAsync(dialog, folder, $"{index++:00}-{name}");
            if (dialog.EmailBox.ShowListForScreenshot() is { } list)
            {
                await IdleAsync();
                await CaptureElementAsync(list, folder, $"{index++:00}-{name}-list");
            }
            else
            {
                await File.WriteAllTextAsync(Path.Combine(folder, $"{name}-no-list.txt"), $"打「{typed}」沒有跳出清單");
            }
            dialog.Close();
        }
        return index;
    }

    private static async Task CaptureElementAsync(FrameworkElement element, string folder, string name)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(element.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(element.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using var stream = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(stream);
    }

    private static async Task Quietly(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (AdminException ex) when (ex.Status is 404 or 409)
        {
        }
    }

    private static bool IsChecking(MainWindow window) => window.CurrentPage is ChecksPage { IsChecking: true };

    private static void SelectFirstRow(PageBase? page)
    {
        if (page is not null && FindVisual<DataGrid>(page) is { Items.Count: > 0 } grid) grid.SelectedIndex = 0;
    }

    private static async Task CaptureAsync(Window window, string folder, string name)
    {
        await IdleAsync();
        if (window.Content is not FrameworkElement root) return;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX,
            dpi.PixelsPerInchY,
            PixelFormats.Pbgra32);
        // 視窗的底色不在內容裡：先畫底色，再把內容疊上去。
        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bitmap.Render(background);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using var stream = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(stream);
    }

    private static async Task IdleAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Task.Delay(300);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static async Task UntilAsync(Func<bool> condition, TimeSpan timeout, string failure)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(failure);
            await Task.Delay(100);
        }
    }

    private static T? FindVisual<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null) return null;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is T match && !ReferenceEquals(node, root)) return match;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }
        return null;
    }
}
#endif
