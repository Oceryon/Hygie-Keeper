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

    [Fact]
    public void Une_phrase_a_trous_change_d_ordre_avec_la_langue()
    {
        var (nombre, dossier) = (3, "Images");
        Assert.Equal("3 fichiers dans Images", Langue.Phrase($"{nombre} fichiers dans {dossier}"));
        Langue.Choisir(new Dictionary<string, string> { ["{0} fichiers dans {1}"] = "{1}: {0} files" });
        Assert.Equal("Images: 3 files", Langue.Phrase($"{nombre} fichiers dans {dossier}"));
        Langue.Choisir(new Dictionary<string, string> { ["{0} fichiers dans {1}"] = "{4} files" });
        Assert.Equal("3 fichiers dans Images", Langue.Phrase($"{nombre} fichiers dans {dossier}"));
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

    [GeneratedRegex("[a-zà-ÿ]{2,}")]
    private static partial Regex Mot();
}
