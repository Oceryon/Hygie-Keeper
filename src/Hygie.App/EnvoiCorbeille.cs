using System.Diagnostics;
using System.IO;
using System.Windows;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Demande avant d'envoyer à la Corbeille, et ne lui confie que ce qu'elle peut garder.</summary>
internal static class EnvoiCorbeille
{
    /// <summary>Nombre d'éléments partis, ou nul si rien n'a été demandé à Windows.</summary>
    public static int? Demander(string titre, IReadOnlyList<(string Chemin, long Taille)> choisis)
    {
        var place = Corbeille.Prevoir(choisis);
        var refus = place.Refuses.Count == 0 ? "" :
            $"{Mots.Nombre(place.Refuses.Count, "élément ne tient pas dans la Corbeille, Windows l'effacerait pour de bon", "éléments ne tiennent pas dans la Corbeille, Windows les effacerait pour de bon")} :\n\n{Liste(place.Refuses)}\n\n";
        if (place.Acceptes.Count == 0)
        {
            MessageBox.Show(refus + "Hygie n'y touche pas. Si tu es sûr de toi, « Montrer » ouvre l'Explorateur : supprime-les de là.",
                titre, MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        long total = choisis.Where(c => place.Acceptes.Contains(c.Chemin)).Sum(c => c.Taille);
        var question = $"Envoyer {Mots.Nombre(place.Acceptes.Count, "élément")} ({FormatTaille.Texte(total)}) à la Corbeille ?\n\n{Liste(place.Acceptes)}"
            + (refus.Length > 0 ? $"\n\n{refus}Ceux-là resteront en place." : "")
            + (place.ChasseAnciens ? "\n\nLa Corbeille est presque pleine : Windows en effacera les plus anciens éléments pour faire de la place." : "");
        if (MessageBox.Show(question, titre, MessageBoxButton.OKCancel,
                place.ChasseAnciens ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.OK)
            return null;
        Corbeille.Envoyer(place.Acceptes);
        var partis = choisis.Where(c => place.Acceptes.Contains(c.Chemin) && !File.Exists(c.Chemin) && !Directory.Exists(c.Chemin)).ToList();
        JournalNettoyage.NoterCorbeille(titre, partis);
        return partis.Count;
    }

    public static void Montrer(string chemin)
    {
        if (File.Exists(chemin) || Directory.Exists(chemin))
            Lancement.Ouvrir("explorer.exe", $"/select,\"{chemin}\"");
    }

    private static string Liste(IReadOnlyList<string> chemins) =>
        string.Join("\n", chemins.Take(8)) + (chemins.Count > 8 ? $"\n… et {Mots.Nombre(chemins.Count - 8, "autre")}" : "");
}
