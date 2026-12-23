using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Programmes;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

[Collection("Sauvegardes")]
public sealed class CarnetPcTests : IDisposable
{
    private readonly string _racine = Directory.CreateTempSubdirectory("hygie-carnet-").FullName;

    public void Dispose() => Directory.Delete(_racine, recursive: true);

    private const string ListeWinget = """

           -
        Nom                          ID                                     Version    Disponible Source
        --------------------------------------------------------------------------------------------------
        "Téléphone"                  MSIX\Microsoft.YourPhone_1.1.0.0       1.1.0.0
        7-Zip 26.06 (x64)            7zip.7zip                              26.06                 winget
        AMD Chipset Software         ARP\Machine\X86\AMD_Chipset            8.11.26
        Atelier (préversion)         Exemple.AtelierAuNomBeaucoupTropLongP… 1.0        1.1        winget
        Firefox                      Mozilla.Firefox.fr                     152.0      153.0      winget
        Spotify                      9NCBCSZSJRSB                           1.3                   msstore
        """;

    /// <summary>Un fil de fenêtre occupé à attendre : ce qu'on lui confie n'est jamais fait.</summary>
    private sealed class FilOccupe : SynchronizationContext
    {
        public override void Post(SendOrPostCallback suite, object? etat) { }
    }

