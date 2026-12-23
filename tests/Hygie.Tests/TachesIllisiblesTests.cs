using System.Runtime.InteropServices;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>
/// Le Planificateur de tâches, joué : une tâche que Windows énumère sans savoir la rendre a arrêté l'onglet Démarrage de la page Programmes le
/// 22/12/2026, avec « Le fichier spécifié est introuvable. (0x80070002) ».
/// </summary>
public sealed class TachesIllisiblesTests
{
    private const int Ouverture = 9, ChaqueJour = 2;
    private static readonly string Notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "notepad.exe");

    private static FauxDossier Racine(params FausseTache[] taches) => new(@"\", taches);

    /// <summary>Le code d'erreur tel que le rend un appel COM : c'est .NET qui choisit l'exception.</summary>
    private static Exception Com(uint code) => Marshal.GetExceptionForHR(unchecked((int)code))!;

    [Theory]
    [InlineData(0x80070002)]  // fichier introuvable
    [InlineData(0x80070003)]  // chemin introuvable
    [InlineData(0x80070057)]  // paramètre incorrect
    [InlineData(0x80004001)]  // non géré
    [InlineData(0x80004002)]  // interface absente
    [InlineData(0x80041318)]  // XML de la tâche mal formé
    public void Une_tache_illisible_n_arrete_pas_les_suivantes(uint code)
    {
        var racine = Racine(new("Avant", Notepad, Ouverture), new("Cassée", Notepad, Ouverture) { Refus = Com(code) }, new("Après", Notepad, Ouverture));
        racine.Sous.Add(new(@"\Éditeur", [new("Dedans", Notepad, Ouverture)]));
        var illisibles = new List<string>();

        var lues = TachesPlanifiees.Lister(racine, illisibles);

        Assert.Equal(["Avant", "Après", "Dedans"], lues.Select(e => e.Nom));
        Assert.Equal(["Cassée"], illisibles);
    }

    [Fact]
    public void Une_tache_refusee_n_est_pas_une_panne()
    {
        var illisibles = new List<string>();
        Assert.Empty(TachesPlanifiees.Lister(Racine(new FausseTache("D'un autre compte", Notepad, Ouverture) { Refus = Com(0x80070005) }), illisibles));
        Assert.Empty(illisibles);
    }

    [Fact]
    public void Un_dossier_illisible_laisse_lire_ses_sous_dossiers()
    {
        var racine = new FauxDossier(@"\", []) { Refus = Com(0x80070002) };
        racine.Sous.Add(new(@"\Éditeur", [new("Dedans", Notepad, Ouverture)]));
        Assert.Equal("Dedans", Assert.Single(TachesPlanifiees.Lister(racine, null)).Nom);
    }

    [Fact]
    public void Seul_le_dossier_de_Windows_est_laisse()
    {
        var racine = Racine(new FausseTache("Chaque jour", Notepad, ChaqueJour));
        racine.Sous.Add(new(@"\Microsoft", [new("De Windows", Notepad, Ouverture)]));
        racine.Sous.Add(new(@"\MicrosoftImité", [new("D'ailleurs", Notepad, Ouverture)]));
        Assert.Equal("D'ailleurs", Assert.Single(TachesPlanifiees.Lister(racine, null)).Nom);
        Assert.True(TachesPlanifiees.EstDeWindows(@"\Microsoft\Windows\Defrag"));
        Assert.False(TachesPlanifiees.EstDeWindows(@"\"));
    }

    [Theory]
    [InlineData("S-1-5-21-1-2-3-9999", false)]  // le profil d'un autre compte n'est pas celui-ci
    [InlineData(null, true)]
    public void Un_programme_disparu_se_juge_dans_le_bon_profil(string? compte, bool introuvable)
    {
        using var moi = System.Security.Principal.WindowsIdentity.GetCurrent();
        var tache = new FausseTache("Outil", $@"%LOCALAPPDATA%\hygie-{Guid.NewGuid():N}\outil.exe", Ouverture) { Compte = compte ?? moi.User!.Value };
        Assert.Equal(introuvable, Assert.Single(TachesPlanifiees.Lister(Racine(tache), null)).CibleIntrouvable);
    }

    [Fact]
    public void Une_lecture_manquee_se_dit_et_laisse_faire_les_autres()
    {
        var lectures = new Lectures("essai");
        Assert.Equal([1], lectures.Essayer<int[]>("les nombres", () => [1], []));
        Assert.Empty(lectures.Essayer<int[]>("les tâches", () => throw Com(0x80070002), []));
        Assert.Equal("Windows n'a pas laissé lire : les tâches.", Lectures.Dire(lectures.Manquees));
        Assert.Equal("", Lectures.Dire([]));
        // Un défaut d'Hygie, lui, doit se voir.
        Assert.Throws<NullReferenceException>(() => lectures.Essayer<int[]>("rien", () => throw new NullReferenceException(), []));
    }
}

// Publics : l'appel tardif de C# ne voit que ce que le coeur d'Hygie a le droit de voir.
public sealed class FauxDossier(string chemin, IReadOnlyList<FausseTache> taches)
{
    public string Path => chemin;
    public List<FauxDossier> Sous { get; } = [];
    public Exception? Refus { get; init; }
    public IReadOnlyList<FausseTache> GetTasks(int options) => Refus is null ? taches : throw Refus;
    public IReadOnlyList<FauxDossier> GetFolders(int options) => Sous;
}

public sealed class FausseTache(string nom, string programme, int declencheur)
{
    public string Name => nom;
    public string Path => @"\" + nom;
    public bool Enabled => true;
    public string? Compte { get; init; }
    public Exception? Refus { get; init; }
    public FausseDefinition Definition => Refus is null ? new(programme, declencheur, Compte) : throw Refus;
}

public sealed class FausseDefinition(string programme, int declencheur, string? compte)
{
    public List<FauxMorceau> Triggers { get; } = [new(declencheur)];
    public List<FauxMorceau> Actions { get; } = [new(0) { Path = programme }];
    public FauxMorceau Principal { get; } = new(0) { UserId = compte };
}

public sealed record FauxMorceau(int Type)
{
    public string Path { get; init; } = "";
    public string? Arguments { get; init; }
    public string? UserId { get; init; }
}
