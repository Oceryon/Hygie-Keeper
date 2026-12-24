using System.Diagnostics;
using Microsoft.Win32;
using Hygie.Coeur.Confidentialite;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Protection;
using Hygie.Coeur.Registre;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>
/// Défauts trouvés à la revue complète du 15/12/2026. Chaque essai de ce fichier n'utilise que ce qui
/// existait en v1.9.0, où il échoue : c'est ce qui montre qu'il vérifie quelque chose.
/// </summary>
[Collection("Sauvegardes")]
public sealed class RevueTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _cheminCle = @"Software\Hygie.Tests\" + Guid.NewGuid().ToString("N");
    private readonly RegistryKey _utilisateur;
    private readonly RegistryKey _machine;
    private readonly string _anciennesSauvegardes = Sauvegardes.Dossier;
    private readonly string _anciennesPreferences = Preferences.Fichier;
    private readonly string _anciennesExclusions = Exclusions.Fichier;

    public RevueTests()
    {
        Directory.CreateDirectory(_bac);
        _utilisateur = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\U");
        _machine = Registry.CurrentUser.CreateSubKey(_cheminCle + @"\M");
        Sauvegardes.Dossier = Path.Combine(_bac, "sauvegardes");
        Preferences.Fichier = Path.Combine(_bac, "preferences.json");
        Exclusions.Fichier = Path.Combine(_bac, "exclusions.txt");
    }

    public void Dispose()
    {
        Sauvegardes.Dossier = _anciennesSauvegardes;
        Preferences.Fichier = _anciennesPreferences;
        Exclusions.Fichier = _anciennesExclusions;
        _utilisateur.Dispose();
        _machine.Dispose();
        Registry.CurrentUser.DeleteSubKeyTree(_cheminCle, throwOnMissingSubKey: false);
        foreach (var d in Directory.GetDirectories(_bac))
            if (GestionnaireProtection.EstVerrouille(d))
                GestionnaireProtection.Verrouiller(d, false);
        // Windows et l'antivirus gardent un instant le fichier d'un programme qui vient de s'arrêter.
        for (int essai = 1; ; essai++)
            try
            {
                Directory.Delete(_bac, recursive: true);
                return;
            }
            catch (Exception e) when (essai < 30 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(100); }
    }

    private string Dossier(string relatif) => Directory.CreateDirectory(Path.Combine(_bac, relatif)).FullName;

    private string Fichier(string relatif, string contenu = "contenu")
    {
        var chemin = Path.Combine(_bac, relatif);
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        return chemin;
    }

    private static void LienPhysique(string nouveau, string existant)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /H \"{nouveau}\" \"{existant}\"")
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
        })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private static string LettreLibre() =>
        Enumerable.Range('D', 23).Select(c => (char)c).Except(DriveInfo.GetDrives().Select(d => d.Name[0])).Last() + @":\";

    // --- Broyeur ---

    [Fact]
    public void Le_broyeur_refuse_un_dossier_qui_contient_un_dossier_personnel()
    {
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.False(Broyeur.EstAutorise(Path.GetDirectoryName(profil)!));
        Assert.False(Broyeur.EstAutorise(Path.Combine(profil, "AppData")));
        Assert.False(Broyeur.EstAutorise(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles)));
        Assert.True(Broyeur.EstAutorise(Path.Combine(profil, "Documents", "un dossier")));
    }

    [Fact]
    public void Le_broyeur_epargne_un_contenu_qui_porte_un_autre_nom()
    {
        var garde = Fichier(@"photos\original.txt", "à garder");
        Dossier("a-broyer");
        LienPhysique(Path.Combine(_bac, "a-broyer", "lien.txt"), garde);
        var seul = Fichier(@"a-broyer\seul.txt");

        var bilan = Broyeur.Broyer([Path.Combine(_bac, "a-broyer")], null, CancellationToken.None);

        Assert.Equal("à garder", File.ReadAllText(garde));
        Assert.Equal(1, bilan.Broyes);
        Assert.False(File.Exists(seul));
    }

    [Fact]
    public void Un_sous_dossier_refuse_n_arrete_pas_le_broyage()
    {
        Fichier(@"a\x.txt");
        var interdit = Dossier(@"a\interdit");
        var suivant = Fichier(@"b\y.txt");
        GestionnaireProtection.Verrouiller(interdit, true);
        try
        {
            var bilan = Broyeur.Broyer([Path.Combine(_bac, "a"), Path.Combine(_bac, "b")], null, CancellationToken.None);
            Assert.Equal(2, bilan.Broyes);
            Assert.False(File.Exists(suivant));
        }
        finally { GestionnaireProtection.Verrouiller(interdit, false); }
    }

    // --- Nettoyage ---

    private static CategorieDossiers Temporaires(string racine) =>
        new("t", "T", "", "g", () => [new CibleDossier(racine, AgeMinimal: TimeSpan.FromDays(1))]);

    [Fact]
    public void Un_vieux_fichier_qui_vient_d_arriver_est_recent()
    {
        var extrait = Fichier(@"temp\extrait.dll");
        File.SetLastWriteTimeUtc(extrait, DateTime.UtcNow.AddYears(-2));
        Assert.Equal(0, Temporaires(Path.Combine(_bac, "temp")).Analyser(CancellationToken.None).Nombre);
    }

    [Fact]
    public void Un_dossier_vide_recent_ou_exclu_reste()
    {
        var racine = Dossier("temp");
        var recent = Dossier(@"temp\installation");
        var exclu = Dossier(@"temp\exclu\sous");
        var vieux = Dossier(@"temp\vieux");
        foreach (var d in new[] { exclu, Path.GetDirectoryName(exclu)!, vieux })
            Directory.SetCreationTimeUtc(d, DateTime.UtcNow.AddDays(-9));
        Exclusions.Ajouter(Path.Combine(racine, "exclu"));

        var categorie = Temporaires(racine);
        categorie.Nettoyer(categorie.Analyser(CancellationToken.None), null, CancellationToken.None);

        Assert.True(Directory.Exists(recent));
        Assert.True(Directory.Exists(exclu));
        Assert.False(Directory.Exists(vieux));
    }

    [Fact]
    public void Exclure_un_lecteur_entier_exclut_son_contenu()
    {
        Exclusions.Ajouter(Path.GetPathRoot(_bac)!);
        Assert.True(Exclusions.Contient(Path.Combine(_bac, "a.txt")));
    }

    [Fact]
    public void Un_nettoyage_annule_rend_son_bilan_partiel()
    {
        Fichier(@"cache\a.tmp");
        var categorie = new CategorieDossiers("c", "C", "", "g", () => [new CibleDossier(Path.Combine(_bac, "cache"))]);
        var bilan = categorie.Nettoyer(categorie.Analyser(CancellationToken.None), null, new CancellationToken(canceled: true));
        Assert.Equal(0, bilan.Supprimes);
    }

    [Fact]
    public void La_corbeille_videe_et_les_historiques_effaces_comptent_comme_supprimes()
    {
        using (var journal = JournalNettoyage.Ouvrir(_bac))
        {
            journal.Ecrire("vidée\t2048\tcorbeille (3 éléments)");
            journal.Ecrire("effacé\t0\tHKEY_CURRENT_USER\\RunMRU\\a");
            journal.Ecrire("ignoré\t1\tC:\\x");
        }
        var resume = Assert.Single(LectureJournaux.Lister(_bac));
        Assert.Equal((2, 1, 2048L), (resume.Supprimes, resume.Ignores, resume.Octets));
    }

    // --- Programmes et démarrage ---

    private void Programme(RegistryKey racine, string id, string nom, string? dossier = null, string? version = null)
    {
        using var cle = racine.CreateSubKey($@"{InventaireProgrammes.Desinstallation}\{id}");
        cle.SetValue("DisplayName", nom);
        cle.SetValue("UninstallString", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        if (dossier is not null)
            cle.SetValue("InstallLocation", dossier);
        if (version is not null)
            cle.SetValue("DisplayVersion", version);
    }

    private static ProgrammeInstalle Disparu(string nom, string id, string? dossier = null) =>
        new(nom, null, null, null, null, dossier, @"C:\Disparu\x.exe", PorteeInstallation.Utilisateur, $@"{InventaireProgrammes.Desinstallation}\{id}");

    [Fact]
    public void Les_restes_epargnent_la_meme_application_installee_pour_tous()
    {
        var installe = Dossier(@"pf\Éditeur\Outil");
        Programme(_machine, "Outil", "Autre libellé", installe);
        var recherche = new RechercheRestes(new InventaireProgrammes(new SourcesProgrammes(_utilisateur, _machine)), [Dossier("pf")]);
        Assert.Empty(recherche.Chercher(Disparu("Programme perso", "Outil", installe)));
    }

    [Fact]
    public void Les_restes_epargnent_une_autre_version_encore_installee()
    {
        var commun = Dossier(@"appdata\Outil Pro");
        var propre = Dossier(@"appdata\Outil Pro 2.1");
        Programme(_machine, "Outil23", "Outil Pro 2.3");
        var recherche = new RechercheRestes(new InventaireProgrammes(new SourcesProgrammes(_utilisateur, _machine)), [Dossier("appdata")]);

        var restes = recherche.Chercher(Disparu("Outil Pro 2.1", "Outil21")).Select(r => r.Chemin).ToList();

        Assert.Contains(propre, restes);
        Assert.DoesNotContain(commun, restes);
    }

    [Fact]
    public void Un_dossier_personnel_n_est_jamais_un_reste()
    {
        var recherche = new RechercheRestes(new InventaireProgrammes(new SourcesProgrammes(_utilisateur, _machine)), [Dossier("pf")]);
        var profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var d in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Path.Combine(profil, "Downloads"),
                     Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), Path.Combine(profil, "AppData"),
                     Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
                 }.Where(Directory.Exists))
            Assert.False(recherche.EstDossierSur(d), d);
    }

    [Fact]
    public void Un_programme_sur_un_lecteur_debranche_n_est_pas_orphelin()
    {
        using (var run = _utilisateur.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            run.SetValue("Externe", $"\"{LettreLibre()}Outils\\veille.exe\"");
        var demarrage = new GestionnaireDemarrage(new SourcesDemarrage(_utilisateur, _machine, Dossier("du"), Dossier("dc")));
        Assert.False(Assert.Single(demarrage.Lister()).CibleIntrouvable);
        Assert.True((Disparu("Externe", "e") with { CommandeDesinstallation = LettreLibre() + @"Outils\unins000.exe" }).DesinstallateurPresent);
    }

    [Fact]
    public void Une_commande_sans_extension_trouve_son_exe()
    {
        var exe = Fichier(@"Mes outils\veille.exe");
        var commande = Path.ChangeExtension(exe, null) + " /discret";
        Assert.Equal(exe, LigneCommande.Executable(commande));
        Assert.Equal((exe, "/discret"), InventaireProgrammes.Decouper(commande));
    }

    [Fact]
    public void Les_arguments_survivent_aux_variables()
    {
        var (exe, arguments) = InventaireProgrammes.Decouper("\"%windir%\\notepad.exe\" /S /x");
        Assert.EndsWith("notepad.exe", exe);
        Assert.Equal("/S /x", arguments);
    }

    // --- Dossiers protégés ---

    private static ChiffrementEfs Efs(Func<bool> cle) => new(_ => { }, _ => { }, _ => false, cle);

    private GestionnaireProtection Protection(ChiffrementEfs? efs = null)
    {
        var g = new GestionnaireProtection(Path.Combine(_bac, "etat.json"), efs);
        g.DefinirMotDePasse("cheval-batterie");
        return g;
    }

    [Fact]
    public void Un_dossier_qui_ne_peut_pas_etre_note_n_est_pas_verrouille()
    {
        var secret = Dossier("secret");
        var g = Protection();
        using (new FileStream(Path.Combine(_bac, "etat.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => g.Proteger(secret, true, true));
        Assert.False(GestionnaireProtection.EstVerrouille(secret));
        Assert.Empty(g.Dossiers);
    }

    [Fact]
    public void Refermer_verrouille_meme_si_le_chiffrement_est_refuse()
    {
        bool cle = true;
        var secret = Dossier("secret");
        var g = Protection(Efs(() => cle));
        g.Proteger(secret, masquer: true, verrouiller: true, chiffrer: true);
        var dossier = Assert.Single(g.Dossiers);
        g.Ouvrir(dossier);
        cle = false;

        Assert.Throws<InvalidOperationException>(() => g.Refermer(dossier));

        Assert.True(GestionnaireProtection.EstVerrouille(secret));
        Assert.True(new DirectoryInfo(secret).Attributes.HasFlag(FileAttributes.Hidden));
        cle = true;
        g.Ouvrir(dossier);
    }

    [Fact]
    public void Un_dossier_disparu_se_retire_de_la_liste()
    {
        var secret = Dossier("secret");
        var g = Protection();
        g.Proteger(secret, true, false);
        Directory.Delete(secret);
        g.Retirer(Assert.Single(g.Dossiers));
        Assert.Empty(g.Dossiers);
    }

    // --- Préférences ---

    [Fact]
    public void Un_fichier_occupe_n_efface_pas_les_preferences()
    {
        Preferences.Modifier(p => p.ProgrammesSession.Add(@"C:\a.exe"));
        using (new FileStream(Preferences.Fichier, FileMode.Open, FileAccess.Read, FileShare.Delete))
            Assert.ThrowsAny<IOException>(() => Preferences.Modifier(p => p.SeuilDisque = 5));
        Assert.Equal([@"C:\a.exe"], Preferences.Lire().ProgrammesSession);
    }

    [Fact]
    public void Des_preferences_abimees_sont_mises_de_cote()
    {
        File.WriteAllText(Preferences.Fichier, "{ abîmé");
        Preferences.Modifier(p => p.SeuilDisque = 5);
        Assert.Equal(5, Preferences.Lire().SeuilDisque);
        Assert.Equal("{ abîmé", File.ReadAllText(Assert.Single(Directory.GetFiles(_bac, "*.abime"))));
    }

    // --- Espace disque ---

    [Fact]
    public void Deux_noms_d_un_meme_fichier_ne_sont_pas_des_doublons()
    {
        var a = Fichier(@"x\a.bin", new string('a', 5000));
        Dossier("y");
        LienPhysique(Path.Combine(_bac, "y", "a.bin"), a);
        Assert.Empty(AnalyseEspace.ChercherDoublons(_bac, 1000, null, CancellationToken.None));
    }

    // --- Sauvegardes .reg ---

    [Fact]
    public async Task Les_types_rares_du_registre_reviennent_a_l_identique()
    {
        var chemin = _cheminCle + @"\Logiciel";
        using (var cle = Registry.CurrentUser.CreateSubKey(chemin))
        {
            cle.SetValue("Vide", Array.Empty<byte>(), RegistryValueKind.None);
            cle.SetValue("Sans type", new byte[] { 1, 2 }, RegistryValueKind.None);
            cle.SetValue("Lignes", "une\r\ndeux");
            cle.SetValue("Liste vide", Array.Empty<string>(), RegistryValueKind.MultiString);
            cle.SetValue("Grand", -5L, RegistryValueKind.QWord);
        }
        Sauvegardes.ExporterCle(Registry.CurrentUser, chemin, "types");
        Registry.CurrentUser.DeleteSubKeyTree(chemin);
        Assert.True(await Restauration.RestaurerAsync(Assert.Single(Restauration.Lister())));

        using var revenue = Registry.CurrentUser.OpenSubKey(chemin)!;
        Assert.Equal(RegistryValueKind.None, revenue.GetValueKind("Vide"));
        Assert.Equal(RegistryValueKind.None, revenue.GetValueKind("Sans type"));
        Assert.Equal(new byte[] { 1, 2 }, revenue.GetValue("Sans type"));
        Assert.Equal("une\r\ndeux", revenue.GetValue("Lignes"));
        Assert.Empty((string[])revenue.GetValue("Liste vide")!);
        Assert.Equal(-5L, revenue.GetValue("Grand"));
    }

    // --- Session de jeu ---

    /// <summary>Un programme sans fenêtre : prié de se fermer, il reste ouvert, comme ceux qui se rangent près de l'horloge.</summary>
    private static Process Lancer(string exe) =>
        Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;

    private string Copie(string dossier)
    {
        var exe = Path.Combine(Dossier(dossier), "hygie-essai.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe);
        return exe;
    }

    private SessionDeJeu Session() => new(new SourcesRegistre(_utilisateur, _machine), Path.Combine(_bac, "session.json"));

    [Fact]
    public void Un_programme_qui_se_ferme_tard_est_rouvert_a_la_fin()
    {
        var exe = Copie("jeu");
        using var p = Lancer(exe);
        var session = Session();
        try { Assert.Single(session.Commencer([exe], false, false, TimeSpan.FromMilliseconds(300))); }
        finally
        {
            p.Kill();
            p.WaitForExit();
        }
        var rouverts = new List<string>();
        session.Terminer((chemin, _) => rouverts.Add(chemin));
        Assert.Equal([exe], rouverts);
    }

    [Fact]
    public void Un_homonyme_d_un_autre_dossier_n_est_pas_le_programme_choisi()
    {
        var choisi = Copie("choisi");
        using var autre = Lancer(Copie("autre"));
        var session = Session();
        try { Assert.Empty(session.Commencer([choisi], false, false, TimeSpan.FromMilliseconds(300))); }
        finally
        {
            session.Terminer((_, _) => { });
            autre.Kill();
            autre.WaitForExit();
        }
    }
}
