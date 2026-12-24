using System.Text.RegularExpressions;
using Hygie.Coeur.Systeme;

namespace Hygie.Tests;

/// <summary>La langue vaut pour tout le programme : ces essais la changent, puis la rendent.</summary>
[Collection("Sauvegardes")]
public sealed partial class LangueTests : IDisposable
{
    public void Dispose() => Langue.Choisir(null);

    [Fact]
    public void Sans_traduction_le_francais_reste()
    {
        Assert.Equal("Tout vérifier", Langue.T("Tout vérifier"));
        Langue.Choisir(new Dictionary<string, string> { ["Tout vérifier"] = "Check everything", ["Annuler"] = "" });
        Assert.Equal("Check everything", Langue.T("Tout vérifier"));
        Assert.Equal("Annuler", Langue.T("Annuler"));
        Assert.Equal("Broyer", Langue.T("Broyer"));
    }

    private static string En(string francais, params (string, string)[] textes)
    {
        Langue.Choisir(textes.ToDictionary(t => t.Item1, t => t.Item2));
        return Langue.T(francais);
    }

    [Fact]
    public void Une_phrase_deja_faite_retrouve_son_modele()
    {
        Assert.Equal("Images: 3 files", En("3 fichiers dans Images", ("{0} fichiers dans {1}", "{1}: {0} files")));
        Assert.Equal("Drive C: is 93% full", En("Le disque C: est plein à 93 %", ("Le disque {0} est plein à {1}", "Drive {0} is {1} full"), ("{0} est plein", "{0} is full")));
        // Ce qui remplit un trou se traduit aussi.
        Assert.Equal("Copied: 3 files, 1.5 GB", En("Copié : 3 fichiers, 1,5 Go", ("Copié : {0}, {1}", "Copied: {0}, {1}"), ("{0} fichiers", "{0} files")));
    }

    [Fact]
    public void Des_phrases_mises_bout_a_bout_se_traduisent_une_a_une()
    {
        (string, string)[] textes = [("Rien à faire ici", "Nothing to do here"), ("Tout va bien.", "All good."), ("{0} reste libre.", "{0} is still free."), (", dont {0} à revoir", ", {0} of them to review"), ("{0} fichiers", "{0} files")];
        Assert.Equal("All good. 12 GB is still free.\nNothing to do here", En("Tout va bien. 12 Go reste libre.\nRien à faire ici", textes));
        Assert.Equal("8 files, 2 of them to review", En("8 fichiers, dont 2 à revoir", textes));
        Assert.Equal("nothing to do here", En("rien à faire ici", textes));
        // Un texte à copier : un titre, puis des lignes à tiret.
        Assert.Equal("All good.\r\n- Nothing to do here: 8 files\r\n", En("Tout va bien.\r\n- Rien à faire ici : 8 fichiers\r\n", textes));
    }

    /// <summary>Le nom d'un fichier ou d'un programme n'est pas une phrase d'Hygie.</summary>
    [Theory]
    [InlineData("Rapport de stage")]
    [InlineData("Le Monde est plein de surprises")]
    [InlineData("Adobe Acrobat (64-bit)")]
    public void Un_nom_reste_ce_qu_il_est(string nom) => Assert.Equal(nom, En(nom, ("{0} de {1}", "{0} of {1}"), ("{0} est plein", "{0} is full"), ("fichier", "file")));

    [Theory]
    [InlineData("24/12/2026", "24 Dec 2026")]
    [InlineData("24/12 à 09:11", "24 Dec, 09:11")]
    [InlineData("jeudi 24 décembre", "Thursday 24 December")]
    [InlineData("1er août 2026", "1 August 2026")]
    [InlineData("1\u202F234,5 Go", "1,234.5 GB")]
    [InlineData("1,2 Mo/s", "1.2 MB/s")]
    [InlineData("12 octets", "12 bytes")]
    [InlineData("58 %", "58%")]
    [InlineData("3", "3")]
    [InlineData("v3,2", null)]
    [InlineData("mars attaque", null)]
    [InlineData("12 rue", null)]
    public void Dates_nombres_et_tailles(string francais, string? anglais) => Assert.Equal(anglais, Traducteur.Valeur(francais));

    /// <summary>L'espagnol garde la virgule et la date en chiffres du français, mais pas ses mots.</summary>
    [Theory]
    [InlineData("24/12/2026", "24/12/2026")]
    [InlineData("24/12 à 09:11", "24/12 a las 09:11")]
    [InlineData("24/12/2026 à 09:11", "24/12/2026 a las 09:11")]
    [InlineData("jeudi 24 décembre", "jueves 24 de diciembre")]
    [InlineData("1er août 2026", "1 de agosto de 2026")]
    [InlineData("décembre 2026", "diciembre de 2026")]
    [InlineData("1\u202F234,5 Go", "1\u202F234,5\u00A0GB")]
    [InlineData("12 octets", "12\u00A0bytes")]
    [InlineData("58 %", "58\u00A0%")]
    [InlineData("3", "3")]
    [InlineData("mars attaque", null)]
    public void Dates_nombres_et_tailles_en_espagnol(string francais, string? espagnol) => Assert.Equal(espagnol, Traducteur.Valeur(francais, Parler.Espagnol));

