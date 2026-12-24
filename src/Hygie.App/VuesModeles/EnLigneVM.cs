using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.App.VuesModeles;

/// <summary>Un dossier et ses fichiers dont le PC n'a que le nom.</summary>
public sealed class GroupeEnLigneVM(string nom, IReadOnlyList<FichierEnLigne> fichiers) : ObservableObject
{
    private const int Montres = 200;
    private bool _estCoche;

    public string Nom => nom;
    public IReadOnlyList<FichierEnLigne> Fichiers => fichiers;
    public string Resume => $"{Mots.Nombre(fichiers.Count, "fichier")}, {FormatTaille.Texte(fichiers.Sum(f => f.Taille))}";
    public string Noms => string.Join("\n", fichiers.Take(Montres).Select(f => $"{Path.GetFileName(f.Chemin)}   ({FormatTaille.Texte(f.Taille)})")) + (fichiers.Count > Montres ? $"\n… et {Mots.Nombre(fichiers.Count - Montres, "autre")}" : "");

    public bool EstCoche { get => _estCoche; set => Cocher(ref _estCoche, value); }

    public override string ToString() => $"{Nom}, {Resume}";
}

/// <summary>Ce que la sauvegarde ne peut pas copier, parce que OneDrive ou un semblable le garde chez lui.</summary>
public sealed class EnLigneVM : TravailVM
{
    private readonly Fraicheur _lecture = new();
    private IReadOnlyList<GroupeEnLigneVM> _groupes = [];

    public IReadOnlyList<GroupeEnLigneVM> Groupes { get => _groupes; private set => Changer(ref _groupes, value); }
    public ICommand ChercherCommande { get; }
    public ICommand RevenirCommande { get; }

    public EnLigneVM()
    {
        ChercherCommande = new CommandeAsynchrone(() => ChercherAsync(""), () => !EnCours);
        RevenirCommande = new CommandeAsynchrone(RevenirAsync, () => !EnCours && Groupes.Any(g => g.EstCoche));
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
            Montrer(Demonstration.EnLigne());
        else if (!EnCours && _lecture.Reprendre())
            _ = ChercherAsync("");
    }

    private string Montrer(IReadOnlyList<FichierEnLigne> fichiers)
    {
        Groupes = fichiers.GroupBy(f => f.Groupe).Select(g => new GroupeEnLigneVM(g.Key, g.ToList())).OrderByDescending(g => g.Fichiers.Sum(f => f.Taille)).ToList();
        return Message = fichiers.Count == 0 ? "Tout est sur ce PC : la sauvegarde peut tout copier."
            : $"{Mots.Nombre(fichiers.Count, "fichier")} de tes dossiers sauvegardés {Mots.Accorder(fichiers.Count, "n'est qu'en ligne", "ne sont qu'en ligne")}, {FormatTaille.Texte(fichiers.Sum(f => f.Taille))} en tout. Coche ce que tu ne veux pas perdre avec ton compte.";
    }

    private Task ChercherAsync(string dit) => Demonstration.Active ? Task.CompletedTask : MenerAsync("en ligne", "Hygie parcourt tes dossiers sauvegardés…", async jeton =>
    {
        IReadOnlyList<string> dossiers = Preferences.Lire().Sauvegarde is { Dossiers.Count: > 0 } r ? r.Dossiers : ReglageSauvegarde.DossiersDOrigine();
        var resume = Montrer(await Task.Run(() => EnLigne.Lister(dossiers, jeton), jeton));
        return ($"{dit} {resume}".TrimStart(), false);
    });

    private async Task RevenirAsync()
    {
        if (Demonstration.Active)
            return;
        var choisis = Groupes.Where(g => g.EstCoche).SelectMany(g => g.Fichiers).ToList();
        BilanEnLigne? bilan = null;
        await MenerAsync("en ligne", "Les fichiers reviennent sur ce PC…", async jeton =>
        {
            var avance = new Cadence<AvanceEnLigne>(a => Avancer(a.OctetsTotal > 0 ? a.Octets / (double)a.OctetsTotal : 0, $"{Mots.Nombre(a.Faits, "fichier")} sur {a.Total:N0}, {FormatTaille.Texte(a.Octets)} sur {FormatTaille.Texte(a.OctetsTotal)}"));
            bilan = await Task.Run(() => EnLigne.FaireRevenir(choisis, avance, jeton), CancellationToken.None);
            return ("", false);
        });
        if (bilan is not { } b)
            return;
        Suivi.Noter("en ligne", $"{b.Revenus} fichier(s) revenu(s), {b.Laisses} resté(s) en ligne");
        var dit = (b.Revenus > 0 ? $"{Mots.Nombre(b.Revenus, "fichier revenu", "fichiers revenus")} : la prochaine sauvegarde {Mots.Accorder(b.Revenus, "le", "les")} copiera." : "")
            + (b.Laisses > 0 ? $" {Mots.Nombre(b.Laisses, "fichier est resté", "fichiers sont restés")} en ligne." : "") + (b.Arret.Length > 0 ? $" {b.Arret}" : "");
        await ChercherAsync(dit.Trim());
    }
}
