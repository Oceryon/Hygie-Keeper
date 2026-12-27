using System.IO;
using System.Windows.Input;
using Hygie.Coeur.Sauvegarde;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.App.VuesModeles;

public sealed class PapierVM(string chemin)
{
    public string Nom => Path.GetFileName(chemin);
    public string Chemin => chemin;
    public ICommand OuvrirCommande { get; } = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir(chemin); });

    public override string ToString() => Nom;
}

public sealed record DureeVM(int Annees)
{
    public override string ToString() => Langue.T(Annees == 0 ? "Sans garantie, ou je ne sais pas" : Mots.Nombre(Annees, "an"));
}

/// <summary>Un appareil ou un logiciel acheté : sa fiche, que l'on corrige sur place, et ses papiers.</summary>
public sealed class ObjetVM : ObservableObject
{
    private static readonly IReadOnlyList<DureeVM> ToutesDurees = new[] { 0, 1, 2, 3, 5, 10 }.Select(a => new DureeVM(a)).ToList();
    private readonly ObjetAchete? _objet;
    private string _nom, _achat, _marchand, _serie, _message = "";
    private DureeVM _duree;
    private bool _modifie;

    public ObjetAchete? Objet => _objet;
    public IReadOnlyList<DureeVM> Durees { get; }
    public IReadOnlyList<PapierVM> Papiers { get; }
    public string Etat { get; }
    public bool EstAlerte { get; }
    public bool Modifie { get => _modifie; set => Changer(ref _modifie, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    public string Nom { get => _nom; set => Changer(ref _nom, value); }
    public string Achat { get => _achat; set => Changer(ref _achat, value); }
    public string Marchand { get => _marchand; set => Changer(ref _marchand, value); }
    public string Serie { get => _serie; set => Changer(ref _serie, value); }
    public DureeVM Duree { get => _duree; set => Changer(ref _duree, value ?? Durees[0]); }

    /// <summary>« Acheté le 12/03/2025 chez Exemple. N° de série X. »</summary>
    public string Detail { get; }

    public ICommand EnregistrerCommande { get; }
    public ICommand AjouterCommande { get; }
    public ICommand DossierCommande { get; }
    public ICommand RetirerCommande { get; }
    public ICommand AnnulerCommande { get; }
    public bool EstEnregistre => _objet is not null;

    /// <param name="objet">Nul pour une fiche pas encore enregistrée.</param>
    public ObjetVM(PapiersVM page, ObjetAchete? objet, FicheAchat fiche)
    {
        _objet = objet;
        (_nom, _achat, _marchand, _serie) = (fiche.Nom, fiche.Achat is { } a ? $"{a:dd/MM/yyyy}" : "", fiche.Marchand, fiche.Serie);
        Durees = ToutesDurees.Any(d => d.Annees == fiche.Annees) ? ToutesDurees : [.. ToutesDurees, new(fiche.Annees)];
        _duree = Durees.First(d => d.Annees == fiche.Annees);
        _modifie = objet is null;
        Papiers = (objet?.Papiers ?? []).Select(p => new PapierVM(p)).ToList();
        var jour = DateOnly.FromDateTime(DateTime.Today);
        Etat = objet is null ? "" : PapiersPc.Dire(fiche, jour);
        EstAlerte = PapiersPc.Juger(fiche, jour) == EtatGarantie.Bientot;
        Detail = string.Join(" ", new[]
        {
            fiche.Achat is { } le ? $"Acheté le {le:dd/MM/yyyy}{(fiche.Marchand.Length > 0 ? $" chez {fiche.Marchand}" : "")}." : fiche.Marchand.Length > 0 ? $"Acheté chez {fiche.Marchand}." : "",
            fiche.Serie.Length > 0 ? $"N° de série {fiche.Serie}." : "",
        }.Where(t => t.Length > 0));
        EnregistrerCommande = new Commande(() =>
        {
            var date = PapiersPc.LireDate(Achat, jour);
            if (Achat.Trim().Length > 0 && date is null)
                Message = "Cette date ne se lit pas : écris-la comme 24/12/2025.";
            else if (Nom.Trim().Length == 0)
                Message = "Donne-lui un nom.";
            else
                Message = page.Enregistrer(objet?.Dossier, new(Nom, date, Duree.Annees, Marchand, Serie));
        });
        AjouterCommande = new Commande(() => page.AjouterPapiers(objet!), () => objet is not null);
        DossierCommande = new Commande(() => { if (!Demonstration.Active) Lancement.Ouvrir(objet!.Dossier); }, () => objet is not null);
        RetirerCommande = new Commande(() => page.Retirer(objet!), () => objet is not null);
        AnnulerCommande = new Commande(page.Annuler);
    }

    public override string ToString() => $"{Nom}. {Etat}";
}

/// <summary>Onglet « Papiers » de la page Sauvegarde : factures, garanties et licences, réunies par appareil.</summary>
public sealed class PapiersVM : ObservableObject
{
    private IReadOnlyList<ObjetVM> _objets = [];
    private string _message = "";

    public IReadOnlyList<ObjetVM> Objets { get => _objets; private set => Changer(ref _objets, value); }
    public string Message { get => _message; private set => Changer(ref _message, value); }

    /// <summary>Un numéro de série ou un magasin écrit sur une facture photographiée.</summary>
    public EcritsVM Ecrits { get; } = new(() => [PapiersPc.Racine]);
    public string Ou => Demonstration.Active || PapiersPc.EstSauvegarde(PapiersPc.Racine, Preferences.Lire().Sauvegardes)
        ? "Ils sont dans « Papiers du PC », sous Documents, et partent avec ta sauvegarde." : "Ils sont dans « Papiers du PC », sous Documents. Aucune sauvegarde d'Hygie ne prend ce dossier pour l'instant : ajoute-le dans « Copier ».";

    public ICommand NouveauCommande { get; }
    public ICommand CePcCommande { get; }

    public PapiersVM()
    {
        NouveauCommande = new Commande(() => Commencer(new("", null, 2, "", "")));
        CePcCommande = new CommandeAsynchrone(async () => Commencer(Demonstration.Active ? new("Portable d'exemple", null, 2, "", "EX-0001") : await Task.Run(PapiersPc.CePc)));
    }

    public void Ouvrir()
    {
        if (Demonstration.Active)
            Montrer(Demonstration.Papiers());
        // Une fiche en cours d'écriture ne se referme pas sous les doigts.
        else if (!Objets.Any(o => o.Modifie))
            Lire();
        Signaler("");
    }

    private void Lire()
    {
        try { Montrer(PapiersPc.Lire(PapiersPc.Racine)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Message = $"Le dossier « Papiers du PC » ne se laisse pas lire : {e.Message}"; }
    }

    private void Montrer(IReadOnlyList<ObjetAchete> objets) => Objets = objets.Select(o => new ObjetVM(this, o, o.Fiche)).ToList();

    private void Commencer(FicheAchat fiche)
    {
        Message = "";
        if (Objets.All(o => o.Objet is not null))
            Objets = [new ObjetVM(this, null, fiche), .. Objets];
    }

    /// <summary>Rend la raison d'un refus, ou rien.</summary>
    internal string Enregistrer(string? dossier, FicheAchat fiche)
    {
        if (Essai())
            return "";
        try { PapiersPc.Enregistrer(PapiersPc.Racine, dossier, fiche); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return $"Pas enregistré : {e.Message}"; }
        Message = dossier is null ? "Enregistré. Ajoute maintenant sa facture : une photo suffit." : "Enregistré.";
        Lire();
        return "";
    }

    internal void AjouterPapiers(ObjetAchete objet)
    {
        if (Essai())
            return;
        var dialogue = new OpenFileDialog { Title = Langue.T("Quels papiers ajouter ?"), Multiselect = true, Filter = $"{Langue.T("Documents et images")}|{string.Join(";", PapiersPc.Extensions.Select(x => "*" + x))}" };
        if (dialogue.ShowDialog() != true)
            return;
        var refus = "";
        int faits = 0;
        foreach (var f in dialogue.FileNames)
            try
            {
                PapiersPc.Ajouter(objet, f);
                faits++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { refus = e.Message; }
        Message = $"{Mots.Nombre(faits, "papier ajouté", "papiers ajoutés")} ; l'original n'a pas bougé." + (refus.Length > 0 ? $" Refusé : {refus}" : "");
        Lire();
    }

    /// <summary>Referme la fiche sans rien garder de ce qui y a été tapé.</summary>
    internal void Annuler()
    {
        Message = "";
        if (Demonstration.Active)
            Montrer(Demonstration.Papiers());
        else
            Lire();
    }

    internal void Retirer(ObjetAchete objet)
    {
        if (Essai())
            return;
        if (Directory.Exists(objet.Dossier))
            EnvoiCorbeille.Demander("Papiers du PC", [(objet.Dossier, new DirectoryInfo(objet.Dossier).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length))]);
        Lire();
    }

    private bool Essai()
    {
        if (!Demonstration.Active && !Produit.DonneesDEssai)
            return false;
        Message = "Données d'essai : rien n'est posé.";
        return true;
    }
}

/// <summary>Prévient une fois quand une garantie va finir.</summary>
internal static class VeilleGaranties
{
    private static System.Windows.Threading.DispatcherTimer? _minuteur;

    public static void Demarrer()
    {
        _minuteur = new() { Interval = TimeSpan.FromMinutes(12) };
        _minuteur.Tick += async (_, _) =>
        {
            _minuteur.Interval = TimeSpan.FromHours(12);
            foreach (var (nom, texte) in await Task.Run(Passer))
                Notification.Afficher(nom, texte, PapiersPc.Page);
        };
        _minuteur.Start();
    }

    public static void Arreter() => _minuteur?.Stop();

    private static IReadOnlyList<(string, string)> Passer()
    {
        try
        {
            var jour = DateOnly.FromDateTime(DateTime.Today);
            var rappels = PapiersPc.Rappels(PapiersPc.Lire(PapiersPc.Racine), Preferences.Lire().GarantiesRappelees, jour);
            if (rappels.Count > 0)
                Preferences.Modifier(p => p.GarantiesRappelees = [.. p.GarantiesRappelees.Union(rappels.Select(r => r.Marque)).TakeLast(100)]);
            return rappels.Take(3).Select(r => (r.Objet.Fiche.Nom, PapiersPc.Dire(r.Objet.Fiche, jour))).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Suivi.NoterErreur("papiers du PC", e); return []; }
    }
}