    /// <summary>Une langue qu'Hygie ne parle pas donne l'anglais ; un choix fait dans les Réglages l'emporte.</summary>
    [Theory]
    [InlineData("", "fr", "fr")]
    [InlineData("", "es", "es")]
    [InlineData("", "de", "en")]
    [InlineData("fr", "es", "fr")]
    [InlineData("inconnue", "es", "es")]
    public void La_langue_suit_le_choix_puis_Windows(string reglage, string windows, string attendue) => Assert.Equal(attendue, Langue.CodePour(reglage, windows));

    [Fact]
    public void Deux_mots_reconnus_ne_font_pas_une_traduction()
    {
        Assert.Equal("Le fichier des comptes de la ville est parti, rien à faire", En("Le fichier des comptes de la ville est parti, rien à faire", ("Rien à faire", "Nothing to do")));
        Assert.Equal("Zorglub, nothing to do", En("Zorglub, rien à faire", ("Rien à faire", "Nothing to do")));
    }

    /// <summary>La demande d'aide gardait des lignes en français, au-delà d'une certaine longueur.</summary>
    [Fact]
    public void Un_long_texte_se_traduit_jusqu_a_sa_derniere_ligne()
    {
        var lignes = Enumerable.Range(1, 12).SelectMany(_ => new[] { "- BIOS : 1.20", "- Barrettes : 2 × 16 Go, 3200 MT/s", "- Pilote : ZX", "", "Pannes des 30 derniers jours" });
        var rendu = EnAnglais("Demande d'aide, le 24/12/2026\r\n\r\nLe problème\r\nZorglub\r\n\r\n" + string.Join('\n', lignes));
        Assert.StartsWith("Request for help, 24 Dec 2026\r\n\r\nThe problem\r\nZorglub\r\n\r\n- BIOS: 1.20\n", rendu, StringComparison.Ordinal);
        Assert.Equal(12, rendu.Split('\n').Count(l => l == "- Modules: 2 × 16 GB, 3200 MT/s"));
        Assert.Equal(12, rendu.Split('\n').Count(l => l == "- Driver: ZX"));
        Assert.EndsWith("Failures in the last 30 days", rendu, StringComparison.Ordinal);
    }

    private static string EnAnglais(string francais)
    {
        Langue.ChoisirCode("en");
        return Langue.T(francais);
    }

    /// <summary>Des phrases qu'une première version rendait à moitié en français.</summary>
    [Theory]
    [InlineData("C: 214 Go libres sur 476 Go", "C: 214 GB free of 476 GB")]
    [InlineData("D:\\ : 855 Go dans 232\u202F572 fichiers accessibles.", "D:\\: 855 GB in 232,572 accessible files.")]
    [InlineData("46 Go le 01/12, 22 Go le 24/12", "46 GB on 1 Dec, 22 GB on 24 Dec")]
    [InlineData("2560 × 1440 à 60 Hz, alors qu'il peut aller jusqu'à 144 Hz.", "2560 × 1440 at 60 Hz, although it can go up to 144 Hz.")]
    [InlineData("Où : ligne ou fournisseur (7), box (1), Wi-Fi (1).", "Where: line or provider (7), router (1), Wi-Fi (1).")]
    [InlineData("Causes données par l'antenne : obstacle devant l'antenne (5), aucun satellite en vue (2).", "Causes given by the dish: obstacle in front of the dish (5), no satellite in view (2).")]
    [InlineData("Pas utilisé depuis 12/2024 : il peut être oublié.", "Not used since 12/2024: it can be forgotten.")]
    [InlineData("le samedi", "on Saturday")]
    [InlineData("Pannes des 30 derniers jours", "Failures in the last 30 days")]
    [InlineData("- 23/12/2026 : Panneau 24.3, installé ou mis à jour", "- 23 Dec 2026: Panneau 24.3, installed or updated")]
    [InlineData("- jeu.exe : se ferme tout seul, 4 fois, la dernière le 23/12/2026 à 21:00 (x.dll)", "- jeu.exe: closes by itself, 4 times, most recently on 23 Dec 2026, 21:00 (x.dll)")]
    [InlineData("0 fichier", "0 files")]
    [InlineData("1 fois", "1 time")]
    [InlineData("Un service de Lecteur Photo a cessé de surprendre", "Un service de Lecteur Photo a cessé de surprendre")]
    [InlineData("Fournit des droits élevés pour Brave.", "Fournit des droits élevés pour Brave.")]
    [InlineData("Permet de maintenir votre logiciel Brave à jour. Si ce service est désactivé ou interrompu, votre logiciel ne sera plus mis à jour.", "Permet de maintenir votre logiciel Brave à jour. Si ce service est désactivé ou interrompu, votre logiciel ne sera plus mis à jour.")]
    public void Une_phrase_se_traduit_en_entier_ou_pas_du_tout(string francais, string anglais) => Assert.Equal(anglais, EnAnglais(francais));

