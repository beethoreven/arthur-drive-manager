using System.Collections.Concurrent;
using System.ComponentModel;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Data;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 每一頁清單的排序：點欄位標題照那一欄遞增，再點一次遞減，標題上的箭頭顯示方向。
/// 排法見 Core 的 ListOrder（照實際的值、空值最後、資料夾在前、名稱裡的數字照數值）。
/// 每個清單選的排序記在這裡（阿舍雲管理開著的期間都記得）：重新整理、換資料夾（ItemsSource 換了）、
/// 切換到別頁再回來都照同一個排序。
/// </summary>
internal static class GridSorting
{
    private static readonly Dictionary<string, (string Member, ListSortDirection Direction)> Chosen = new();
    private static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> Properties = new();

    /// <param name="name">這個清單的名字（每一頁不同），排序照這個記。</param>
    /// <param name="defaultMember">還沒選過時照哪一欄排；null 代表照服務給的順序。</param>
    /// <param name="group">先分組（永遠遞增），例如檔案頁的資料夾在前面。</param>
    /// <param name="tieBreakMember">值相同時照這個名稱 A→Z。</param>
    public static void Enable(
        DataGrid grid, string name, string? defaultMember = null, ListSortDirection defaultDirection = ListSortDirection.Ascending,
        Func<object?, int>? group = null, string? tieBreakMember = null)
    {
        grid.CanUserSortColumns = true;
        if (defaultMember is not null && !Chosen.ContainsKey(name)) Chosen[name] = (defaultMember, defaultDirection);
        grid.Sorting += (_, e) =>
        {
            e.Handled = true; // 不用 DataGrid 自己的排序（它照顯示的文字或屬性預設的比較，空值不會固定在最後）
            var member = e.Column.SortMemberPath;
            if (string.IsNullOrEmpty(member)) return;
            var direction = Chosen.TryGetValue(name, out var current) && current.Member == member
                            && current.Direction == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
            Chosen[name] = (member, direction);
            Apply(grid, name, group, tieBreakMember);
        };
        DependencyPropertyDescriptor.FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid))
            .AddValueChanged(grid, (_, _) => Apply(grid, name, group, tieBreakMember));
    }

    private static void Apply(DataGrid grid, string name, Func<object?, int>? group, string? tieBreakMember)
    {
        foreach (var column in grid.Columns) column.SortDirection = null;
        if (!Chosen.TryGetValue(name, out var choice) || grid.ItemsSource is null) return;
        var sorted = grid.Columns.FirstOrDefault(column => column.SortMemberPath == choice.Member);
        if (sorted is not null) sorted.SortDirection = choice.Direction;
        if (CollectionViewSource.GetDefaultView(grid.ItemsSource) is not ListCollectionView view) return;
        view.CustomSort = new ListOrder(
            item => Value(item, choice.Member),
            choice.Direction == ListSortDirection.Descending,
            group,
            tieBreakMember is null ? null : item => Value(item, tieBreakMember) as string);
    }

    private static object? Value(object? item, string member)
    {
        if (item is null) return null;
        var property = Properties.GetOrAdd((item.GetType(), member), key => key.Item1.GetProperty(key.Item2));
        return property?.GetValue(item);
    }
}
