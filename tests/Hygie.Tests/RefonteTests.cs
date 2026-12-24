using System.Xml.Linq;
using Hygie.Coeur.Espace;
using Hygie.Coeur.Nettoyage;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>Ce que la version 1.18 ajoute sous la nouvelle interface, et ce qu'elle promet d'un bout à l'autre des vues.</summary>
[Collection("Sauvegardes")]
public sealed class RefonteTests : IDisposable
{
    private readonly string _bac = Path.Combine(Path.GetTempPath(), "Hygie.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _anciennesPreferences = Preferences.Fichier;
    private readonly string _ancienneVerification = DerniereVerification.Fichier;
    private readonly string _anciennesExclusions = Exclusions.Fichier;

    public RefonteTests()
    {
        Directory.CreateDirectory(_bac);
        Preferences.Fichier = Path.Combine(_bac, "preferences.json");
        DerniereVerification.Fichier = Path.Combine(_bac, "verification.json");
        Exclusions.Fichier = Path.Combine(_bac, "exclusions.txt");
    }

    public void Dispose()
    {
        Preferences.Fichier = _anciennesPreferences;
        DerniereVerification.Fichier = _ancienneVerification;
        Exclusions.Fichier = _anciennesExclusions;
        Directory.Delete(_bac, true);
    }

    private string Dossier(params string[] parties) => Directory.CreateDirectory(Path.Combine([_bac, .. parties])).FullName;

    // --- Chemin saisi ---

    [Theory]
    [InlineData("C:", @"C:\")]
    [InlineData("  d:  ", @"d:\")]
    [InlineData("\"C:\\Mes jeux\"", @"C:\Mes jeux")]
    [InlineData(@"C:\Temp", @"C:\Temp")]
    [InlineData("", "")]
    public void Chemin_saisi_est_remis_en_forme(string saisi, string attendu) => Assert.Equal(attendu, Chemins.Saisi(saisi));

    [Fact]
    public void Chemin_saisi_accepte_les_variables() =>
        Assert.Equal(Environment.GetEnvironmentVariable("SystemRoot"), Chemins.Saisi("%SystemRoot%"));

    // --- Recherche ---

    [Theory]
    [InlineData("Démarrage", "demar", true)]
    [InlineData("Cœur Éteint", "coeur eteint", true)]
    [InlineData("Microsoft Visual C++", "c++ micro", true)]
    [InlineData("Nettoyage", "", true)]
    [InlineData("Nettoyage", "   ", true)]
    [InlineData("Nettoyage", "registre", false)]
    [InlineData("Nettoyage du disque", "disque registre", false)]
    public void Recherche_sans_accents_ni_ordre(string texte, string cherche, bool attendu) => Assert.Equal(attendu, RechercheTexte.Contient(texte, cherche));

    [Fact]
    public void Recherche_classe_le_titre_avant_ses_alentours()
    {
        Assert.Equal(0, RechercheTexte.Rang("Registre", "", "reg"));
        Assert.Equal(1, RechercheTexte.Rang("Entrées du registre", "", "reg"));
        Assert.Equal(2, RechercheTexte.Rang("Préréglages", "", "regl"));
        Assert.Equal(3, RechercheTexte.Rang("Thème", "réglages apparence", "regl"));
        Assert.Null(RechercheTexte.Rang("Thème", "apparence", "regl"));
        Assert.Null(RechercheTexte.Rang("Thème", "apparence", " "));
    }

    // --- Pluriels ---

    [Theory]
    [InlineData(0, "0 fichier")]
    [InlineData(1, "1 fichier")]
    [InlineData(2, "2 fichiers")]
    public void Nombre_accorde(int n, string attendu) => Assert.Equal(attendu, Mots.Nombre(n, "fichier"));

    [Fact]
    public void Nombre_accorde_chaque_mot_et_garde_les_pluriels_donnes()
    {
        Assert.Equal("3 restes retirés", Mots.Nombre(3, "reste retiré"));
        Assert.Equal("2 fichiers repris", Mots.Nombre(2, "fichier repris"));
        Assert.Equal("2 mises à jour disponibles", Mots.Nombre(2, "mise à jour disponible", "mises à jour disponibles"));
    }

    /// <summary>« 3 fichier(s) » faisait brouillon : Mots.Nombre accorde. Le relevé du réseau est à part, son texte sert à comparer.</summary>
    [Fact]
    public void Aucun_pluriel_entre_parentheses_a_l_ecran()
    {
        foreach (var fichier in Sources("*.cs"))
            foreach (var ligne in File.ReadAllLines(fichier))
                if (System.Text.RegularExpressions.Regex.IsMatch(ligne, @"[a-zéèê]\((s|es|x)\)[ ,.:?""]") && !ligne.Contains("Suivi.") && !ligne.Contains("Fichier hosts")
                    && !ligne.Contains("suggestion(s)") && !ligne.TrimStart().StartsWith("//") && ligne.Contains("$\""))
                    Assert.Fail($"{Path.GetFileName(fichier)} : {ligne.Trim()}");
    }

    // --- Export ---

    [Fact]
    public void Export_protege_separateurs_guillemets_et_formules()
    {
        var texte = ExportCsv.Texte(["Nom", "Éditeur"], [["A;B", "dit \"C\""], ["=1+1", "-2"], ["simple", ""]]);
        Assert.Equal("Nom;Éditeur\r\n\"A;B\";\"dit \"\"C\"\"\"\r\n'=1+1;'-2\r\nsimple;\r\n", texte);
    }

    [Fact]
    public void Export_annonce_son_encodage()
    {
        var fichier = Path.Combine(_bac, "liste.csv");
        ExportCsv.Ecrire(fichier, ["Éditeur"], []);
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(fichier)[..3]);
    }

    // --- Carte du disque ---

    [Theory]
    [InlineData(800, 600)]
    [InlineData(300, 900)]
    [InlineData(37, 1200)]
    public void Carte_couvre_tout_sans_chevauchement(double largeur, double hauteur)
    {
        double[] poids = [900, 400, 220, 220, 90, 41, 12, 5, 3, 1, 0.2];
        var cases = CarteEspace.Disposer(poids, largeur, hauteur);
        Assert.Equal(poids.Length, cases.Count);
        Assert.Equal(largeur * hauteur, cases.Sum(c => c.Largeur * c.Hauteur), 3);
        foreach (var c in cases)
        {
            Assert.Equal(poids[c.Rang] / poids.Sum(), c.Largeur * c.Hauteur / (largeur * hauteur), 6);
            Assert.InRange(c.X, -0.001, largeur + 0.001);
            Assert.InRange(c.X + c.Largeur, 0, largeur + 0.001);
            Assert.InRange(c.Y + c.Hauteur, 0, hauteur + 0.001);
            foreach (var d in cases.Where(d => d.Rang != c.Rang))
                Assert.False(c.X + c.Largeur > d.X + 0.001 && d.X + d.Largeur > c.X + 0.001 && c.Y + c.Hauteur > d.Y + 0.001 && d.Y + d.Hauteur > c.Y + 0.001, $"{c} et {d}");
        }
    }

    [Fact]
    public void Carte_ignore_ce_qui_ne_pese_rien()
    {
        Assert.Equal([1], CarteEspace.Disposer([0, 5, -3], 100, 100).Select(c => c.Rang));
        Assert.Empty(CarteEspace.Disposer([], 100, 100));
        Assert.Empty(CarteEspace.Disposer([0, 0], 100, 100));
        Assert.Empty(CarteEspace.Disposer([5], 0, 100));
    }

    // --- Dossiers vides ---

    [Fact]
    public void Dossiers_vides_rend_le_plus_haut_et_epargne_le_reste()
    {
        Dossier("Vieux", "A", "B");
        Dossier("Plein", "Creux");
        File.WriteAllText(Path.Combine(_bac, "Plein", "note.txt"), "x");
        Dossier("Depot", ".git", "refs");
        new DirectoryInfo(Dossier("Cache")).Attributes |= FileAttributes.Hidden;
        Dossier("Interdit", "Rien");

        var vides = DossiersVides.Chercher(_bac, [Path.Combine(_bac, "Interdit")], null, CancellationToken.None);

        Assert.Equal([Path.Combine(_bac, "Plein", "Creux"), Path.Combine(_bac, "Vieux")], vides);
    }

    [Fact]
    public void Dossiers_vides_ne_traverse_pas_une_jonction()
    {
        var ailleurs = Dossier("Ailleurs");
        File.WriteAllText(Path.Combine(ailleurs, "garde.txt"), "x");
        Dossier("Ailleurs", "Creux");
        var depart = Dossier("Depart", "Lien");
        Directory.Delete(depart);
        using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{depart}\" \"{ailleurs}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            p.WaitForExit();
        try { Assert.Empty(DossiersVides.Chercher(Path.Combine(_bac, "Depart"), [], null, CancellationToken.None)); }
        finally { Directory.Delete(depart); }
    }

    [Fact]
    public void Dossiers_vides_respecte_les_exclusions_de_l_utilisateur()
    {
        var garde = Dossier("Racine", "Garde");
        File.WriteAllText(Exclusions.Fichier, garde + "\n");
        Assert.Empty(DossiersVides.Chercher(Path.Combine(_bac, "Racine"), [], null, CancellationToken.None));
    }

    [Fact]
    public void Dossiers_vides_laisse_les_donnees_d_application()
    {
        Dossier("Creux");
        // Le bac est dans AppData : avec les exclusions d'origine, rien ne doit sortir.
        Assert.Empty(DossiersVides.Chercher(_bac, null, CancellationToken.None));
    }

    [Fact]
    public void Dossier_rempli_entre_temps_n_est_plus_vide()
    {
        var d = Dossier("Vieux", "Profond");
        Assert.True(DossiersVides.EstVide(Path.Combine(_bac, "Vieux")));
        File.WriteAllText(Path.Combine(d, "arrive.txt"), "x");
        Assert.False(DossiersVides.EstVide(Path.Combine(_bac, "Vieux")));
        Assert.False(DossiersVides.EstVide(Path.Combine(_bac, "jamais")));
    }

    // --- Dernière vérification ---

    [Fact]
    public void L_accueil_ne_relit_que_ce_qui_demandait_quelque_chose_dans_les_pages_vues()
    {
        Verification Faire(string sujet, string page) => new(sujet, page, _ => Task.FromResult<IReadOnlyList<PointVerifie>>([]));
        Verification[] toutes = [Faire("Mises à jour", "Mises à jour"), Faire("Registre", "Registre"), Faire("Santé des disques", "Supervision › En direct"), Faire("Nettoyage", "Nettoyage")];
        var derniere = new DerniereVerification(new(2026, 12, 16), [
            new("Mises à jour", "1 logiciel a une version plus récente.", Niveau.Information, "Mises à jour"),
            new("Registre", "3 entrées orphelines.", Niveau.Information, "Registre"),
            new("Santé des disques", "Fatigué.", Niveau.Alerte, "Supervision › En direct"),
            new("Nettoyage", "Rien.", Niveau.Bon, "Nettoyage")]);

        var refaire = derniere.ARefaire(toutes, ["Mises à jour", "Nettoyage", "Supervision"]);
        var apres = derniere.Avec(refaire.Take(1), [new("Mises à jour", "Logiciels à jour, d'après winget.", Niveau.Bon, "Mises à jour")]);

        Assert.Equal(["Mises à jour", "Santé des disques"], refaire.Select(v => v.Sujet));
        Assert.Equal(derniere.Date, apres.Date);
        Assert.Equal(["Registre", "Santé des disques", "Nettoyage", "Mises à jour"], apres.Points.Select(p => p.Sujet));
        Assert.Equal(Niveau.Bon, apres.Points[^1].Niveau);
    }

    [Fact]
    public void Derniere_verification_se_relit_et_vieillit()
    {
        Assert.Null(DerniereVerification.Lire());
        var date = new DateTime(2026, 12, 16, 9, 0, 0);
        new DerniereVerification(date, [new("Disques", "Tout va bien.", Niveau.Bon, "Accueil")]).Enregistrer();
        var lue = DerniereVerification.Lire()!;
        Assert.Equal(date, lue.Date);
        Assert.Equal(Niveau.Bon, Assert.Single(lue.Points).Niveau);
        Assert.False(lue.EstAncienne(date.AddDays(7)));
        Assert.True(lue.EstAncienne(date.AddDays(7).AddMinutes(1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Date\":\"2026-12-16T09:00:00\"}")]
    [InlineData("{\"Date\":\"2026-12-16T09:00:00\",\"Points\":[null]}")]
    [InlineData("{\"Date\":\"2026-12-16T09:00:00\",\"Points\":[{\"Sujet\":\"x\"}]}")]
    public void Derniere_verification_abimee_est_ignoree(string contenu)
    {
        File.WriteAllText(DerniereVerification.Fichier, contenu);
        Assert.Null(DerniereVerification.Lire());
    }

    // --- Historique par période ---

    [Fact]
    public void Historique_par_semaine_commence_le_lundi()
    {
        // Le 16/12/2026 est un mercredi.
        var maintenant = new DateTime(2026, 12, 16, 10, 0, 0);
        EntreeHistorique[] entrees =
        [
            new(new(2026, 12, 13, 23, 59, 0), "a", 5, 1), new(new(2026, 12, 14, 0, 0, 0), "b", 7, 1), new(new(2026, 12, 20, 12, 0, 0), "c", 11, 1), new(new(2026, 1, 1), "vieux", 1000, 1),
        ];
        var semaines = Historique.ParSemaine(entrees, 3, maintenant);
        Assert.Equal([new(2026, 11, 30), new(2026, 12, 7), new DateTime(2026, 12, 14)], semaines.Select(s => s.Debut));
        Assert.Equal([0, 5, 18], semaines.Select(s => s.Octets));
        Assert.Equal([0, 1, 2], semaines.Select(s => s.Passages));
    }

    [Fact]
    public void Historique_par_semaine_tient_un_dimanche() =>
        Assert.Equal(new DateTime(2026, 12, 14), Historique.ParSemaine([], 1, new DateTime(2026, 12, 20, 23, 0, 0))[0].Debut);

    [Fact]
    public void Historique_par_mois_passe_l_annee()
    {
        var mois = Historique.ParMois([new(new(2025, 12, 31, 23, 0, 0), "a", 3, 1), new(new(2026, 1, 1), "b", 4, 1)], 2, new DateTime(2026, 1, 15));
        Assert.Equal([new(2025, 12, 1), new DateTime(2026, 1, 1)], mois.Select(m => m.Debut));
        Assert.Equal([3, 4], mois.Select(m => m.Octets));
    }

    // --- Préférences ---

    [Fact]
    public void Preferences_gardent_theme_et_place_de_la_fenetre()
    {
        Assert.Equal(ChoixTheme.Windows, Preferences.Lire().Theme);
        Preferences.Modifier(p => (p.Theme, p.Fenetre) = (ChoixTheme.Sombre, new PlaceFenetre(10, 20, 1000, 700, true)));
        Assert.Equal(ChoixTheme.Sombre, Preferences.Lire().Theme);
        Assert.Equal(new PlaceFenetre(10, 20, 1000, 700, true), Preferences.Lire().Fenetre);
    }

    [Fact]
    public async Task Preferences_ne_perdent_aucune_modification_simultanee()
    {
        // Le défaut : deux écritures qui se croisaient, et une case recochée qui revenait à l'ancien état.
        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => Task.Run(() => Preferences.Modifier(p => p.CasesNettoyage[$"c{i}"] = true))));
        Assert.Equal(40, Preferences.Lire().CasesNettoyage.Count);
    }

    // --- Fiche du PC ---

    [Fact]
    public void Fiche_du_pc_ne_dit_rien_de_personnel()
    {
        var texte = FichePc.EnTexte(FichePc.Lire());
        Assert.Contains("Windows", texte);
        Assert.DoesNotContain(Environment.UserName, texte, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.MachineName, texte, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(30, "1 minute")]
    [InlineData(45 * 60, "45 minutes")]
    [InlineData(100 * 60, "1 h 40")]
    [InlineData(47 * 3600, "47 h 00")]
    [InlineData(72 * 3600, "3 jours")]
    public void Duree_lisible(int secondes, string attendu) => Assert.Equal(attendu, FichePc.Duree(TimeSpan.FromSeconds(secondes)));

    // --- Réseau ---

    [Fact]
    public void Debit_premier_releve_nul_puis_jamais_negatif()
    {
        var reseau = new DebitReseau();
        Assert.Equal((0, 0), reseau.Mesurer());
        Thread.Sleep(50);
        var (recu, envoye) = reseau.Mesurer();
        Assert.True(recu >= 0 && envoye >= 0);
    }

    // --- Vues ---

    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(d!.FullName, "Directory.Build.props")))
            d = d.Parent;
        return d.FullName;
    }

    private static IEnumerable<string> Sources(string motif) => Directory.EnumerateFiles(Path.Combine(Racine(), "src"), motif, SearchOption.AllDirectories)
        .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"));

    /// <summary>Les onglets nommés par le modèle servent à la recherche : un nom ou un ordre différent mènerait au mauvais endroit.</summary>
    [Fact]
    public void Onglets_des_vues_et_des_modeles_sont_les_memes()
    {
        int vus = 0;
        foreach (var vue in Sources("*Vue.xaml"))
        {
            var entetes = XDocument.Load(vue).Descendants().Where(e => e.Name.LocalName == "TabItem").Select(e => ((string)e.Attribute("Header")!)
                .Replace("{app:T '", "").Replace("'}", "").Replace(@"\'", "'")).ToList();
            if (entetes.Count == 0)
                continue;
            var modele = File.ReadAllText(vue.Replace(@"\Vues\", @"\VuesModeles\").Replace("Vue.xaml", "VM.cs"));
            Assert.Contains($"Onglets {{ get; }} = [{string.Join(", ", entetes.Select(e => $"\"{e}\""))}];", modele);
            vus++;
        }
        Assert.Equal(9, vus);
    }

    /// <summary>Une couleur écrite dans une vue ne suivrait pas le thème. Seul le menu, toujours sombre, en a deux.</summary>
    [Fact]
    public void Couleurs_seulement_dans_le_theme()
    {
        foreach (var vue in Sources("*.xaml").Where(f => !f.EndsWith("FenetrePrincipale.xaml")))
            Assert.DoesNotMatch("=\"#[0-9A-Fa-f]{6}", File.ReadAllText(vue));
    }

    [Fact]
    public void Chaque_couleur_demandee_existe_dans_le_theme()
    {
        var theme = File.ReadAllText(Path.Combine(Racine(), "src", "Hygie.App", "Theme.cs"));
        var demandees = Sources("*.xaml").SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"\{DynamicResource (\w+)\}")
            .Select(m => m.Groups[1].Value)).Distinct();
        foreach (var cle in demandees)
            Assert.Contains($"\"{cle}\"", theme);
    }

    /// <summary>Une couleur oubliée ici arrêterait Hygie à l'ouverture, seulement chez ceux qui ont besoin du contraste élevé.</summary>
    [Fact]
    public void Chaque_couleur_a_son_equivalent_en_contraste_eleve()
    {
        var theme = File.ReadAllText(Path.Combine(Racine(), "src", "Hygie.App", "Theme.cs"));
        var cles = System.Text.RegularExpressions.Regex.Matches(theme, @"\[""(\w+)""\] = \(""#").Select(m => m.Groups[1].Value).ToList();
        Assert.True(cles.Count > 25, $"{cles.Count} couleurs lues");
        foreach (var cle in cles)
            Assert.Contains($"[\"{cle}\"] = c => c.", theme);
    }

    /// <summary>Du blanc écrit en dur disparaît sur les couleurs claires d'un contraste élevé.</summary>
    [Fact]
    public void Aucune_vue_n_ecrit_en_blanc_fixe()
    {
        foreach (var vue in Sources("*.xaml"))
            Assert.DoesNotMatch(@"(Foreground|Stroke|Fill|CaretBrush)""?( Value)?=""White""", File.ReadAllText(vue));
    }

    /// <summary>Un bouton réduit à une icône doit dire son nom aux lecteurs d'écran.</summary>
    [Fact]
    public void Chaque_bouton_icone_a_un_nom()
    {
        foreach (var vue in Sources("*Vue.xaml"))
            foreach (var bouton in XDocument.Load(vue).Descendants().Where(e => e.Name.LocalName == "Button" && ((string?)e.Attribute("Style"))?.Contains("BoutonIcone") == true))
                Assert.True(bouton.Attribute("AutomationProperties.Name") is not null, $"{Path.GetFileName(vue)} : {bouton}");
    }

    /// <summary>Une liaison vers un nom disparu n'échoue pas : la page reste vide sans rien dire.</summary>
    [Fact]
    public void Chaque_liaison_des_vues_vise_un_nom_qui_existe()
    {
        var mots = Sources("*.cs").SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), @"\w+").Select(m => m.Value)).ToHashSet();
        int vues = 0;
        foreach (var vue in Sources("*.xaml"))
            foreach (System.Text.RegularExpressions.Match liaison in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vue), @"\{(?:Binding|app:Lu) ([^}]*)"))
            {
                var corps = liaison.Groups[1].Value;
                var chemin = System.Text.RegularExpressions.Regex.Match(corps, @"^(?:Path=)?([A-Za-z_]\w*(?:\.\w+)*)(?![\w=.])");
                if (!chemin.Success || corps.Contains("ElementName") || corps.Contains("RelativeSource"))
                    continue;
                foreach (var nom in chemin.Groups[1].Value.Split('.'))
                    Assert.True(mots.Contains(nom), $"{Path.GetFileName(vue)} : {nom}");
                vues++;
            }
        Assert.True(vues > 300, $"{vues} liaisons lues seulement");
    }

    /// <summary>« 1 fichiers » : les nombres que les pages affichent passent par Mots.Nombre.</summary>
    [Fact]
    public void Aucun_nombre_devant_un_pluriel_fige_dans_les_pages()
    {
        foreach (var fichier in Sources("*VM.cs"))
            foreach (var ligne in File.ReadAllLines(fichier))
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(ligne, @"\{[\w.]+(:N0)?\} (fichiers|éléments|programmes|applications|groupes|services|événements|lignes|passages|photos|pilotes)\b"),
                    $"{Path.GetFileName(fichier)} : {ligne.Trim()}");
    }

    [Fact]
    public void Aucun_tiret_long_dans_les_sources() =>
        Assert.All(Sources("*.cs").Concat(Sources("*.xaml")), f => Assert.DoesNotContain('\u2014', File.ReadAllText(f)));

    [Fact]
    public void Aucun_lien_casse_dans_la_documentation()
    {
        int liens = 0;
        foreach (var page in Directory.GetFiles(Racine(), "*.md").Concat(Directory.GetFiles(Path.Combine(Racine(), "docs"), "*.md")))
            foreach (System.Text.RegularExpressions.Match lien in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(page), @"(?:\]\(|(?:src|href)="")([^)""]+)[)""]"))
            {
                var morceaux = lien.Groups[1].Value.Split('#');
                if (morceaux[0].StartsWith("http"))
                    continue;
                var cible = morceaux[0].Length == 0 ? page : Path.Combine(Path.GetDirectoryName(page)!, morceaux[0]);
                Assert.True(File.Exists(cible), $"{Path.GetFileName(page)} : {lien.Groups[1].Value}");
                if (morceaux.Length > 1)
                    Assert.Contains(File.ReadAllLines(cible), l => l.StartsWith('#') && Ancre(l) == morceaux[1]);
                liens++;
            }
        Assert.True(liens > 40, $"{liens} liens lus seulement");

        // Comme GitHub : en minuscules, sans ponctuation, espaces changées en tirets.
        static string Ancre(string titre) =>
            string.Concat(titre.TrimStart('#', ' ').ToLowerInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')).Replace(' ', '-');
    }
}