    [Theory]
    [InlineData("C: 214 Go libres sur 476 Go", "C: 214\u00A0GB libres de 476\u00A0GB")]
    [InlineData("46 Go le 01/12, 22 Go le 24/12", "46\u00A0GB el 01/12, 22\u00A0GB el 24/12")]
    [InlineData("le samedi", "el sábado")]
    [InlineData("0 fichier", "0 archivos")]
    [InlineData("1 fois", "1 vez")]
    [InlineData("Fournit des droits élevés pour Brave.", "Fournit des droits élevés pour Brave.")]
    public void Les_memes_phrases_en_espagnol(string francais, string espagnol)
    {
        Langue.ChoisirCode("es");
        Assert.Equal(espagnol, Langue.T(francais));
    }

    /// <summary>Une phrase ajoutée dans une langue l'est dans toutes, avec ses retours à la ligne.</summary>
    [Fact]
    public void Toutes_les_langues_connaissent_les_memes_phrases()
    {
        var anglais = Langue.Lire("en")!;
        foreach (var (code, _) in Langue.Offertes.Skip(2))
        {
            var autre = Langue.Lire(code)!;
            Assert.Equal(anglais.Keys.Order(StringComparer.Ordinal), autre.Keys.Order(StringComparer.Ordinal));
            Assert.Empty(autre.Where(t => t.Value.Length == 0 || t.Value.Count(c => c == '\n') != t.Key.Count(c => c == '\n')).Select(t => t.Key));
        }
    }

    [Theory]
    [InlineData("Images")]
    [InlineData("Vidéos")]
    [InlineData("Pare-feu")]
    public void Un_nom_propre_garde_sa_langue(string nom)
    {
        Assert.NotEqual(nom, EnAnglais(nom));
        Assert.Equal(nom, Langue.Nom(nom));
    }

    /// <summary>Un trou inventé ou mal recopié laisserait un vide dans la phrase.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void Chaque_traduction_n_emploie_que_les_trous_de_sa_phrase(string code)
    {
        var textes = Langue.Lire(code)!;
        Assert.True(textes.Count > 3000);
        static HashSet<string> Trous(string t) => [.. Trou().Matches(t).Select(m => m.Value)];
        Assert.Empty(textes.Where(t => !Trous(t.Value).IsSubsetOf(Trous(t.Key))).Select(t => t.Key));
        Assert.Empty(textes.Where(t => t.Value.AsSpan().IndexOfAny('—', '’') >= 0 || code == "en" && t.Value.Contains('«')).Select(t => t.Key));
        // Un bout de phrase garde l'espace qui le lie aux autres.
        Assert.Empty(textes.Where(t => t.Value.Length > 0 && t.Key[0] == ' ' != (t.Value[0] == ' ') && t.Key[1] is not (':' or ';' or '%')).Select(t => t.Key));
    }

    /// <summary>Remplies d'un nom et d'un nombre, toutes les phrases du dictionnaire se retrouvent, et vite.</summary>
    [Theory]
    [InlineData("en")]
    [InlineData("es")]
    public void Chaque_phrase_du_dictionnaire_se_retrouve_une_fois_remplie(string code)
    {
        Langue.ChoisirCode(code);
        var perdues = new List<string>();
        var montre = System.Diagnostics.Stopwatch.StartNew();
        foreach (var francais in Langue.Lire(code)!.Where(t => t.Key != t.Value && t.Key.Count(char.IsLetter) >= 12).Select(t => t.Key))
        {
            var remplie = Trou().Replace(francais, m => m.Value == "{0}" ? "3" : "Zorglub");
            if (Langue.T(remplie) == remplie)
                perdues.Add(remplie);
        }
        Assert.True(perdues.Count == 0, $"{perdues.Count} : {string.Join(" | ", perdues.Take(20))}");
        Assert.True(montre.Elapsed < TimeSpan.FromSeconds(60), $"{montre.Elapsed}");
    }

    [Fact]
    public void Aucun_texte_n_est_ecrit_en_dur_dans_une_page()
    {
        var racine = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(racine!.FullName, "Directory.Build.props")))
            racine = racine.Parent;
        var pages = Directory.GetFiles(Path.Combine(racine.FullName, "src", "Hygie.App"), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")).ToList();
        Assert.True(pages.Count > 20);
        var enDur = pages.SelectMany(f => Texte().Matches(File.ReadAllText(f)).Select(m => $"{Path.GetFileName(f)} : {m.Value}"))
            // Une icône s'écrit par le numéro de son caractère.
            .Where(t => Mot().IsMatch(t[(t.IndexOf('=') + 1)..].Replace("&#x", "", StringComparison.Ordinal))).ToList();
        Assert.True(enDur.Count == 0, "À écrire {app:T '…'} : " + string.Join(" | ", enDur.Take(5)));
    }

    [GeneratedRegex("(?<![\\w.:])(?:Text|Content|Header|ToolTip|AutomationProperties\\.Name|app:Habillage\\.Invite|Title)=\"[^\"{][^\"]*\"")]
    private static partial Regex Texte();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Trou();

    [GeneratedRegex("[a-zà-ÿ]{2,}")]
    private static partial Regex Mot();
}
