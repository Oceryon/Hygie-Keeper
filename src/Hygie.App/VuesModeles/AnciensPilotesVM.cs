using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class AncienPiloteVM(AncienPilote ancien) : ObservableObject
{
    /// <summary>Ce que disent les lecteurs d'écran.</summary>
    public override string ToString() => $"{Pilote}, {Fournisseur}, {Version}";

    private bool _estCoche = true;
    private string _etat = "";

    public AncienPilote Ancien => ancien;
    public string Pilote => ancien.Paquet.Origine;
    public string Fournisseur => ancien.Paquet.Fournisseur;
    public string Version => ancien.Paquet.Version.ToString();
    public DateTime? Date => ancien.Paquet.Date;
    public string Remplacant => $"{ancien.Remplacant.Version}" + (ancien.Remplacant.Date is { } d ? $" du {d:dd/MM/yyyy}" : "");
    public string Taille => FormatTaille.Texte(ancien.Taille);
    public long TailleOctets => ancien.Taille;

    public bool EstCoche
    {
        get => _estCoche;
        set => Cocher(ref _estCoche, value);
    }

    public string Etat
    {
        get => _etat;
        set => Changer(ref _etat, value);
    }
}

/// <summary>Les anciennes versions de pilotes que Windows garde après chaque mise à jour.</summary>
public sealed class AnciensPilotesVM : ObservableObject
{
    private string _resume = "Lecture du magasin de pilotes…";
    private bool _occupe;
    private readonly Fraicheur _lecture = new();

    public bool EstAdmin { get; } = Privileges.EstAdministrateur();
    public ObservableCollection<AncienPiloteVM> Anciens { get; } = [];
    public ICommand ChercherCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; }

    public string Resume
    {
        get => _resume;
        private set => Changer(ref _resume, value);
    }

    public AnciensPilotesVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !_occupe);
        RetirerCommande = new CommandeAsynchrone(RetirerAsync, () => !_occupe && EstAdmin && Anciens.Any(a => a.EstCoche));
        RelancerEnAdminCommande = new Commande(Elevation.Relancer, () => !EstAdmin);
    }

    public void ChargerSiPerime()
    {
        if (_occupe || !_lecture.Reprendre())
            return;
        if (Demonstration.Active)
            Montrer(Demonstration.AnciensPilotes());
        else
            _ = ChercherAsync();
    }

    private async Task ChercherAsync()
    {
        _occupe = true;
        Resume = "Lecture du magasin de pilotes…";
        try
        {
            Montrer(await AnciensPilotes.ChercherAsync());
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.Xml.XmlException or System.ComponentModel.Win32Exception)
        {
            Resume = $"Windows n'a pas décrit son magasin de pilotes : {e.Message.Trim()}";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public void Montrer(IReadOnlyList<AncienPilote> liste)
    {
        // Une version que l'utilisateur a choisi de garder ne se recoche pas toute seule.
        var gardees = Anciens.Where(a => !a.EstCoche).Select(a => a.Ancien.Paquet).ToHashSet();
        Anciens.Clear();
        foreach (var a in liste)
            Anciens.Add(new AncienPiloteVM(a) { EstCoche = !gardees.Contains(a.Paquet) });
        Resume = liste.Count == 0
                ? "Aucune ancienne version : Windows ne garde que les pilotes en service."
                : $"{Mots.Nombre(liste.Count, "ancienne version")} remplacée{(liste.Count > 1 ? "s" : "")} par une plus récente, {FormatTaille.Texte(liste.Sum(a => a.Taille))} en tout. "
                  + "Les retirer ne touche pas aux pilotes en service ; tu ne pourras simplement plus revenir à ces versions depuis le Gestionnaire de périphériques. "
                  + "Le Nettoyage de disque de Windows fait le même ménage.";
    }

    private async Task RetirerAsync()
    {
        var choisis = Anciens.Where(a => a.EstCoche).ToList();
        if (MessageBox.Show($"Retirer {Mots.Nombre(choisis.Count, "ancienne version")} de pilote ({FormatTaille.Texte(choisis.Sum(a => a.TailleOctets))}) ?\n\n"
                + "La version en service de chaque pilote reste. Windows refuse de lui-même de retirer un pilote dont un périphérique se sert.",
                "Anciens pilotes", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        _occupe = true;
        int retires = 0;
        long rendus = 0;
        try
        {
            foreach (var a in choisis)
            {
                Resume = $"Retrait de {a.Pilote} {a.Version}…";
                try
                {
                    if (await AnciensPilotes.RetirerAsync(a.Ancien.Paquet) is { } refus)
                        a.Etat = $"Gardé : {refus}";
                    else
                    {
                        a.Etat = "Retiré";
                        a.EstCoche = false;
                        retires++;
                        rendus += a.TailleOctets;
                    }
                }
                catch (Exception e) when (e is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    a.Etat = $"Gardé : {e.Message.Trim()}";
                }
            }
            Resume = $"{Mots.Nombre(retires, "ancienne version retirée", "anciennes versions retirées")} sur {choisis.Count}, {FormatTaille.Texte(rendus)} rendus.";
        }
        finally
        {
            _occupe = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