    /// <summary>Le premier passage planifié sur un Windows jetable ne finissait jamais.</summary>
    [Fact]
    public void Le_carnet_ne_bloque_pas_le_fil_de_la_fenetre()
    {
        async Task<IReadOnlyList<LogicielCarnet>> Lister(CancellationToken jeton)
        {
            await Task.Delay(20, jeton);
            return [new("7-Zip", "7zip.7zip", "26.06", "winget")];
        }
        var fil = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new FilOccupe());
            CarnetPc.TenirAJour(_racine, [_racine], DateTime.Now, default, Lister);
        }) { IsBackground = true };
        fil.Start();
        Assert.True(fil.Join(TimeSpan.FromSeconds(20)), "Le passage attend une réponse qui ne peut pas venir.");
        Assert.Single(CarnetPc.Lire(Path.Combine(_racine, CarnetPc.Fichier))!.Logiciels);
    }

    [Fact]
    public async Task Winget_bloque_ne_retient_pas_la_sauvegarde()
    {
        async Task<IReadOnlyList<LogicielCarnet>> Bloque(CancellationToken jeton)
        {
            await Task.Delay(Timeout.Infinite, jeton);
            return [];
        }
        var carnet = await CarnetPc.ReleverAsync([_racine], DateTime.Now, Bloque, TimeSpan.FromMilliseconds(50), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Empty(carnet.Logiciels);
        Assert.Single(carnet.Dossiers);

        // Une sauvegarde arrêtée par l'utilisateur, elle, s'arrête vraiment.
        using var arret = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CarnetPc.ReleverAsync([_racine], DateTime.Now, Bloque, TimeSpan.FromMinutes(5), arret.Token).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public void La_liste_de_winget_garde_ce_qui_se_reinstalle_et_nomme_le_reste()
    {
        var liste = MisesAJour.AnalyserInstalles(ListeWinget);

        Assert.Equal(["7zip.7zip", "Mozilla.Firefox.fr", "9NCBCSZSJRSB"], liste.Where(l => l.Id.Length > 0).Select(l => l.Id));
        Assert.Equal("msstore", liste.Single(l => l.Nom == "Spotify").Source);
        // Un logiciel sans source se nomme, une application livrée avec Windows non ; un identifiant tronqué ne s'invente pas.
        Assert.Equal(["AMD Chipset Software"], liste.Where(l => l.Id.Length == 0).Select(l => l.Nom));
    }

    [Theory]
    [InlineData("7zip.7zip --override \"/x\"", "winget")]
    [InlineData("7zip.7zip", "http://ailleurs")]
    public async Task Un_carnet_trafique_ne_glisse_rien_dans_la_commande(string id, string source) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => MisesAJour.InstallerAsync(id, source));

    [Fact]
    public void Le_carnet_s_ecrit_et_se_relit()
    {
        var fichier = Path.Combine(_racine, "sous", CarnetPc.Fichier);
        CarnetPc.Ecrire(new() { Machine = "ANCIEN", Date = new(2026, 12, 23), Logiciels = [new("Éditeur", "A.B", "1", "winget")], Reglages = ["pub-menu"] }, fichier);

        var lu = CarnetPc.Lire(fichier)!;
        Assert.Equal(("ANCIEN", "Éditeur", "pub-menu"), (lu.Machine, lu.Logiciels.Single().Nom, lu.Reglages.Single()));
        File.WriteAllText(fichier, "{ pas du json");
        Assert.Null(CarnetPc.Lire(fichier));
        File.WriteAllText(fichier, "{}");
        Assert.Null(CarnetPc.Lire(fichier));
    }

    [Fact]
    public void Les_dossiers_suivent_leur_proprietaire_d_un_compte_a_l_autre()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.Equal(@"{MyDocuments}\Roman", ReperesDossiers.Ecrire(Path.Combine(documents, "Roman")));
        Assert.Equal(Path.Combine(documents, "Roman"), ReperesDossiers.Lire(@"{MyDocuments}\Roman"));
        // Le repère annonce Documents : on n'en sort pas.
        Assert.Null(ReperesDossiers.Lire(@"{MyDocuments}\..\..\..\Windows"));
        Assert.Null(ReperesDossiers.Lire(@"relatif\ici"));
    }

    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"{UserProfile}\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup")]
    [InlineData(@"C:\ProgramData")]
    public void Un_carnet_trafique_ne_fait_pas_ecrire_chez_Windows(string chemin)
    {
        var copie = Directory.CreateDirectory(Path.Combine(_racine, "Piège")).FullName;
        var place = RepriseFichiers.Dossiers(new("ANCIEN", _racine, new() { Machine = "ANCIEN", Dossiers = [new("Piège", chemin)] })).Single();

        Assert.Equal(copie, place.Source);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Repris de ANCIEN", "Piège"), place.Cible);
    }

    [Fact]
    public void Rendre_ne_remplace_rien_et_reprend_ou_il_en_etait()
    {
        var copie = Directory.CreateDirectory(Path.Combine(_racine, "disque", "Documents", "Roman")).Parent!.FullName;
        File.WriteAllText(Path.Combine(copie, "Roman", "un.txt"), "copie");
        File.WriteAllText(Path.Combine(copie, "deux.txt"), "copie");
        File.WriteAllText(Path.Combine(copie, "reste" + DossierTenu.Partiel), "à moitié");
        var pc = Directory.CreateDirectory(Path.Combine(_racine, "pc")).FullName;
        File.WriteAllText(Path.Combine(pc, "deux.txt"), "plus récent");
        DossierARendre dossier = new(copie, pc);

        var plan = RepriseFichiers.Preparer([dossier], CancellationToken.None);
        var bilan = RepriseFichiers.Executer(plan, null, CancellationToken.None);

        Assert.Equal((1, 1), (bilan.Rendus, plan.DejaLa));
        Assert.Equal("copie", File.ReadAllText(Path.Combine(pc, "Roman", "un.txt")));
        Assert.Equal("plus récent", File.ReadAllText(Path.Combine(pc, "deux.txt")));
        Assert.Empty(RepriseFichiers.Preparer([dossier], CancellationToken.None).Fichiers);
    }

    [Fact]
    public void Les_anciennes_versions_ne_sont_pas_un_dossier_a_rendre()
    {
        Directory.CreateDirectory(Path.Combine(_racine, CopieSauvegarde.DossierVersions));
        Directory.CreateDirectory(Path.Combine(_racine, "Documents"));
        Assert.Equal(["Documents"], RepriseFichiers.Dossiers(new("ANCIEN", _racine, null)).Select(d => d.Nom));
        Assert.Equal(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), RepriseFichiers.Dossiers(new("ANCIEN", _racine, null)).Single(d => d.Nom == "Documents").Cible, ignoreCase: true);
    }

    [Fact]
    public void Les_autres_pc_passent_devant()
    {
        foreach (var pc in new[] { Environment.MachineName, "AUTRE" })
            Directory.CreateDirectory(Path.Combine(_racine, "Hygie-Sauvegarde", pc));
        Assert.Equal(["AUTRE", Environment.MachineName], CarnetPc.Chercher([_racine]).Select(s => s.Machine));
    }

    [Fact]
    public void Les_preferences_portables_existent_et_laissent_au_pc_ce_qui_est_a_lui()
    {
        Assert.All(CarnetPc.Portables, n => Assert.NotNull(typeof(Preferences).GetProperty(n)));
        var json = CarnetPc.PreferencesPortables(new() { SeuilDisque = 7, Sauvegarde = new() { Volume = "ici" }, SecuriteEcartee = { ["x"] = new(2026, 12, 23) } });
        Assert.Equal(7, (int)json[nameof(Preferences.SeuilDisque)]!);
        Assert.False(json.ContainsKey(nameof(Preferences.Sauvegarde)));
        Assert.False(json.ContainsKey(nameof(Preferences.SecuriteEcartee)));
    }

    [Fact]
    public void Reprendre_les_reglages_ignore_ce_qui_n_est_pas_portable()
    {
        var avant = Preferences.Fichier;
        var exclusions = Hygie.Coeur.Nettoyage.Exclusions.Fichier;
        try
        {
            Preferences.Fichier = Path.Combine(_racine, "preferences.json");
            Hygie.Coeur.Nettoyage.Exclusions.Fichier = Path.Combine(_racine, "exclusions.txt");
            Preferences.Modifier(p => (p.SeuilDisque, p.Sauvegarde) = (10, new() { Volume = "le mien" }));
            var json = CarnetPc.PreferencesPortables(new() { SeuilDisque = 400 });
            json[nameof(Preferences.Sauvegarde)] = new System.Text.Json.Nodes.JsonObject { ["Volume"] = "le sien" };

            CarnetPc.ReprendreHygie(new() { Machine = "ANCIEN", Hygie = json, Exclusions = [@"{MyDocuments}\Secret"] });

            Assert.Equal((50, "le mien"), (Preferences.Lire().SeuilDisque, Preferences.Lire().Sauvegarde!.Volume));
            Assert.EndsWith(@"\Secret", Hygie.Coeur.Nettoyage.Exclusions.Lister().Single());
        }
        finally
        {
            Preferences.Fichier = avant;
            Hygie.Coeur.Nettoyage.Exclusions.Fichier = exclusions;
        }
    }

    [Fact]
    public void Un_essai_prend_des_genres_differents_et_les_rend_identiques()
    {
        var documents = Directory.CreateDirectory(Path.Combine(_racine, "disque", "Documents")).FullName;
        foreach (var nom in new[] { "a.jpg", "b.jpg", "c.jpg", "d.jpg", "e.jpg", "f.pdf", "g.txt", "programme.exe" })
            File.WriteAllText(Path.Combine(documents, nom), new string('x', 2000));

        var choisis = EssaiRestauration.Choisir(Path.Combine(_racine, "disque"), new Random(1), CancellationToken.None);
        Assert.Equal(EssaiRestauration.Nombre, choisis.Count);
        Assert.Contains(choisis, f => f.Name == "f.pdf");
        Assert.Contains(choisis, f => f.Name == "g.txt");
        Assert.DoesNotContain(choisis, f => f.Name == "programme.exe");

        var rendu = EssaiRestauration.Rendre(choisis, Path.Combine(_racine, "essai"), CancellationToken.None);
        Assert.Equal((5, 0), (rendu.Fichiers.Count, rendu.Fautes.Count));
        Assert.All(rendu.Fichiers, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public void L_essai_annuel_se_rappelle_au_bout_d_un_an()
    {
        var jour = new DateTime(2026, 12, 23);
        ReglageSauvegarde r = new() { Volume = "v", Dossiers = ["d"], Description = "le disque E:", Choisie = jour.AddDays(-400), Derniere = jour.AddHours(-2) };
        Assert.Contains("essai de restauration", CopieSauvegarde.Point(r, jour).Single().Detail);
        r.DernierEssai = jour.AddDays(-30);
        Assert.Equal(Niveau.Bon, CopieSauvegarde.Point(r, jour).Single().Niveau);
    }

    [Fact]
    public void Le_second_endroit_n_alarme_pas()
    {
        var jour = new DateTime(2026, 12, 23);
        ReglageSauvegarde r = new() { Volume = @"\\nas\copies", Dossiers = ["d"], Description = @"le dossier \\nas\copies", Derniere = jour.AddDays(-90) };
        Assert.Equal(Niveau.Alerte, CopieSauvegarde.Point(r, jour).Single().Niveau);
        var second = CopieSauvegarde.PointSecond(r, jour).Single();
        Assert.Equal((Niveau.Information, "Seconde sauvegarde"), (second.Niveau, second.Sujet));
        Assert.Contains("Vérifie que", second.Detail);
        IssueSauvegarde absent = new(null, r.Absence, Absent: true);
        Assert.NotNull(PassageSauvegarde.Annonce(r, absent, jour, PassageSauvegarde.JoursAvantRappelSecond));
        r.Derniere = jour.AddDays(-20);
        Assert.Null(PassageSauvegarde.Annonce(r, absent, jour, PassageSauvegarde.JoursAvantRappelSecond));
    }

    [Theory]
    [InlineData(@"\\nas\copies", true)]
    [InlineData(@"\\?\Volume{0d3c6a52-0000-0000-0000-000000000001}\", false)]
    [InlineData(@"C:\", false)]
    public void Un_partage_se_distingue_d_un_volume(string volume, bool reseau) => Assert.Equal(reseau, Volumes.EstReseau(volume));

    [Fact]
    public void Un_dossier_du_reseau_se_copie_se_controle_et_se_rend()
    {
        // Le partage administratif du disque, quand ce compte y a droit : un vrai chemin \\serveur\partage, sans serveur.
        var partage = $@"\\localhost\{_racine[0]}${_racine[2..]}\partage";
        Directory.CreateDirectory(Path.Combine(_racine, "partage"));
        if (!Directory.Exists(partage))
            return;
        var source = Directory.CreateDirectory(Path.Combine(_racine, "Photos")).FullName;
        File.WriteAllText(Path.Combine(source, "a.txt"), "bonjour");

        Assert.Equal(partage, Volumes.Retrouver(partage));
        var racine = ReglageSauvegarde.Racine(partage);
        var bilan = CopieSauvegarde.Executer(CopieSauvegarde.Preparer([source], racine, CancellationToken.None), DateTime.Now, 30, null, CancellationToken.None);
        Assert.True(bilan is { Nouveaux: 1, Laisses: 0, Arret: null }, bilan.Texte);
        Assert.True(ControleSauvegarde.Relire(racine, [source], 1 << 20, new Random(1), null, CancellationToken.None).Bon);
    }
}
