using System.Diagnostics;
using System.Windows;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Un passage du nettoyage planifié lancé tout de suite, depuis la page Surveillance ou la zone de notification.</summary>
internal static class PassageAutomatique
{
    public static bool EnCours { get; private set; }

    public static bool Confirmer() =>
        MessageBox.Show("Lancer maintenant le nettoyage planifié ?\n\nLes catégories du Nettoyage cochées par défaut, "
            + "sans aperçu, en sautant celles dont un logiciel est ouvert. Une notification annoncera la fin.",
            Produit.Nom, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    /// <summary>Par la tâche quand elle existe (son réglage est ainsi éprouvé), sinon par l'exécutable. Rend le code de sortie.</summary>
    public static async Task<int> ExecuterAsync()
    {
        EnCours = true;
        try
        {
            if (!Produit.DonneesDEssai && NettoyagePlanifie.Lire() is not null)
                return await AttendreTacheAsync();
            using var processus = Process.Start(Environment.ProcessPath!, NettoyagePlanifie.Argument);
            await processus.WaitForExitAsync();
            return processus.ExitCode;
        }
        finally { EnCours = false; }
    }

    public static string Dernier() => Historique.Lire().LastOrDefault() is { } h
        ? $"Dernier passage : {h.Date:dd/MM HH:mm}, {FormatTaille.Texte(h.Octets)} libérés"
        : "Aucun nettoyage enregistré";

    public static string Prochain() => NettoyagePlanifie.Lire()?.Prochaine is { } d
        ? $"Prochain passage : {d:dd/MM à HH:mm}"
        : "Aucun nettoyage planifié";

    private static async Task<int> AttendreTacheAsync()
    {
        NettoyagePlanifie.Lancer();
        var debut = DateTime.Now;
        bool vue = false;
        while (true)
        {
            await Task.Delay(1500);
            var (etat, dernierCode) = NettoyagePlanifie.Etat();
            if (etat == NettoyagePlanifie.TacheEnCours)
                vue = true;
            else if (vue || DateTime.Now - debut > TimeSpan.FromSeconds(30))
                return dernierCode;
        }
    }
}
