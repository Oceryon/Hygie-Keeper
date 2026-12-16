using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Hygie.App;

/// <summary>
/// Retient le tri d'un tableau tant qu'Hygie tourne. Chaque page est reconstruite quand on y revient, et un
/// tableau neuf oublie sa colonne triée. Usage : <c>app:Tri.Cle="programmes"</c>.
/// </summary>
public static class Tri
{
    private static readonly Dictionary<string, List<SortDescription>> Retenus = [];

    public static readonly DependencyProperty CleProperty =
        DependencyProperty.RegisterAttached("Cle", typeof(string), typeof(Tri), new PropertyMetadata(null, Attacher));

    public static string? GetCle(DependencyObject o) => (string?)o.GetValue(CleProperty);
    public static void SetCle(DependencyObject o, string? cle) => o.SetValue(CleProperty, cle);

    private static void Attacher(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not DataGrid tableau)
            return;
        tableau.Loaded += (_, _) => Restaurer(tableau);
        // L'évènement précède le tri : on lit le résultat une fois qu'il est fait.
        tableau.Sorting += (_, _) => tableau.Dispatcher.BeginInvoke(() => Retenus[GetCle(tableau)!] = [.. tableau.Items.SortDescriptions]);
    }

    private static void Restaurer(DataGrid tableau)
    {
        if (!Retenus.TryGetValue(GetCle(tableau)!, out var tris))
            return;
        if (!tableau.Items.SortDescriptions.SequenceEqual(tris))
        {
            tableau.Items.SortDescriptions.Clear();
            foreach (var t in tris)
                tableau.Items.SortDescriptions.Add(t);
        }
        foreach (var colonne in tableau.Columns)
            colonne.SortDirection = tris.Where(t => t.PropertyName == colonne.SortMemberPath).Select(t => (ListSortDirection?)t.Direction).FirstOrDefault();
    }
}
