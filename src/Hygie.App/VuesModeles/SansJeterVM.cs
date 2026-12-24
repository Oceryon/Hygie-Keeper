using System.IO;
using System.Windows;
using System.Windows.Input;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Deux façons de retrouver de la place en gardant tout.</summary>
public sealed class SansJeterVM
{
    public CompresserVM Compresser { get; } = new();
    public MettreDeCoteVM DeCote { get; } = new();

    public void Ouvrir()
    {
        Compresser.Ouvrir();
        DeCote.Ouvrir();
    }
}

public sealed class CompressibleVM(ACompresser programme, CompresserVM page)
{
    public ACompresser Programme => programme;
    public string Nom => programme.Nom;
    public string Dossier => programme.Dossier;
    public string Detail => FormatTaille.Texte(programme.Taille)
        + (programme.EstCompresse ? $", dont {FormatTaille.Texte(programme.DejaGagne)} déjà gagnés" : "")
        + (programme.Gain is not { } g ? "" : g >= Compression.GainUtile ? $", environ {FormatTaille.Texte(g)} à gagner" : programme.EstCompresse ? "" : ", presque rien à gagner");
    public bool ACompresser => programme.Gain is null or >= Compression.GainUtile;
    public bool ADefaire => programme.EstCompresse;
    public ICommand CompresserCommande { get; } = new CommandeAsynchrone(() => page.CompresserAsync(programme), () => page.Libre);
    public ICommand DefaireCommande { get; } = new CommandeAsynchrone(() => page.DefaireAsync(programme), () => page.Libre);

    public override string ToString() => $"{Nom}, {Detail}";
}

public sealed class CompresserVM : TravailVM
{
    private IReadOnlyList<CompressibleVM> _programmes = [];

    public IReadOnlyList<CompressibleVM> Programmes { get => _programmes; private set => Changer(ref _programmes, value); }
    public bool EstAdmin { get; } = Privileges.EstAdministrateur() || Demonstration.Active;
    public ICommand ChercherCommande { get; }
    public ICommand ChoisirCommande { get; }
    public ICommand RelancerCommande { get; } = new Commande(Elevation.Relancer);

