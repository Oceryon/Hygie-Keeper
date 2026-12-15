using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Réglages de l'application elle-même. Chaque case s'applique tout de suite.</summary>
public sealed class ReglagesVM : Section
{
    private Preferences _preferences = Preferences.Lire();

    public override string Titre => "Réglages";
    public override string Icone => "";

    public string Version => $"{Produit.Nom} {Produit.Version}";
    public string Donnees => Produit.Donnees;
    public IReadOnlyList<int> Seuils { get; } = [5, 10, 15, 20];
    public PlanificationVM Planification { get; } = new();
    public ExclusionsVM Exclusions { get; } = new();

    public ICommand OuvrirDonneesCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Produit.Donnees);
        Process.Start(new ProcessStartInfo(Produit.Donnees) { UseShellExecute = true });
    });

    public ICommand OuvrirDepotCommande { get; } = new Commande(() =>
        Process.Start(new ProcessStartInfo("https://codeberg.org/oceryon/hygie") { UseShellExecute = true }));

    // Dans un processus à part : celui-ci doit se fermer pour que son dossier puisse partir.
    public ICommand DesinstallerCommande { get; } = new Commande(() =>
        Process.Start(Environment.ProcessPath!, Installation.ArgumentDesinstaller));

    public bool IconeZone
    {
        get => _preferences.IconeZone;
        set
        {
            Regler(p => p.IconeZone = value);
            if (!value)
                LancerAvecWindows = false;
            ((App)Application.Current).AppliquerZone();
        }
    }

    public bool CroixRange
    {
        get => _preferences.CroixRange;
        set => Regler(p => p.CroixRange = value);
    }

    public bool LancerAvecWindows
    {
        get => Installation.LanceAvecWindows();
        set
        {
            if (value != Installation.LanceAvecWindows())
                Installation.LancerAvecWindows(value, Environment.ProcessPath!);
            Signaler();
        }
    }

    public bool AlerteDisque
    {
        get => _preferences.AlerteDisque;
        set => Regler(p => p.AlerteDisque = value);
    }

    public int SeuilDisque
    {
        get => _preferences.SeuilDisque;
        set
        {
            if (value != _preferences.SeuilDisque)
                Regler(p => p.SeuilDisque = value);
        }
    }

    public bool SuiviDetaille
    {
        get => _preferences.SuiviDetaille;
        set
        {
            Regler(p => p.SuiviDetaille = value);
            if (value)
                Suivi.Ouvrir("fenetre");
            else
                Suivi.Fermer("arrêté dans les Réglages");
        }
    }

    public ICommand OuvrirSuiviCommande { get; } = new Commande(() =>
        Process.Start(new ProcessStartInfo(Suivi.Fichier!) { UseShellExecute = true }), () => Suivi.Fichier is not null);

    public ICommand OuvrirDossierSuiviCommande { get; } = new Commande(() =>
    {
        Directory.CreateDirectory(Suivi.Dossier);
        Process.Start(new ProcessStartInfo(Suivi.Dossier) { UseShellExecute = true });
    });

    public override void Activer()
    {
        _preferences = Preferences.Lire();
        Planification.LirePlanification();
        Exclusions.ChargerExclusions();
        Signaler("");
    }

    private void Regler(Action<Preferences> changement)
    {
        _preferences = Preferences.Modifier(changement);
        Signaler("");
    }
}
