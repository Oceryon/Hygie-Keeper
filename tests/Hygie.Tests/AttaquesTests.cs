using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Tests;

/// <summary>Ce qu'un programme sans droits tenterait pour se servir d'Hygie administrateur.</summary>
[Collection("Sauvegardes")]
public sealed class AttaquesTests : IDisposable
{
    private readonly string _bac = Directory.CreateTempSubdirectory("hygie-attaque-").FullName;
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly string _ancienDossier = Sauvegardes.Dossier;
    private readonly bool _exigeAvant = CheminReel.Exige;
    private readonly RegistryKey _cle;
    private readonly string _victime;

    public AttaquesTests()
    {
        CheminReel.Exige = true;
        _cle = Registry.CurrentUser.CreateSubKey(_cheminCle);
        Sceaux.Racine = _cle;
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        _victime = Path.Combine(_bac, "systeme");
        Directory.CreateDirectory(_victime);
        File.WriteAllText(Path.Combine(_victime, "important.dll"), "intact");
    }

    public void Dispose()
    {
        DossierDonnees.LeverAncres();
        CheminReel.Exige = _exigeAvant;
        Sceaux.Racine = null;
        Sauvegardes.Dossier = _ancienDossier;
        _cle.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        foreach (var jonction in Directory.EnumerateDirectories(_bac).Where(d => File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint)).ToList())
            Directory.Delete(jonction);
        Directory.Delete(_bac, recursive: true);
    }

    private static void Jonction(string lien, string cible)
    {
        using var p = Process.Start(new ProcessStartInfo(OutilsWindows.Chemin("cmd.exe"), $"/d /c mklink /J \"{lien}\" \"{cible}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private string Important => Path.Combine(_victime, "important.dll");

    /// <summary>Un dossier du cache, déjà analysé, devient une jonction vers le dossier de la victime.</summary>
    private string DossierEchange()
    {
        var cache = Path.Combine(_bac, "cache");
        Jonction(cache, _victime);
        return Path.Combine(cache, "important.dll");
    }

    [Fact]
    public void Un_dossier_echange_contre_une_jonction_ne_fait_rien_effacer_ailleurs()
    {
        var piege = DossierEchange();
        Assert.False(ExplorateurFichiers.SupprimerFichier(piege));
        Assert.False(Broyeur.BroyerFichier(piege));
        Assert.False(Corbeille.Envoyer([piege]));
        Assert.Equal("intact", File.ReadAllText(Important));
        Directory.CreateDirectory(Path.Combine(_victime, "vide"));
        Assert.False(CheminReel.Supprimer(Path.Combine(_bac, "cache", "vide"), dossier: true));
        Assert.True(Directory.Exists(Path.Combine(_victime, "vide")));
    }

    [Fact]
    public void Ni_rien_ecrire()
    {
        var piege = DossierEchange();
        Assert.Throws<IOException>(() => DossierDonnees.Ecrire(piege, "écrasé"));
        Assert.Throws<IOException>(() => DossierDonnees.Ajouter(piege, "ajouté"));
        Assert.Equal("intact", File.ReadAllText(Important));
    }

    [Fact]
    public void Une_sauvegarde_ne_se_rend_pas_dans_un_dossier_echange()
    {
        Jonction(Path.Combine(_bac, "photos"), _victime);
        var version = Path.Combine(_bac, "neuve.dll");
        File.WriteAllText(version, "piège");
        var v = new Hygie.Coeur.Sauvegarde.VersionSauvee(version, DateTime.Now, 5, null);
        Assert.Throws<IOException>(() => Hygie.Coeur.Sauvegarde.RetrouverSauvegarde.Rendre(v, Path.Combine(_bac, "photos", "neuve.dll")));
        Assert.Throws<IOException>(() => Hygie.Coeur.Sauvegarde.RetrouverSauvegarde.Rendre(v, Path.Combine(_bac, "photos", "sous", "neuve.dll")));
        Assert.Equal([Important], Directory.GetFileSystemEntries(_victime));
        // Un vrai dossier, lui, la reçoit, et rien de provisoire n'y reste.
        var posee = Hygie.Coeur.Sauvegarde.RetrouverSauvegarde.Rendre(v, Path.Combine(_bac, "vrai", "dossier", "neuve.dll"));
        Assert.Equal([posee], Directory.GetFileSystemEntries(Path.GetDirectoryName(posee)!));
    }

    [Fact]
    public void Ni_ne_s_ecrit_ni_ne_lit_a_travers_une_jonction()
    {
        var pc = Path.Combine(_bac, "Images");
        Directory.CreateDirectory(pc);
        File.WriteAllText(Path.Combine(pc, "neuve.dll"), "piège");
        var disque = Path.Combine(_bac, "disque");
        Directory.CreateDirectory(disque);
        Jonction(Path.Combine(disque, "Images"), _victime);
        Hygie.Coeur.Sauvegarde.BilanSauvegarde Passer() => Hygie.Coeur.Sauvegarde.CopieSauvegarde.Executer(
            Hygie.Coeur.Sauvegarde.CopieSauvegarde.Preparer([pc], disque, CancellationToken.None), DateTime.Now, 30, null, CancellationToken.None);
        Assert.Equal(1, Passer().Laisses);
        Assert.Equal([Important], Directory.GetFileSystemEntries(_victime));
        Directory.Delete(Path.Combine(disque, "Images"));
        Assert.Equal(1, Passer().Nouveaux);
        Assert.Equal(["Images", "Lisez-moi Hygie.txt"], Directory.GetFileSystemEntries(disque).Select(Path.GetFileName).Order());
        // Entre le relevé et la copie, le dossier du PC devient une jonction : le fichier de la victime ne sort pas.
        File.WriteAllText(Path.Combine(pc, "important.dll"), "le mien");
        var plan = Hygie.Coeur.Sauvegarde.CopieSauvegarde.Preparer([pc], disque, CancellationToken.None);
        Directory.Delete(pc, recursive: true);
        Jonction(pc, _victime);
        Assert.Equal(1, Hygie.Coeur.Sauvegarde.CopieSauvegarde.Executer(plan, DateTime.Now, 30, null, CancellationToken.None).Laisses);
        Assert.False(File.Exists(Path.Combine(disque, "Images", "important.dll")));
    }

    [Fact]
    public void Un_second_nom_du_meme_fichier_est_refuse_en_ecriture()
    {
        var second = Path.Combine(_bac, "preferences.json.tmp");
        using (var p = Process.Start(new ProcessStartInfo(OutilsWindows.Chemin("cmd.exe"), $"/d /c mklink /H \"{second}\" \"{Important}\"") { CreateNoWindow = true, RedirectStandardOutput = true })!)
            p.WaitForExit();
        Assert.Throws<IOException>(() => DossierDonnees.Ecrire(second, "écrasé"));
        Assert.Equal("intact", File.ReadAllText(Important));
    }

    [Fact]
    public void Le_travail_ordinaire_passe_toujours()
    {
        var fichier = Path.Combine(_bac, "a", "long nom avec espaces.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(fichier)!);
        DossierDonnees.Ecrire(fichier, "été");
        DossierDonnees.Ajouter(fichier, " et hiver");
        Assert.Equal("été et hiver", File.ReadAllText(fichier));
        DossierDonnees.Ecrire(fichier, "court");
        Assert.Equal("court", File.ReadAllText(fichier));
        File.SetAttributes(fichier, FileAttributes.ReadOnly);
        Assert.True(ExplorateurFichiers.SupprimerFichier(fichier));
        Assert.False(File.Exists(fichier));
        Assert.True(CheminReel.Supprimer(Path.GetDirectoryName(fichier)!, dossier: true));

        File.WriteAllText(fichier = Path.Combine(_bac, "secret.txt"), "secret");
        Assert.True(Broyeur.BroyerFichier(fichier));
        Assert.Equal(["systeme"], Directory.GetFileSystemEntries(_bac).Select(Path.GetFileName));
    }

    [Fact]
    public void Un_dossier_vide_se_retire_et_pas_un_dossier_plein()
    {
        Assert.False(CheminReel.Supprimer(_victime, dossier: true));
        Assert.True(File.Exists(Important));
    }

    [Fact]
    public void Ancre_le_dossier_de_donnees_ne_s_echange_plus()
    {
        var donnees = Path.Combine(_bac, "Hygie");
        DossierDonnees.Ancrer(donnees);
        Assert.ThrowsAny<IOException>(() => Directory.Move(Path.Combine(donnees, "suivi"), Path.Combine(donnees, "ailleurs")));
        Assert.ThrowsAny<IOException>(() => Directory.Move(donnees, donnees + "2"));
        Assert.ThrowsAny<IOException>(() => Directory.Delete(Path.Combine(donnees, "sauvegardes"), recursive: true));
        // Hygie, elle, y travaille comme avant.
        DossierDonnees.Ecrire(Path.Combine(donnees, "suivi", "x.tmp"), "x");
        File.Move(Path.Combine(donnees, "suivi", "x.tmp"), Path.Combine(donnees, "suivi", "x"), overwrite: true);
    }

    [Fact]
    public void Deja_detourne_le_dossier_de_donnees_est_refuse()
    {
        var donnees = Path.Combine(_bac, "Hygie");
        Jonction(donnees, _victime);
        Assert.Throws<IOException>(() => DossierDonnees.Ancrer(donnees));
    }

    /// <summary>Windows ne distingue pas « Path » de « PATH » : la valeur ne doit pas partir sans copie.</summary>
    [Fact]
    public void Une_valeur_nommee_dans_une_autre_casse_est_sauvegardee()
    {
        _cle.SetValue("Path", "C:\\Outils");
        var fichier = Sauvegardes.Exporter([(Registry.CurrentUser, _cheminCle, "PATH")], "essai");
        Assert.Contains("Outils", File.ReadAllText(fichier));
    }

    private FichierSauvegarde Ecrite(string contenu, string nom = "x-20261217-101112-131.reg")
    {
        Directory.CreateDirectory(Sauvegardes.Dossier);
        File.WriteAllText(Path.Combine(Sauvegardes.Dossier, nom), contenu, Encoding.Unicode);
        return Assert.Single(Restauration.Lister());
    }

    private const string Entete = "Windows Registry Editor Version 5.00\r\n\r\n";

    [Theory]
    [InlineData("[HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n")]
    [InlineData("[HKEY_CURRENT_USER\\Software\\A]\r\n\"a\"=\"b\"\r\n\r\n[HKEY_LOCAL_MACHINE\\SOFTWARE\\X] ; caché\r\n")]
    [InlineData("[HKEY_CURRENT_USER\\Software\\A]\r\n  [HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n")]
    [InlineData("[HKEY_CURRENT_USER\\Software\\A]\r\n[-HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n")]
    [InlineData("[HKEY_CURRENT_USER\\Software\\Policies\\Microsoft]\r\n")]
    [InlineData("[HKEY_CURRENT_USERS\\X]\r\n")]
    public async Task Une_sauvegarde_fabriquee_ne_se_restaure_pas_sans_qu_on_la_lise(string contenu)
    {
        var s = Ecrite(Entete + contenu);
        Assert.True(s.NecessiteAdmin);
        Assert.True(s.Douteuse);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Restauration.RestaurerAsync(s));
    }

    [Fact]
    public async Task Le_sceau_tombe_des_qu_un_octet_change()
    {
        Directory.CreateDirectory(Sauvegardes.Dossier);
        var fichier = Path.Combine(Sauvegardes.Dossier, "x-20261217-101112-131.reg");
        DossierDonnees.EcrireSauvegarde(fichier, Entete + "[HKEY_LOCAL_MACHINE\\SOFTWARE\\X]\r\n");
        var s = Assert.Single(Restauration.Lister());
        Assert.True(s.Scellee);
        Assert.False(s.Douteuse);

        File.AppendAllText(fichier, "[HKEY_LOCAL_MACHINE\\SOFTWARE\\Y]\r\n", new UnicodeEncoding(false, false));
        Assert.True(Assert.Single(Restauration.Lister()).Douteuse);
        // Changé après l'affichage : ce que l'utilisateur a lu n'est plus ce qui serait restauré.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Restauration.RestaurerAsync(s, accepteDouteuse: true));
        File.Delete(fichier);
        Sceaux.Ranger(Sauvegardes.Dossier);
        using var sceaux = _cle.OpenSubKey(@"SOFTWARE\Hygie\Sceaux")!;
        Assert.Empty(sceaux.GetValueNames());
    }

    [Fact]
    public void Une_tache_sans_sceau_montre_ce_qu_elle_lancerait()
    {
        var s = Ecrite("<Task><RegistrationInfo><URI>\\T</URI></RegistrationInfo><Principals><Principal><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
            + "<Actions><Exec><Command>C:\\mal.exe</Command><Arguments>/x</Arguments></Exec></Actions></Task>", "tache-T-20261217-101112-131.xml");
        Assert.Equal(["C:\\mal.exe /x", "avec les droits d'administrateur"], s.Detail);
        Assert.False(s.Scellee);
    }

    [Fact]
    public void Annuler_un_reglage_n_ecrit_que_dans_ses_propres_valeurs()
    {
        using var utilisateur = _cle.CreateSubKey("U");
        using var machine = _cle.CreateSubKey("M");
        var fichier = Path.Combine(_bac, "reglages.json");
        var reglage = CatalogueReglages.Tous.First(r => r.Id == "tel-minimum");
        var sienne = reglage.Valeurs[0];
        File.WriteAllText(fichier, JsonSerializer.Serialize(new Dictionary<string, List<ValeurAvant>>
        {
            [reglage.Id] = [new(true, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "Mal", @"C:\mal.exe", false), new(true, sienne.Cle, sienne.Nom, "3", true)],
        }));
        new GestionnaireReglages(new SourcesRegistre(utilisateur, machine), fichier).Annuler(reglage);
        Assert.Null(machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"));
        using var ecrite = machine.OpenSubKey(sienne.Cle)!;
        Assert.Equal(3, ecrite.GetValue(sienne.Nom));
    }

    [Fact]
    public void Finir_une_session_de_jeu_ne_touche_qu_aux_dates_de_la_pause()
    {
        using var utilisateur = _cle.CreateSubKey("U");
        using var machine = _cle.CreateSubKey("M");
        var fichier = Path.Combine(_bac, "session-jeu.json");
        var bientot = DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");
        File.WriteAllText(fichier, JsonSerializer.Serialize(new EtatSession
        {
            Debut = DateTime.Now,
            MisesAJour = new() { ["PauseUpdatesStartTime"] = bientot, ["PauseUpdatesExpiryTime"] = "2099-01-01T00:00:00Z", ["Autre"] = bientot },
        }));
        Assert.Empty(new SessionDeJeu(new SourcesRegistre(utilisateur, machine), fichier).Terminer((_, _) => { }));
        using var cle = machine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings")!;
        Assert.Equal(["PauseUpdatesStartTime"], cle.GetValueNames());
    }

    [Theory]
    [InlineData("Mozilla.Firefox.fr", true)]
    [InlineData("Notepad++.Notepad++", true)]
    [InlineData("Microsoft.VCRedist.2015+.x64", true)]
    [InlineData("x\" --manifest \"C:\\mal.yaml", false)]
    [InlineData("--all", false)]
    [InlineData("a b", false)]
    [InlineData("", false)]
    public void Un_identifiant_winget_ne_porte_pas_d_option(string id, bool bon)
    {
        if (bon)
            Assert.Equal(id, MisesAJour.Verifie(id));
        else
            Assert.Throws<InvalidOperationException>(() => MisesAJour.Verifie(id));
    }

    [Fact]
    public void Sait_quel_programme_peut_etre_remplace_sans_administrateur()
    {
        Assert.True(Emplacement.EstProtege(OutilsWindows.Chemin("msiexec.exe")));
        Assert.True(Emplacement.EstProtege(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe")));
        Assert.False(Emplacement.EstProtege(Important));
        Assert.False(Emplacement.EstProtege(Path.Combine(_bac, "absent.exe")));
        Assert.True(Emplacement.AccueilleDesFichiers(_bac));
        Assert.False(Emplacement.AccueilleDesFichiers(Environment.SystemDirectory));
        // Windows garde l'un hors de portée, mais la commande de l'autre est écrite dans le registre de l'utilisateur.
        Assert.True(InventaireProgrammes.AuxDroitsDHygie(PorteeInstallation.Machine, OutilsWindows.Chemin("msiexec.exe")));
        Assert.False(InventaireProgrammes.AuxDroitsDHygie(PorteeInstallation.Utilisateur, OutilsWindows.Chemin("msiexec.exe")));
        Assert.False(InventaireProgrammes.AuxDroitsDHygie(PorteeInstallation.Machine, Important));
    }

    [Fact]
    public void Les_variables_piegees_s_en_vont_et_windows_reprend_sa_place()
    {
        var corrections = VariablesPiegees.Corriger(["CORECLR_ENABLE_PROFILING", "Path", "COR_PROFILER", "HYGIE_DONNEES", "windir"]).ToDictionary(c => c.Nom, c => c.Valeur);
        Assert.Null(corrections["CORECLR_ENABLE_PROFILING"]);
        Assert.Null(corrections["COR_PROFILER"]);
        Assert.Null(corrections["HYGIE_DONNEES"]);
        Assert.False(corrections.ContainsKey("Path"));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.Windows), corrections["windir"]);
    }

    /// <summary>L'installateur en administrateur lance Hygie sans passer par le lanceur : à lui de retirer ces variables, avant tout le reste.</summary>
    [Fact]
    public void L_installateur_retire_les_variables_piegees_avant_de_lancer_quoi_que_ce_soit()
    {
        var dossier = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dossier, "Hygie.slnx")))
            dossier = Path.GetDirectoryName(dossier)!;
        var source = File.ReadAllText(Path.Combine(dossier, "src", "Hygie.Installateur", "Programme.cs"));
        var entree = source[source.IndexOf("static int Main(", StringComparison.Ordinal)..];
        var retrait = entree.IndexOf("in VariablesPiegees.Corriger(", StringComparison.Ordinal);
        Assert.True(retrait > 0);
        Assert.True(retrait < entree.IndexOf("Etapes.", StringComparison.Ordinal));
        Assert.True(retrait < entree.IndexOf("new Fenetre(", StringComparison.Ordinal));
    }

    /// <summary>Un outil lancé par son seul nom se cherche d'abord dans le registre de l'utilisateur.</summary>
    [Fact]
    public void Aucun_programme_ne_se_lance_en_administrateur_par_son_seul_nom()
    {
        var fautes = Directory.EnumerateFiles(Path.Combine(Racine(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"))
            .SelectMany(f => File.ReadLines(f).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"ProcessStartInfo\(""[^""\\]+\.exe""|Process\.Start\("""))
                .Select(l => $"{Path.GetFileName(f)} : {l.Trim()}"));
        Assert.Empty(fautes);

        static string Racine()
        {
            var dossier = AppContext.BaseDirectory;
            while (!File.Exists(Path.Combine(dossier, "Hygie.slnx")))
                dossier = Path.GetDirectoryName(dossier)!;
            return dossier;
        }
    }
}
