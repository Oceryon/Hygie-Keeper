using System.IO;
using System.Text;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

/// <summary>Ce qui se prépare avant le jour où Windows ne démarre plus : ses outils, une clé USB, une page de papier.</summary>
public sealed class SecoursVM : TravailVM
{
    private EtatDuPc? _pc;
    private CleQuiDemarre? _cle;

    private EtatReparation Etat => _pc?.Reparation ?? EtatReparation.Inconnue;
    public string Reparation => _pc is null ? "" : Etat switch
    {
        EtatReparation.EnPlace => "En place. Après trois démarrages ratés, Windows ouvrira seul ses outils de réparation.",
        EtatReparation.Eteinte => "Éteinte : après trois démarrages ratés, Windows ne proposerait rien.",
        _ => "Windows ne dit pas où elle en est.",
    };
    public bool ReparationEteinte => Etat == EtatReparation.Eteinte;
    public bool ManqueAdmin => ReparationEteinte && !Demonstration.Active && !Privileges.EstAdministrateur();
    public bool PeutRallumer => ReparationEteinte && !ManqueAdmin;

    public string Cle => _pc is null ? "" : _cle is { } c ? $"{c.Nom} démarre un PC. Elle date du {c.Faite:dd/MM/yyyy}.{Perimee(c.Faite)}"
        : _pc.CleVue is { } vue ? $"Pas branchée. La dernière qu'Hygie a vue date du {vue:dd/MM/yyyy}.{Perimee(vue)}"
        : "Hygie n'en a pas vu. Branche la tienne et actualise, ou fais-en une.";

    private static string Perimee(DateTime faite) => DateTime.Now - faite > Secours.Peremption ? " Refais-la : après un an, elle remettrait un Windows trop ancien." : "";

    public IReadOnlyList<PartieDeFiche> Fiche => _pc is null ? [] : Secours.Fiche(_pc, DateTime.Now);
    public bool AUneFiche => _pc is not null;

    public ICommand ActualiserCommande { get; }
    public ICommand RallumerCommande { get; }
    public ICommand RelancerEnAdminCommande { get; } = new Commande(Elevation.Relancer);
    public ICommand EssayerCommande { get; } = new Commande(() => Lancement.Ouvrir("ms-settings:recovery"));
    public ICommand FaireLaCleCommande { get; } = new Commande(() => Lancement.Ouvrir(OutilsWindows.Chemin("RecoveryDrive.exe")));
    public ICommand ImprimerCommande { get; }
    public ICommand EnregistrerCommande { get; }

    public SecoursVM()
    {
        ActualiserCommande = new CommandeAsynchrone(() => LireAsync(""), () => !EnCours);
        RallumerCommande = new CommandeAsynchrone(RallumerAsync, () => !EnCours);
        ImprimerCommande = new Commande(Imprimer, () => _pc is not null);
        EnregistrerCommande = new Commande(Enregistrer, () => _pc is not null);
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
            Montrer(Demonstration.PourLaFiche(), null);
        else
            _ = LireAsync("");
    }

    private Task LireAsync(string dit) => Demonstration.Active ? Task.CompletedTask : MenerAsync("secours", "Hygie regarde où en est ce PC…", async jeton =>
    {
        var (pc, cle) = await Task.Run(() => (Secours.Lire(), Secours.ClesBranchees().MaxBy(c => c.Faite)), jeton);
        if (cle is not null && pc.CleVue != cle.Faite)
        {
            Preferences.Modifier(p => p.CleDeDemarrage = cle.Faite);
            pc = pc with { CleVue = cle.Faite };
        }
        Montrer(pc, cle);
        return (dit, false);
    });

    private void Montrer(EtatDuPc pc, CleQuiDemarre? cle)
    {
        (_pc, _cle) = (pc, cle);
        foreach (var nom in new[] { nameof(Reparation), nameof(ReparationEteinte), nameof(ManqueAdmin), nameof(PeutRallumer), nameof(Cle), nameof(Fiche), nameof(AUneFiche) })
            Signaler(nom);
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task RallumerAsync()
    {
        if (Demonstration.Active || Produit.DonneesDEssai)
            return;
        string? refus = null;
        await MenerAsync("secours", "Windows rallume sa réparation…", async jeton => (refus = await Secours.RallumerAsync(jeton)) is null ? ("", false) : (refus, true));
        if (refus is null)
            await LireAsync("La réparation de Windows est rallumée.");
    }

    private void Imprimer()
    {
        try
        {
            if (Impression.Imprimer(_pc!, DateTime.Now))
                Dire("Fiche envoyée à l'imprimante. Remplis les lignes à la main, puis range-la près du PC.", false);
        }
        catch (Exception e) when (ErreurWindows.Est(e) || e is System.Printing.PrintSystemException) { Dire($"L'imprimante n'a pas répondu : {e.Message.Trim()}", true); }
    }

    private void Enregistrer()
    {
        if (Demonstration.Active)
            return;
        var dialogue = new SaveFileDialog { Title = Langue.T("Où enregistrer la fiche"), Filter = Langue.T("Texte (*.txt)|*.txt"), FileName = Langue.T(Secours.Titre) + ".txt" };
        if (dialogue.ShowDialog() != true)
            return;
        try
        {
            File.WriteAllText(dialogue.FileName, Secours.Texte(_pc!, DateTime.Now), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Dire("Fiche enregistrée. Sur ce PC, elle ne servirait à rien ce jour-là : mets-la sur ton téléphone ou sur une clé.", false);
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { Dire($"Fiche pas enregistrée. {e.Message.Trim()}", true); }
    }

    private void Dire(string texte, bool alerte) => (Message, EstAlerte) = (texte, alerte);
}
