using System.Text.Json;
using Microsoft.Win32;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Suggestions;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class SuggestionsTests : IDisposable
{
    private static readonly DateTime Maintenant = DateTime.Now;
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _cle;
    private readonly string _anciennesPreferences = Preferences.Fichier;
    private readonly string _anciennesExclusions = Exclusions.Fichier;

    public SuggestionsTests()
    {
        Directory.CreateDirectory(_bac);
        _cle = Registry.CurrentUser.CreateSubKey(_cheminCle);
        Preferences.Fichier = Path.Combine(_bac, "preferences.json");
        Exclusions.Fichier = Path.Combine(_bac, "exclusions.txt");
    }

    public void Dispose()
    {
        Preferences.Fichier = _anciennesPreferences;
        Exclusions.Fichier = _anciennesExclusions;
        _cle.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        Directory.Delete(_bac, recursive: true);
    }

    private string Telechargement(string nom, int jours, long taille = 10)
    {
        var chemin = Path.Combine(_bac, "dl", nom);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        // Fichier creux : sa taille annoncée n'occupe pas le disque.
        using (var flux = File.Create(chemin))
            flux.SetLength(taille);
        File.SetCreationTime(chemin, Maintenant.AddDays(-jours));
        File.SetLastWriteTime(chemin, Maintenant.AddDays(-jours));
        return chemin;
    }

    private List<Suggestion> Examiner(params string[] programmes) =>
        Examen.Telechargements(Path.Combine(_bac, "dl"), Maintenant, programmes, CancellationToken.None).ToList();

    private static ProgrammeInstalle Programme(string nom, string? dossier, string cle = @"Uninstall\X", DateTime? installe = null, long taille = 1L << 30) =>
        new(nom, null, null, installe, taille, dossier, "steam.exe", PorteeInstallation.Machine, cle);

    // --- Téléchargements ---

    [Fact]
    public void Les_vieux_telechargements_sont_proposes_les_recents_non()
    {
        Telechargement("vieux.zip", 400, 300L << 20);
        Telechargement("recent.zip", 20, 300L << 20);
        var s = Assert.Single(Examiner());
        Assert.Equal("telechargements", s.Id);
        Assert.Equal("vieux.zip", Assert.Single(s.Elements).Nom);
        Assert.True(s.Jetable);
    }

    [Fact]
    public void Quelques_petits_vieux_fichiers_ne_valent_pas_une_suggestion()
    {
        Telechargement("note.txt", 400);
        Assert.Empty(Examiner());
    }

    [Fact]
    public void Un_dossier_compte_pour_un_et_son_fichier_le_plus_recent_fait_son_age()
    {
        Telechargement(@"lot\a.bin", 400, 300L << 20);
        Telechargement(@"lot\b.bin", 5);
        Directory.SetCreationTime(Path.Combine(_bac, "dl", "lot"), Maintenant.AddDays(-400));
        Directory.SetLastWriteTime(Path.Combine(_bac, "dl", "lot"), Maintenant.AddDays(-400));
        Assert.Empty(Examiner());
        File.Delete(Path.Combine(_bac, "dl", "lot", "b.bin"));
        Directory.SetLastWriteTime(Path.Combine(_bac, "dl", "lot"), Maintenant.AddDays(-400));
        Assert.Equal(TypeElement.Dossier, Assert.Single(Assert.Single(Examiner()).Elements).Type);
    }

    [Fact]
    public void Un_dossier_qui_contient_une_jonction_ou_un_chemin_exclu_n_est_pas_propose()
    {
        var gros = Telechargement(@"lot\a.bin", 400, 300L << 20);
        var lot = Path.GetDirectoryName(gros)!;
        void Vieillir()
        {
            Directory.SetCreationTime(lot, Maintenant.AddDays(-400));
            Directory.SetLastWriteTime(lot, Maintenant.AddDays(-400));
        }
        Vieillir();
        Assert.Single(Examiner());
        Exclusions.Ajouter(gros);
        Assert.Empty(Examiner());
        Exclusions.Retirer(gros);

        var ailleurs = Directory.CreateDirectory(Path.Combine(_bac, "ailleurs")).FullName;
        var jonction = Path.Combine(lot, "lien");
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{jonction}\" \"{ailleurs}\"") { CreateNoWindow = true })!)
            p.WaitForExit();
        Assert.True(Directory.Exists(jonction));
        Vieillir();
        Assert.Empty(Examiner());
        Directory.Delete(jonction);
    }

    [Fact]
    public void Un_installateur_dont_le_programme_est_la_est_propose()
    {
        Telechargement("vlc-3.0.21-win64.msi", 30);
        Telechargement("inconnu-setup.msi", 30);
        Telechargement("VLC_installer.msi", 2);
        var s = Assert.Single(Examiner("VLC media player", "Autre"));
        Assert.Equal("vlc-3.0.21-win64.msi", Assert.Single(s.Elements).Nom);
    }

    [Theory]
    [InlineData("Git-2.51.0-64-bit", "Git", true)]
    [InlineData("qt-6.8", "Qt Creator", false)]     // deux lettres ne prouvent rien
    [InlineData("SteamSetup", "Steam", false)]      // « SteamSetup » est un seul mot
    [InlineData("Notepad++", "Notepad++ (64-bit x64)", true)]
    [InlineData("LibreOffice_26.2_Win_x86-64", "LibreOffice 26.2.1.2", true)]
    [InlineData("Discord", "Disco", false)]
    [InlineData("Code", "Codeblocks", false)]
    [InlineData("Adobe Reader", "Adobe Photoshop 2026", false)]
    [InlineData("setup", "Windows Setup", false)]
    public void Le_nom_d_un_installateur_se_compare_mot_pour_mot(string fichier, string programme, bool attendu) =>
        Assert.Equal(attendu, Examen.Installe(fichier, [programme]) is not null);

    // --- Dernier usage ---

    [Fact]
    public void Les_ouvertures_se_lisent_dans_le_registre_de_windows()
    {
        var dossier = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        using (var compte = _cle.CreateSubKey(DernierUsage.CleUserAssist + @"\{G}\Count"))
        {
            var valeur = new byte[72];
            BitConverter.GetBytes(new DateTime(2026, 3, 1, 12, 0, 0).ToFileTime()).CopyTo(valeur, 60);
            compte.SetValue(DernierUsage.Rot13(@"{6D809377-6AF0-444B-8957-A3773F02200E}\App\app.exe"), valeur, RegistryValueKind.Binary);
            compte.SetValue(DernierUsage.Rot13(@"C:\Jamais\vu.exe"), new byte[72], RegistryValueKind.Binary);
            compte.SetValue(DernierUsage.Rot13("Microsoft.WindowsStore_8wekyb3d8bbwe!App"), valeur, RegistryValueKind.Binary);
        }
        var (chemin, date) = Assert.Single(DernierUsage.Ouvertures(_cle, []));
        Assert.Equal(dossier + @"\App\app.exe", chemin);
        Assert.Equal(new DateTime(2026, 3, 1, 12, 0, 0), date);
    }

    [Fact]
    public void Une_date_absurde_est_ignoree()
    {
        var valeur = new byte[72];
        BitConverter.GetBytes(new DateTime(1704, 6, 21).ToFileTimeUtc()).CopyTo(valeur, 60);
        Assert.Null(DernierUsage.Date(valeur));
        BitConverter.GetBytes(long.MaxValue).CopyTo(valeur, 60);
        Assert.Null(DernierUsage.Date(valeur));
        Assert.Null(DernierUsage.Date([1, 2, 3]));
    }

    [Fact]
    public void Un_manifeste_steam_donne_la_derniere_partie()
    {
        const string manifeste = "\"AppState\"\n{\n\t\"appid\"\t\t\"42\"\n\t\"name\"\t\t\"Jeu\"\n\t\"SizeOnDisk\"\t\t\"5000\"\n\t\"LastPlayed\"\t\t\"1700000000\"\n}";
        var jeu = DernierUsage.LireJeu(manifeste)!;
        Assert.Equal(("42", 5000L), (jeu.Id, jeu.Taille));
        Assert.Equal(2023, jeu.DernierePartie!.Value.Year);
        Assert.Null(DernierUsage.LireJeu(manifeste.Replace("1700000000", "0"))!.DernierePartie);
    }

    // --- Programmes ---

    [Fact]
    public void Seul_un_programme_vu_puis_delaisse_est_propose()
    {
        ProgrammeInstalle delaisse = Programme("Délaissé", @"C:\Apps\A", "a"), inconnu = Programme("Inconnu", @"C:\Apps\B", "b"),
            recent = Programme("Récent", @"C:\Apps\C", "c"), service = Programme("En service", @"C:\Apps\D", "d"),
            reinstalle = Programme("Réinstallé", @"C:\Apps\E", "e", Maintenant.AddDays(-10)), petit = Programme("Petit outil", @"C:\Apps\F", "f", taille: 5 << 20);
        var ouvertures = new Dictionary<string, DateTime>
        {
            [@"C:\Apps\A\a.exe"] = Maintenant.AddDays(-300),
            [@"C:\Apps\AB\voisin.exe"] = Maintenant,
            [@"C:\Apps\C\c.exe"] = Maintenant.AddDays(-3),
            [@"C:\Apps\D\d.exe"] = Maintenant.AddDays(-300),
            [@"C:\Apps\E\e.exe"] = Maintenant.AddDays(-300),
            [@"C:\Apps\F\f.exe"] = Maintenant.AddDays(-300),
        };
        var s = Assert.Single(Examen.Inutilises([delaisse, inconnu, recent, service, reinstalle, petit], ouvertures,
            new Dictionary<string, JeuSteam>(), [@"C:\Apps\D\agent.exe"], Maintenant));
        Assert.Equal("Délaissé", Assert.Single(s.Elements).Nom);
        Assert.False(s.Jetable);
    }

    [Fact]
    public void Un_jeu_steam_delaisse_est_propose_avec_sa_vraie_taille()
    {
        var jeux = new Dictionary<string, JeuSteam> { ["42"] = new("42", Maintenant.AddDays(-400), 80L << 30), ["43"] = new("43", null, 1) };
        var s = Assert.Single(Examen.Inutilises([Programme("Jeu", null, @"Uninstall\Steam App 42"), Programme("Jamais lancé", null, @"Uninstall\Steam App 43")],
            new Dictionary<string, DateTime>(), jeux, [], Maintenant));
        Assert.Equal(80L << 30, s.Taille);
        Assert.Equal(3, s.Importance);
    }

    [Fact]
    public void Un_programme_installe_a_la_racine_des_programmes_n_herite_pas_de_tout_ce_qui_s_y_ouvre() =>
        Assert.Null(DernierUsage.De(Programme("Mal rangé", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)),
            new Dictionary<string, DateTime> { [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + @"\Autre\x.exe"] = Maintenant.AddDays(-300) }));

    // --- Relevés ---

    [Fact]
    public void Les_dossiers_se_pesent_sans_compter_deux_fois_une_racine_imbriquee()
    {
        Directory.CreateDirectory(Path.Combine(_bac, "profil", "AppData", "Local", "Cache"));
        Directory.CreateDirectory(Path.Combine(_bac, "profil", "Projets", "x"));
        File.WriteAllBytes(Path.Combine(_bac, "profil", "AppData", "Local", "Cache", "c.bin"), new byte[30]);
        File.WriteAllBytes(Path.Combine(_bac, "profil", "Projets", "x", "p.bin"), new byte[20]);
        var profil = Path.Combine(_bac, "profil");
        var tailles = RelevesEspace.Mesurer([profil, Path.Combine(profil, "AppData", "Local")], CancellationToken.None);
        Assert.Equal(2, tailles.Count);
        Assert.Equal(20, tailles[Path.Combine(profil, "Projets")]);
        Assert.Equal(30, tailles[Path.Combine(profil, "AppData", "Local", "Cache")]);
    }

    [Fact]
    public void Seul_un_gain_net_depuis_un_releve_assez_ancien_se_signale()
    {
        const long go = 1L << 30;
        var vieux = new Releve(Maintenant.AddDays(-20), new() { [@"C:\gros"] = 100 * go, [@"c:\cache"] = 2 * go, [@"C:\fixe"] = go });
        var recent = new Releve(Maintenant.AddDays(-2), new());
        Assert.Null(RelevesEspace.Reference([recent], Maintenant));
        Assert.Same(vieux, RelevesEspace.Reference([vieux, recent], Maintenant));

        // Relu du JSON, comme dans l'application : la casse des chemins ne doit pas créer de « nouveau » dossier.
        var relu = JsonSerializer.Deserialize<Releve>(JsonSerializer.Serialize(vieux))!;
        var s = Assert.Single(Examen.Grossissements(relu, new Dictionary<string, long>
            { [@"C:\gros"] = 105 * go, [@"C:\cache"] = 5 * go, [@"C:\fixe"] = go, [@"C:\neuf"] = 4 * go }));
        Assert.Equal([@"C:\neuf", @"C:\cache"], s.Elements.Select(e => e.Nom));
        Assert.Equal("Nouveau", s.Elements[0].Detail);
        Assert.False(s.Jetable);
    }

    [Fact]
    public void Les_releves_s_espacent_et_s_oublient()
    {
        var liste = RelevesEspace.Ajouter([new(Maintenant.AddDays(-90), new()), new(Maintenant.AddDays(-10), new())], new(Maintenant.AddDays(-10).AddHours(5), new()));
        Assert.Equal(Maintenant.AddDays(-10), Assert.Single(liste).Date);
        Assert.Equal(2, RelevesEspace.Ajouter(liste, new(Maintenant, new())).Count);
    }

    // --- Windows ---

    [Fact]
    public void Les_constats_de_windows_ne_parlent_que_s_il_y_a_lieu()
    {
        Assert.Empty(Examen.Redemarrage(TimeSpan.FromDays(3), attendu: false));
        Assert.Contains("20 jours", Assert.Single(Examen.Redemarrage(TimeSpan.FromDays(20), attendu: false)).Titre);
        Assert.Equal(3, Assert.Single(Examen.Redemarrage(TimeSpan.Zero, attendu: true)).Importance);
        Assert.Empty(Examen.Automatisme(true, false));
        Assert.Empty(Examen.Automatisme(false, true));
        Assert.Single(Examen.Automatisme(false, false));
        Assert.Empty(Examen.Sauvegarde(true));
        Assert.Empty(Examen.Restauration(Maintenant.AddDays(-5), Maintenant));
        Assert.Single(Examen.Restauration(null, Maintenant));
    }

    [Theory]
    [InlineData(1, 0, false)] // activé, mais seulement quand le disque est presque plein
    [InlineData(1, 30, true)]
    [InlineData(0, 30, false)]
    public void L_assistant_de_stockage_compte_s_il_passe_a_intervalle_fixe(int actif, int jours, bool attendu)
    {
        using (var cle = _cle.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy"))
        {
            cle.SetValue("01", actif);
            cle.SetValue("2048", jours);
        }
        Assert.Equal(attendu, Examen.AssistantDeStockageActif(_cle));
    }

    [Fact]
    public void Le_demarrage_cite_les_lents_mesures_et_sinon_le_nombre()
    {
        var element = new ElementDemarrage("Lent", "c", "x", @"C:\a\lent.exe", null, OrigineDemarrage.RegistreUtilisateur, true, false);
        Ralentissement[] lents = [new("lent.exe", "Lent", "", 5, TimeSpan.FromSeconds(4)), new("absent.exe", "Absent", "", 9, TimeSpan.FromSeconds(9))];
        Assert.Equal("Lent", Assert.Single(Assert.Single(Examen.Demarrage([element], lents)).Elements).Nom);
        Assert.Empty(Examen.Demarrage([element], []));
        Assert.Contains("12 programmes", Assert.Single(Examen.Demarrage(Enumerable.Repeat(element, 12).ToList(), [])).Titre);
    }

    // --- Réponses ---

    private static Suggestion Exemple(string id, params ElementSuggestion[] elements) => new(id, id, "", 1, null, elements);

    [Fact]
    public void Une_suggestion_repoussee_revient_au_bout_d_un_mois_et_une_refusee_jamais()
    {
        Reponses.PlusTard("a", Maintenant);
        Reponses.Jamais("b");
        Suggestion[] toutes = [Exemple("a"), Exemple("b"), Exemple("c")];
        string[] Vues(DateTime quand) => Reponses.Filtrer(toutes, Preferences.Lire().SuggestionsEcartees, quand).Select(s => s.Id).ToArray();
        Assert.Equal(["c"], Vues(Maintenant));
        Assert.Equal(["a", "c"], Vues(Maintenant.AddDays(32)));
        Assert.Equal(["a", "c"], Vues(Maintenant.AddYears(5)));
        Reponses.ToutReproposer();
        Assert.Equal(["a", "b", "c"], Vues(Maintenant));
    }

    [Fact]
    public void Garder_un_programme_laisse_les_autres_et_le_dernier_emporte_la_suggestion()
    {
        ElementSuggestion a = new(TypeElement.Programme, "A", "", 5, "A", "p:a"), b = new(TypeElement.Programme, "B", "", 7, "B", "p:b");
        Reponses.Jamais("p:a");
        IReadOnlyList<Suggestion> Vues() => Reponses.Filtrer([Exemple("s", a, b)], Preferences.Lire().SuggestionsEcartees, Maintenant);
        Assert.Equal(7, Assert.Single(Vues()).Taille);
        Reponses.Jamais("p:b");
        Assert.Empty(Vues());
    }

    [Fact]
    public void Ce_qui_a_disparu_quitte_le_dernier_examen()
    {
        var fichier = Telechargement("a.zip", 1);
        ElementSuggestion present = new(TypeElement.Fichier, "a", "", 1, fichier), parti = new(TypeElement.Fichier, "b", "", 1, fichier + ".parti"),
            installe = new(TypeElement.Programme, "P", "", 1, "P", "p:1"), desinstalle = new(TypeElement.Programme, "Q", "", 1, "Q", "p:2");
        var examen = new ResultatExamen(Maintenant, [Exemple("f", present, parti), Exemple("p", installe, desinstalle), Exemple("vide", parti), Exemple("texte")], []);
        // L'accueil relit l'examen depuis le disque.
        var relu = JsonSerializer.Deserialize<ResultatExamen>(JsonSerializer.Serialize(examen))!;
        var reste = Examen.Actualiser(relu, new HashSet<string> { "p:1" }).Suggestions;
        Assert.Equal(["f", "p", "texte"], reste.Select(s => s.Id));
        Assert.Equal("P", Assert.Single(reste[1].Elements).Nom);
        Assert.Single(reste[0].Elements);
    }

    [Fact]
    public void Un_conseil_compris_ne_revient_pas()
    {
        var premier = Conseils.Choisir([], Maintenant)!;
        Assert.NotEqual(premier, Conseils.Choisir([], Maintenant, 1));
        Assert.DoesNotContain(Enumerable.Range(0, 30), i => Conseils.Choisir([premier.Id], Maintenant, i) == premier);
        Assert.Null(Conseils.Choisir(Conseils.Tous.Select(c => c.Id).ToList(), Maintenant));
        Assert.Equal(Conseils.Tous.Count, Conseils.Tous.DistinctBy(c => c.Id).Count());
    }

    // --- Corbeille ---

    [Fact]
    public void Ce_qui_ne_tient_pas_dans_la_corbeille_est_refuse()
    {
        static long? Contenance(string racine) => racine == @"C:\" ? 100 : racine == @"D:\" ? 0 : null;
        var p = Corbeille.Prevoir([(@"C:\a", 60), (@"C:\enorme", 500), (@"C:\b", 50), (@"C:\c", 30), (@"D:\x", 1), (@"E:\y", 999)], Contenance, _ => 0);
        Assert.Equal([@"C:\a", @"C:\c", @"E:\y"], p.Acceptes);
        Assert.Equal([@"C:\enorme", @"C:\b", @"D:\x"], p.Refuses);
        Assert.False(p.ChasseAnciens);
        Assert.True(Corbeille.Prevoir([(@"C:\a", 60)], Contenance, _ => 50).ChasseAnciens);
    }

    [Fact]
    public void La_contenance_de_la_corbeille_du_disque_systeme_se_lit() =>
        Assert.True(Corbeille.Capacite(Path.GetPathRoot(Environment.SystemDirectory)!) is null or >= 0);
}
