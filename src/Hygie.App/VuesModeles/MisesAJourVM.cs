using Hygie.Coeur.Systeme;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Programmes;

namespace Hygie.App.VuesModeles;

public sealed class MiseAJourVM(MiseAJour paquet) : ObservableObject
{
    private bool _estCoche;
    private string _etat = paquet.IdComplet ? "" : "Identifiant tronqué par winget : à mettre à jour à la main";

    public MiseAJour Paquet => paquet;
    public string Nom => paquet.Nom;
    public string Id => paquet.Id;
    public string Version => paquet.Version;
    public string Disponible => paquet.Disponible;
    public string Source => paquet.Source == "msstore" ? "Microsoft Store" : paquet.Source;
    public bool Selectionnable => paquet.IdComplet;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value && Selectionnable);
    }

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

public sealed class MisesAJourVM : Section
{
    private string _resume = "";
    private bool _occupe;
    private bool _chargee;

    public override string Titre => "Mises à jour";
    public override string Icone => "";

    public ObservableCollection<MiseAJourVM> Paquets { get; } = [];

    public MisesAJourPlanifieesVM Planifiees { get; } = new();
    public PilotesVM Pilotes { get; } = new();

    /// <summary>Le Store met à jour lui-même ses applications empaquetées : on ouvre sa page plutôt que de la refaire.</summary>
    public ICommand OuvrirStoreCommande { get; } = new Commande(() =>
        Lancement.Ouvrir("ms-windows-store://downloadsandupdates"));

    public ICommand SuivreCommande { get; }
    public ICommand ActualiserCommande { get; }
    public ICommand ToutCocherCommande { get; }
    public ICommand MettreAJourCommande { get; }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public bool Occupe
    {
        get => _occupe;
        private set => Changer(ref _occupe, value);
    }

    public MisesAJourVM()
    {
        ActualiserCommande = new CommandeAsynchrone(ChargerAsync, () => !Occupe);
        SuivreCommande = new Commande(() =>
        {
            Planifiees.Suivre(Paquets.Where(p => p.EstCoche).Select(p => p.Id).ToList(), true);
            foreach (var p in Paquets)
                p.EstCoche = false;
        }, () => Paquets.Any(p => p.EstCoche));
        ToutCocherCommande = new Commande(ToutCocher, () => !Occupe && Paquets.Count > 0);
        MettreAJourCommande = new CommandeAsynchrone(MettreAJourAsync, () => !Occupe && Paquets.Any(p => p.EstCoche));
    }

    /// <summary>winget met plusieurs secondes à répondre : la liste se lit à la première visite, pas au lancement.</summary>
    public override void Activer()
    {
        if (!_chargee)
        {
            _chargee = true;
            _ = ChargerAsync();
            Pilotes.ChargerUneFois();
        }
        Planifiees.Lire();
    }

    private async Task ChargerAsync()
    {
        Occupe = true;
        Resume = "Interrogation de winget…";
        try
        {
            var liste = await MisesAJour.ListerAsync();
            Paquets.Clear();
            foreach (var p in liste.OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase))
                Paquets.Add(new MiseAJourVM(p));
            Resume = liste.Count == 0
                ? "Tout est à jour, d'après winget."
                : $"{liste.Count} mise(s) à jour disponible(s). Coche celles à faire.";
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Resume = e.Message;
        }
        finally { Occupe = false; }
    }

    private void ToutCocher()
    {
        bool cocher = !Paquets.Where(p => p.Selectionnable).All(p => p.EstCoche);
        foreach (var p in Paquets)
            p.EstCoche = cocher;
    }

    private async Task MettreAJourAsync()
    {
        var choisis = Paquets.Where(p => p.EstCoche).ToList();
        if (MessageBox.Show($"Mettre à jour {choisis.Count} logiciel(s) par winget ?\n\n"
                + "Ferme-les d'abord. Les installations se font l'une après l'autre, sans question ; "
                + "Windows peut demander l'autorisation administrateur pour certaines.",
                "Mises à jour", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;

        Occupe = true;
        int reussies = 0;
        try
        {
            for (int i = 0; i < choisis.Count; i++)
            {
                var p = choisis[i];
                Resume = $"Mise à jour {i + 1} sur {choisis.Count} : {p.Nom}…";
                p.Etat = "En cours…";
                try
                {
                    var resultat = await MisesAJour.MettreAJourAsync(p.Id);
                    if (resultat.Reussi)
                    {
                        reussies++;
                        p.Etat = $"Fait : {p.Disponible}";
                        p.EstCoche = false;
                    }
                    else if (resultat.RefuseAdministrateur)
                    {
                        MisesAJour.MettreAJourSansDroits(p.Id);
                        p.Etat = "Refuse l'administrateur : relancée avec des droits ordinaires, dans sa propre fenêtre.";
                    }
                    else
                        p.Etat = $"Échec (0x{resultat.Code:X8}) : {resultat.Message}";
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
                {
                    p.Etat = $"Échec : {e.Message}";
                }
            }
            Resume = $"{reussies} mise(s) à jour faite(s) sur {choisis.Count}. « Actualiser » relit l'état réel.";
        }
        finally { Occupe = false; }
    }
}
