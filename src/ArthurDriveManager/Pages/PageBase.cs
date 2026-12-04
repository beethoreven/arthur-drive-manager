using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>
/// 每一頁的共同部分。頁面的資料都是「打開這一頁、或按了重新整理、或做完一個動作」才向服務要，
/// 沒有任何定時更新：這些資料只在有人操作時才會變，沒人看的時候不必一直向服務要。
/// </summary>
public class PageBase : UserControl
{
    // XAML 需要無參數的建構式；實際使用的頁面都走下面那個。
    public PageBase()
    {
        Services = null!;
    }

    protected PageBase(AppServices services)
    {
        Services = services;
    }

    protected AppServices Services { get; }

    protected AdminClient Admin => Services.Admin;

    private int _loadGeneration;

    /// <summary>重新向服務要這一頁的資料。服務沒在執行時不會被呼叫；失敗時丟 AdminException，由主視窗顯示。</summary>
    public virtual Task RefreshAsync() => Task.CompletedTask;

    protected Task<bool> RunAsync(Func<Task> action) => Ui.RunAsync(this, action);

    /// <summary>
    /// 向服務要資料，但只採用「最後一次」要的結果：連續切換（例如快速點進兩個資料夾）時，
    /// 先送出的請求可能比較晚回來，不能讓它蓋掉後來那一次已經顯示的內容。被取代的結果回傳 null。
    /// </summary>
    protected async Task<T?> LatestAsync<T>(Func<Task<T>> load) where T : class
    {
        var generation = ++_loadGeneration;
        T result;
        try
        {
            result = await load();
        }
        catch (AdminException) when (generation != _loadGeneration)
        {
            return null; // 已經被後來那一次取代，這次的失敗不用講
        }
        return generation == _loadGeneration ? result : null;
    }
}
