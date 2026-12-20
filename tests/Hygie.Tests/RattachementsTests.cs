using Hygie.Coeur.Programmes;

namespace Hygie.Tests;

public sealed class RattachementsTests
{
    private static string Cas(string programme, bool choisi, params string[] fiches) =>
        $"2026-12-20 19:10:41.351 <I> [REPO] Found multiple matches for installed package [{programme}] in source [x] when searching for [y]\r\n"
        + string.Concat(fiches.Select(f => $"2026-12-20 19:10:41.351 <I> [REPO]   Checking match with package id: {f}\r\n"))
        + (choisi ? "" : "2026-12-20 19:10:41.351 <W> [REPO]   Appropriate available package could not be determined\r\n");

    [Fact]
    public void Retient_la_fiche_dont_les_autres_sont_des_variantes()
    {
        var journal = Cas(@"ARP\Machine\X64\Lecteur", true, "Video.Lecteur", "Video.Lecteur.Nightly")
            + Cas(@"ARP\User\X64\Discord", false, "Discord.Discord.arm64", "Discord.Discord")
            + Cas(@"ARP\Machine\X86\Bibliotheque", false, "Editeur.Biblio.x64", "Editeur.Biblio.x86")
            + Cas(@"ARP\User\X64\Langage", false, "Langage.3.1", "Langage.3.10", "Langage.3.14")
            + Cas(@"ARP\Machine\X86\Navigateur", false, "Brave.Brave", "Brave.Brave.Beta");
        Assert.Equal(["Discord.Discord", "Brave.Brave"], Rattachements.Interpreter(journal));
        Assert.Empty(Rattachements.Interpreter(""));
    }

    [Theory]
    // Le processeur tranche, même sans fiche principale.
    [InlineData(@"ARP\User\X64\Discord", "Discord.Discord", "Discord.Discord", "Discord.Discord.arm64")]
    [InlineData(@"ARP\User\X64\Outil", "Editeur.Outil.x64", "Editeur.Outil.arm64", "Editeur.Outil.x64")]
    // Le canal installé aussi, dans les deux sens.
    [InlineData(@"ARP\User\X64\Google Chrome", "Google.Chrome.EXE", "Google.Chrome.Dev.EXE", "Google.Chrome.EXE")]
    [InlineData(@"ARP\User\X64\Google Chrome Dev", "Google.Chrome.Dev.EXE", "Google.Chrome.Dev.EXE", "Google.Chrome.EXE")]
    [InlineData(@"ARP\Machine\X86\BraveSoftware Brave-Browser-Beta", "Brave.Brave.Beta", "Brave.Brave", "Brave.Brave.Beta")]
    // Un paquet autonome porte son identifiant.
    [InlineData(@"ARP\User\X64\Gyan.FFmpeg.Shared_Microsoft.Winget.Source_8wekyb3d8bbwe", "Gyan.FFmpeg.Shared", "Gyan.FFmpeg", "Gyan.FFmpeg.Shared")]
    // Rien ne tranche : Hygie se tait.
    [InlineData(@"ARP\Machine\X86\{9A25302D}", null, "Editeur.Biblio.x64", "Editeur.Biblio.x86")]
    [InlineData(@"ARP\User\X64\Langage", null, "Langage.3.13", "Langage.3.14")]
    public void Choisit_la_fiche_du_programme_installe(string programme, string? attendue, params string[] fiches)
    {
        Assert.Equal(attendue, Rattachements.Choisir(programme, fiches));
        Assert.Equal(attendue, Rattachements.Choisir(programme, fiches.Reverse().ToList()));
    }

    [Fact]
    public async Task Redemande_ceux_dont_winget_n_a_rien_dit()
    {
        const string reponse = "Aucun package installé.\n\nLes packages suivants ont une mise à niveau disponible :\n"
            + "Nom     ID              Version  Disponible\n--------------------------------------------------\nDiscord Discord.Discord 1.0.9274 1.0.9275\n";
        MiseAJour connu = new("Outil", "Editeur.Outil", "1.0", "2.0", "winget");
        var demandes = new List<string>();
        var liste = await MisesAJour.CompleterAsync([connu], ["Editeur.Outil", "Discord.Discord", "Brave.Brave", "Casse.Panne"], id =>
        {
            demandes.Add(id);
            return Task.FromResult(id switch
            {
                "Discord.Discord" => (0, reponse),
                "Brave.Brave" => (unchecked((int)0x8A150014), "Aucun package."),
                _ => (1, "panne"),
            });
        });
        Assert.Equal(["Discord.Discord", "Brave.Brave", "Casse.Panne"], demandes);
        Assert.Equal(["Outil", "Discord"], liste.Select(p => p.Nom));
        Assert.Equal(("1.0.9275", "winget"), (liste[1].Disponible, liste[1].Source));
    }

    [Fact]
    public void Discord_s_annonce_mais_ne_se_coche_pas()
    {
        MiseAJour discord = new("Discord", "Discord.Discord", "1.0.9274", "1.0.9275", "winget");
        Assert.False(discord.SeMetAJourSeul);
        Assert.False(discord.ADemander);
        Assert.Contains("rouvre-le", discord.Empechement);
    }
}
