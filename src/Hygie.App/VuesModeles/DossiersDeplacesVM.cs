using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

public sealed class DossierPersonnelVM(DossierPersonnel dossier, string? refus, DossiersDeplacesVM page)
{
    public string Nom => dossier.Nom;
    public string Chemin => dossier.Chemin;
    public string Refus => refus ?? "";
    public bool PeutPartir => refus is null && !dossier.EstDeplace;
    public bool PeutRevenir => refus is null && dossier.EstDeplace;
    public ICommand DeplacerCommande { get; } = new CommandeAsynchrone(() => page.DeplacerAsync(dossier), () => page.Libre && page.Disque is not null);
    public ICommand RamenerCommande { get; } = new CommandeAsynchrone(() => page.RamenerAsync(dossier), () => page.Libre);

    public override string ToString() => $"{Nom}, {Chemin}";
}

/// <summary>C: est plein, et un second disque du PC est vide : Documents ou Images y va, et Windows suit.</summary>
public sealed class DossiersDeplacesVM : TravailVM
{
    private const string Titre = "Déplacer un dossier de Windows";

    private IReadOnlyList<Lecteur> _tous = [], _disques = [];
    private Lecteur? _disque;
    private IReadOnlyList<DossierPersonnelVM> _dossiers = [];

    public IReadOnlyList<Lecteur> Disques { get => _disques; private set { if (Changer(ref _disques, value)) { Signaler(nameof(SansDisque)); Signaler(nameof(AUnDisque)); } } }
    public Lecteur? Disque { get => _disque; set { if (Changer(ref _disque, value)) CommandManager.InvalidateRequerySuggested(); } }
    public bool SansDisque => Disques.Count == 0;
    public bool AUnDisque => !SansDisque;
    public IReadOnlyList<DossierPersonnelVM> Dossiers { get => _dossiers; private set => Changer(ref _dossiers, value); }

    public void Ouvrir()
    {
        if (!EnCours)
            _ = ActualiserAsync();
    }

    private async Task ActualiserAsync()
    {
        var avant = Disque?.Volume;
        var systeme = Path.GetPathRoot(Environment.SystemDirectory)!;
        var (tous, internes, dossiers) = Demonstration.Active ? (Demonstration.Lecteurs(), Demonstration.DisquesInternes(), Demonstration.DossiersDeWindows())
            : await Task.Run(() =>
            {
                var lecteurs = Volumes.Lister();
                return (lecteurs, DossiersDeplaces.Disques(lecteurs).Where(l => !Chemins.Egaux(l.Racine, systeme)).ToList(), DossiersDeplaces.Lister().Select(d => (d, DossiersDeplaces.Refus(d))).ToList());
            });
        (_tous, Disques) = (tous, internes);
        Disque = Disques.FirstOrDefault(d => d.Volume == avant) ?? Disques.MaxBy(d => d.Libre);
        Dossiers = dossiers.Select(d => new DossierPersonnelVM(d.Item1, d.Item2, this)).ToList();
        CommandManager.InvalidateRequerySuggested();
    }

    internal async Task DeplacerAsync(DossierPersonnel d)
    {
        if (Demonstration.Active || Disque is not { } disque)
            return;
        if (DossiersDeplaces.AvecSaSauvegarde(d, disque, Preferences.Lire().Sauvegardes, _tous))
        {
            (Message, EstAlerte) = ("Ta sauvegarde va déjà sur ce disque : s'il tombait en panne, le dossier et sa copie partiraient ensemble. Choisis un autre disque, ici ou pour la sauvegarde.", true);
            return;
        }
        bool aNu = await Task.Run(() => Volumes.EstChiffre(Path.GetPathRoot(d.Chemin)!) == true && Volumes.EstChiffre(disque.Racine) == false);
        if (MessageBox.Show($"Déplacer « {d.Nom} » sur {disque.Description} ?\n\n{d.Chemin}\n\nFerme d'abord ce qui s'en sert. Hygie copie, relit chaque fichier, puis dit à Windows où il est : l'Explorateur et les logiciels suivent. "
                + "Rien n'est effacé sans ton accord, et « Ramener » fait le chemin inverse.\n\nUn logiciel qui avait noté l'ancien emplacement (un projet récent, une bibliothèque de musique) pourra te redemander où sont ses fichiers."
                + (aNu ? $"\n\nTon disque actuel est chiffré, {disque.Description} ne l'est pas : si le PC est volé, ce dossier se lira." : ""),
                Titre, MessageBoxButton.OKCancel, aNu ? MessageBoxImage.Warning : MessageBoxImage.Question) == MessageBoxResult.OK)
            await MenerAsync(d, (avance, jeton) => DossiersDeplaces.Deplacer(d, disque, avance, jeton));
    }

    internal async Task RamenerAsync(DossierPersonnel d)
    {
        if (Demonstration.Active || MessageBox.Show($"Ramener « {d.Nom} » à sa place d'origine ?\n\n{d.Origine}\n\nHygie copie, relit chaque fichier, puis le dit à Windows.", Titre, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await MenerAsync(d, (avance, jeton) => DossiersDeplaces.Ramener(d, avance, jeton));
    }

    private async Task MenerAsync(DossierPersonnel d, Func<IProgress<double>, CancellationToken, BilanDeplacement> faire)
    {
        BilanDeplacement? bilan = null;
        bool pareils = false;
        await MenerAsync("dossiers déplacés", "Copie et relecture…", async jeton =>
        {
            var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
            bilan = await Task.Run(() => faire(avance, jeton), jeton);
            // Windows a changé d'avis à la dernière seconde ? Ce qui a été écrit entre-temps n'est que dans l'ancien.
            pareils = await Task.Run(() => DossiersDeplaces.Pareils(bilan.Nouveau, bilan.Ancien, CancellationToken.None));
            return ("", false);
        });
        await ActualiserAsync();
        if (bilan is null)
            return;
        var fait = $"« {d.Nom} » est maintenant dans {bilan.Nouveau}." + " Ferme ta session et rouvre-la pour que tous les logiciels suivent.";
        var parti = pareils && EnvoiCorbeille.Demander(Titre, [(bilan.Ancien, bilan.Taille)]) is > 0;
        Message = fait + (parti ? " L'ancien exemplaire est à la Corbeille : la place se libère quand tu la vides."
            : pareils ? $" L'ancien exemplaire est resté dans {bilan.Ancien} : ne t'en sers plus." : $" L'ancien, dans {bilan.Ancien}, a changé entre-temps : compare avant de le jeter.");
    }
}