    public CompresserVM()
    {
        ChercherCommande = new CommandeAsynchrone(ChercherAsync, () => !EnCours);
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours);
    }

    public void Ouvrir()
    {
        if (!Demonstration.Active)
            return;
        Montrer(Demonstration.Compressibles());
        Message = Resumer();
    }

    private void Montrer(IEnumerable<ACompresser> programmes) => Programmes = programmes.Select(p => new CompressibleVM(p, this)).ToList();

    private string Resumer()
    {
        long gain = Programmes.Sum(p => p.Programme.Gain is >= Compression.GainUtile and var g ? (long)g : 0);
        return Programmes.Count == 0 ? $"Aucun logiciel installé ne dépasse {FormatTaille.Texte(Compression.Minimum)}. « Choisir un dossier » accepte n'importe quel autre."
            : $"{Mots.Nombre(Programmes.Count, "logiciel")} de plus de {FormatTaille.Texte(Compression.Minimum)}." + (gain == 0 ? " Aucun ne gagnerait beaucoup à être compressé." : $" Environ {FormatTaille.Texte(gain)} à gagner, d'après quelques morceaux pris dans chacun.");
    }

    private Task ChercherAsync() => Demonstration.Active ? Task.CompletedTask : MenerAsync("compression", "Hygie pèse les logiciels et les jeux installés…", async jeton =>
    {
        var avance = new Cadence<string>(nom => Avancer(0, nom));
        Montrer(await Task.Run(() => Compression.Lister(avance, jeton), jeton));
        return (Resumer(), false);
    });

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier d'un jeu ou d'un logiciel à compresser") };
        if (dialogue.ShowDialog() != true)
            return;
        var dossier = Path.TrimEndingDirectorySeparator(dialogue.FolderName);
        await MenerAsync("compression", "Hygie pèse ce dossier…", async jeton =>
        {
            if (await Task.Run(() => Compression.Refus(dossier), jeton) is { } refus)
                return (refus, true);
            var mesure = await Task.Run(() => Compression.Peser(Path.GetFileName(dossier), dossier, jeton), jeton);
            Montrer(Programmes.Select(p => p.Programme).Where(p => !Chemins.Egaux(p.Dossier, dossier)).Prepend(mesure));
            return (Programmes[0].ToString(), false);
        });
    }

    internal async Task CompresserAsync(ACompresser p)
    {
        if (Demonstration.Active || MessageBox.Show($"Compresser « {p.Nom} » ?\n\n{p.Dossier}\n\nFerme-le d'abord. Ses fichiers restent à leur place et s'ouvrent comme avant ; Windows les décompresse à la lecture. "
            + "Cela peut durer plusieurs minutes, et s'arrête quand tu veux. « Rendre comme avant » défait tout.", "Compresser", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await TraiterAsync(p, "Compression en cours…", (avance, jeton) => Compression.Compresser(p.Dossier, avance, jeton), b => $"{FormatTaille.Texte(Math.Max(0, b.Gagne))} gagnés sur « {p.Nom} ».");
    }

    internal async Task DefaireAsync(ACompresser p)
    {
        if (Demonstration.Active || MessageBox.Show($"Rendre « {p.Nom} » comme avant ?\n\nIl reprendra {FormatTaille.Texte(p.DejaGagne)} sur le disque.", "Compresser", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await TraiterAsync(p, "Hygie rend les fichiers comme avant…", (avance, jeton) => Compression.Defaire(p.Dossier, avance, jeton), b => $"« {p.Nom} » est comme avant : {FormatTaille.Texte(Math.Max(0, -b.Gagne))} repris.");
    }

    private Task TraiterAsync(ACompresser p, string debut, Func<IProgress<double>, CancellationToken, BilanCompression> faire, Func<BilanCompression, string> dire) => MenerAsync("compression", debut, async jeton =>
    {
        var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
        BilanCompression? bilan = null;
        try { bilan = await Task.Run(() => faire(avance, jeton), jeton); }
        finally
        {
            // Arrêté en route, une partie est faite : la ligne doit le dire.
            var mesure = await Task.Run(() => Compression.Peser(p.Nom, p.Dossier, CancellationToken.None));
            Montrer(Programmes.Select(x => x.Programme == p ? mesure : x.Programme));
        }
        return bilan.Refuse && bilan.Faits == 0 ? ("Windows n'y laisse toucher qu'un administrateur.", true)
            : (dire(bilan) + (bilan.Laisses == 0 ? "" : $" {Mots.Nombre(bilan.Laisses, "fichier laissé, ouvert ou refusé par Windows", "fichiers laissés, ouverts ou refusés par Windows")}."), false);
    });
}

public sealed class DossierMisVM(DossierMisDeCote mis, MettreDeCoteVM page)
{
    public string Nom => mis.Nom;
    public string Origine => mis.Origine;
    public string Detail => $"{FormatTaille.Texte(mis.Taille)}, sur {mis.Disque} depuis le {mis.Date:dd/MM/yyyy}";
    public ICommand MontrerCommande { get; } = new CommandeAsynchrone(() => page.MontrerAsync(mis), () => page.Libre);
    public ICommand RamenerCommande { get; } = new CommandeAsynchrone(() => page.RamenerAsync(mis), () => page.Libre);
    public ICommand OublierCommande { get; } = new Commande(() => page.Oublier(mis), () => page.Libre);

    public override string ToString() => $"{Nom}, {Detail}";
}

public sealed class MettreDeCoteVM : TravailVM
{
    private IReadOnlyList<Lecteur> _disques = [];
    private Lecteur? _disque;
    private IReadOnlyList<DossierMisVM> _mis = [];

    public IReadOnlyList<Lecteur> Disques { get => _disques; private set { if (Changer(ref _disques, value)) Signaler(nameof(SansDisque)); } }
    public Lecteur? Disque { get => _disque; set => Changer(ref _disque, value); }
    public bool SansDisque => Disques.Count == 0;
    public IReadOnlyList<DossierMisVM> Mis { get => _mis; private set { Changer(ref _mis, value); Signaler(nameof(ADesMis)); } }
    public bool ADesMis => Mis.Count > 0;
    public ICommand ChoisirCommande { get; }
    public ICommand ActualiserCommande { get; }

    public MettreDeCoteVM()
    {
        ChoisirCommande = new CommandeAsynchrone(ChoisirAsync, () => !EnCours && Disque is not null);
        ActualiserCommande = new CommandeAsynchrone(ActualiserAsync, () => !EnCours);
    }

    public void Ouvrir()
    {
        if (!EnCours)
            _ = ActualiserAsync();
    }

    private async Task ActualiserAsync()
    {
        var avant = Disque?.Volume;
        var systeme = Path.GetPathRoot(Environment.SystemDirectory)!;
        Disques = (Demonstration.Active ? Demonstration.Lecteurs() : await Task.Run(Volumes.Lister)).Where(l => !Chemins.Egaux(l.Racine, systeme)).ToList();
        Disque = Disques.FirstOrDefault(d => d.Volume == avant) ?? Disques.FirstOrDefault(d => d.Externe) ?? Disques.FirstOrDefault();
        Relire();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Relire() => Mis = (Demonstration.Active ? Demonstration.DossiersMisDeCote() : MisDeCote.Lire()).Select(m => new DossierMisVM(m, this)).ToList();

    private async Task ChoisirAsync()
    {
        if (Demonstration.Active || Disque is not { } disque)
            return;
        var dialogue = new OpenFolderDialog { Title = Langue.T("Dossier à mettre de côté sur l'autre disque") };
        if (dialogue.ShowDialog() != true)
            return;
        var dossier = Path.TrimEndingDirectorySeparator(dialogue.FolderName);
        if (MisDeCote.Refus(dossier) is { } refus)
        {
            (Message, EstAlerte) = (refus, true);
            return;
        }
        var suivi = Preferences.Lire().Sauvegardes.Where(s => s.EstChoisie && s.Dossiers.Any(d => Chemins.EstDans(dossier, d))).ToList();
        var question = $"Mettre « {Path.GetFileName(dossier)} » de côté sur {disque.Description} ?\n\nHygie le copie, relit chaque fichier et le compare. Ensuite seulement, elle te proposera d'envoyer l'original à la Corbeille.\n\n"
            + "Il n'en restera alors qu'un exemplaire : si ce disque tombe en panne, le dossier part avec lui."
            + (suivi.Count == 0 ? "" : $"\n\nCe dossier est dans ta sauvegarde. Une fois parti du PC, il en disparaîtra aussi au bout de {Mots.Nombre(suivi.Max(s => s.JoursVersions), "jour")}.");
        if (MessageBox.Show(question, "Mettre de côté", MessageBoxButton.OKCancel, suivi.Count == 0 ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        DossierMisDeCote? mis = null;
        await MenerAsync("mis de côté", "Copie et relecture…", async jeton =>
        {
            var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
            mis = await Task.Run(() => MisDeCote.Copier(dossier, disque, DateTime.Now, avance, jeton), jeton);
            Relire();
            if (await Task.Run(() => MisDeCote.Identique(mis, disque.Racine, jeton), jeton))
                return ("Copié et relu : chaque fichier est identique.", false);
            mis = null;
            return ("Copié, mais le dossier a changé pendant ce temps : l'original reste sur le PC. Ferme ce qui s'en sert et recommence.", true);
        });
        if (mis is null)
            return;
        var parti = EnvoiCorbeille.Demander("Mettre de côté", [(mis.Origine, mis.Taille)]) is > 0;
        Message = parti ? $"« {mis.Nom} » est de côté. La place se libère quand tu vides la Corbeille."
            : $"« {mis.Nom} » est copié sur {disque.Description}, et l'original est resté sur le PC.";
    }

    internal async Task MontrerAsync(DossierMisDeCote mis)
    {
        if (Demonstration.Active)
            return;
        if (await Task.Run(() => Volumes.Retrouver(mis.Volume)) is { } lecteur && MisDeCote.Endroit(mis, lecteur) is { } endroit)
            EnvoiCorbeille.Montrer(endroit);
        else
            (Message, EstAlerte) = (Absent(mis), true);
    }

    internal async Task RamenerAsync(DossierMisDeCote mis)
    {
        if (Demonstration.Active)
            return;
        await MenerAsync("mis de côté", "Hygie le ramène et le relit…", async jeton =>
        {
            if (await Task.Run(() => Volumes.Retrouver(mis.Volume), jeton) is not { } lecteur)
                return (Absent(mis), true);
            var avance = new Cadence<double>(part => Avancer(part, $"{part:P0}"));
            var endroit = await Task.Run(() => MisDeCote.Ramener(mis, lecteur, avance, jeton), jeton);
            return ($"Revenu sur le PC : {endroit}. L'exemplaire de l'autre disque y est resté.", false);
        });
    }

    private static string Absent(DossierMisDeCote mis) => $"« {mis.Nom} » n'est pas là : branche {mis.Disque}, ou il en a été retiré.";

    internal void Oublier(DossierMisDeCote mis)
    {
        if (Demonstration.Active || MessageBox.Show($"Retirer « {mis.Nom} » de cette liste ?\n\nLe dossier reste sur {mis.Disque} ; Hygie ne saura simplement plus où il est.", "Mettre de côté", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        MisDeCote.Oublier(mis);
        Relire();
    }
}
