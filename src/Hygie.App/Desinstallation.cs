using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Hygie.Coeur.Systeme;

namespace Hygie.App;

/// <summary>Désinstallation lancée par « Applications installées » de Windows ou depuis la page Réglages.</summary>
internal static class Desinstallation
{
    /// <summary>Rend 0 si l'application est partie, 1 si la désinstallation est impossible, 2 si elle est annulée.</summary>
    public static int Executer(bool silencieux)
    {
        var executable = Environment.ProcessPath!;
        if (Installation.Empechement() is { } raison)
        {
            if (!silencieux)
                MessageBox.Show(raison, "Désinstaller " + Produit.Nom, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
        bool donnees = false;
        if (!silencieux)
        {
            var reponse = MessageBox.Show(
                $"Désinstaller {Produit.Nom} ?\n\nL'application, ses tâches planifiées, son raccourci et ses inscriptions dans Windows sont retirés. "
                + "Les réglages de Windows changés depuis Hygie restent en place : rétablis-les d'abord dans la page Optimisation si tu ne les veux plus.\n\n"
                + "Retirer aussi les données (historique, journaux, sauvegardes, réglages) ?\n"
                + "Oui : elles partent à la Corbeille.\nNon : elles sont gardées.",
                "Désinstaller " + Produit.Nom, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No);
            if (reponse == MessageBoxResult.Cancel)
                return 2;
            donnees = reponse == MessageBoxResult.Yes;
        }
        Installation.FermerAutresInstances(executable);
        try { Installation.RetirerInscriptions(donnees); }
        catch (Exception e) when (e is UnauthorizedAccessException or COMException or IOException)
        {
            App.Journaliser(e);
            if (!silencieux)
                MessageBox.Show($"La désinstallation s'est arrêtée : {e.Message}\n\n{Produit.Nom} reste installé, tu peux la relancer.",
                    "Désinstaller " + Produit.Nom, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }
        // Le message d'abord : tant qu'il est ouvert, l'exécutable est verrouillé et son dossier ne s'efface pas.
        if (!silencieux)
            MessageBox.Show(Installation.EstDossierDInstallation(Path.GetDirectoryName(executable)!) ? $"{Produit.Nom} est désinstallé."
                    : $"Les inscriptions sont retirées. Le dossier de l'application est laissé en place :\n{executable}",
                Produit.Nom, MessageBoxButton.OK, MessageBoxImage.Information);
        Installation.SupprimerDossier(executable);
        return 0;
    }
}
