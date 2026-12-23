using System.Management;
using System.Runtime.InteropServices;
using Hygie.Coeur.Systeme;
using Microsoft.CSharp.RuntimeBinder;

namespace Hygie.Coeur.Pilotes;

public sealed record PilotePropose(string Id, string Titre, string Fournisseur, string Modele, string Classe, DateTime? Date, long Taille)
{
    /// <summary>Le microprogramme d'une carte mère ou d'un périphérique se met à jour chez son fabricant.</summary>
    public bool EstMicroprogramme => Classe.Equals("Firmware", StringComparison.OrdinalIgnoreCase);
}

/// <param name="Id">Identifiant Windows Update : deux pilotes peuvent porter le même titre.</param>
public sealed record ResultatPilote(string Id, string Titre, bool Reussi, string Message);

public sealed record BilanPilotes(IReadOnlyList<ResultatPilote> Resultats, bool RedemarrageNecessaire);

/// <summary>
/// Pilotes que Windows Update propose sans les avoir installés, par l'agent Windows Update (objet COM
/// Microsoft.Update.Session). Seule source utilisée : aucune base de pilotes non officielle.
/// </summary>
public static class PilotesWindowsUpdate
{
    private const int Reussi = 2;               // orcSucceeded
    private const int ReussiAvecErreurs = 3;    // orcSucceededWithErrors

    /// <summary>Interroge Microsoft : compter de quelques secondes à une minute.</summary>
    public static IReadOnlyList<PilotePropose> Lister()
    {
        dynamic session = Session();
        dynamic trouves = Chercher(session);
        var pilotes = new List<PilotePropose>();
        for (int i = 0; i < (int)trouves.Count; i++)
        {
            dynamic u = trouves.Item(i);
            pilotes.Add(new PilotePropose((string)u.Identity.UpdateID, (string)u.Title, Texte(() => u.DriverProvider), Texte(() => u.DriverModel),
                Texte(() => u.DriverClass), Date(() => u.DriverVerDate), (long)(decimal)u.MaxDownloadSize));
        }
        return pilotes;
    }

    /// <summary>Télécharge et installe les pilotes choisis. Exige les droits administrateur.</summary>
    public static BilanPilotes Installer(IReadOnlyCollection<string> ids, IProgress<string>? progression = null)
    {
        dynamic session = Session();
        dynamic trouves = Chercher(session);
        var resultats = new List<ResultatPilote>();
        bool redemarrer = false;
        for (int i = 0; i < (int)trouves.Count; i++)
        {
            dynamic pilote = trouves.Item(i);
            string id = pilote.Identity.UpdateID;
            if (!ids.Contains(id))
                continue;
            string titre = pilote.Title;
            try
            {
                if (!(bool)pilote.EulaAccepted)
                    pilote.AcceptEula();
                dynamic lot = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl")!)!;
                lot.Add(pilote);

                progression?.Report($"Téléchargement : {titre}…");
                dynamic telechargeur = session.CreateUpdateDownloader();
                telechargeur.Updates = lot;
                int code = (int)telechargeur.Download().ResultCode;
                if (code is not (Reussi or ReussiAvecErreurs))
                {
                    resultats.Add(new ResultatPilote(id, titre, false, $"téléchargement refusé (code {code})"));
                    continue;
                }
                progression?.Report($"Installation : {titre}…");
                dynamic installateur = session.CreateUpdateInstaller();
                installateur.Updates = lot;
                dynamic bilan = installateur.Install();
                code = (int)bilan.ResultCode;
                redemarrer |= (bool)bilan.RebootRequired;
                resultats.Add(new ResultatPilote(id, titre, code == Reussi, code == Reussi ? "installé" : $"installation échouée (code {code}, 0x{(int)bilan.HResult:X8})"));
            }
            catch (Exception e) when (ErreurWindows.Est(e))
            {
                resultats.Add(new ResultatPilote(id, titre, false, $"{e.Message.Trim()} (0x{e.HResult:X8})"));
            }
        }
        return new BilanPilotes(resultats, redemarrer);
    }

    private static dynamic Session()
    {
        dynamic session = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.Session")
            ?? throw new InvalidOperationException("L'agent Windows Update est introuvable."))!;
        session.ClientApplicationID = "Hygie";
        return session;
    }

    private static dynamic Chercher(dynamic session) =>
        session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Driver'").Updates;

    private static string Texte(Func<object?> lire)
    {
        try { return lire() as string ?? ""; }
        catch (Exception e) when (ErreurWindows.Est(e)) { return ""; }
    }

    private static DateTime? Date(Func<object?> lire)
    {
        try { return lire() is DateTime d ? d : null; }
        catch (Exception e) when (ErreurWindows.Est(e)) { return null; }
    }
}

/// <summary>Pilote d'une carte graphique en service, et la page officielle où chercher le suivant.</summary>
public sealed record PiloteGraphique(string Carte, string Version, DateTime? Date, string? Logiciel, string? PageOfficielle)
{
    public const int MoisAvantAlerte = 3;

    public bool EstDate(DateTime aujourdhui) => Date is { } d && d.AddMonths(MoisAvantAlerte) < aujourdhui;
}

public static class PilotesGraphiques
{
    private const string ClasseAffichage = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static IReadOnlyList<PiloteGraphique> Lire()
    {
        var pilotes = new List<PiloteGraphique>();
        using var recherche = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController");
        foreach (ManagementObject carte in recherche.Get())
            using (carte)
            {
                var id = carte["PNPDeviceID"] as string ?? "";
                // Les écrans virtuels (bureau à distance, logiciels de capture) n'ont pas de pilote à suivre.
                if (!id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
                    continue;
                var nom = carte["Name"] as string ?? "Carte graphique";
                DateTime? date = carte["DriverDate"] is string brut ? ManagementDateTimeConverter.ToDateTime(brut) : null;
                pilotes.Add(new PiloteGraphique(nom, carte["DriverVersion"] as string ?? "", date, Radeon(nom),
                    id.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase) ? PilotesMateriel.PageRadeon(nom) ?? Page(id) : Page(id)));
            }
        return pilotes;
    }

    /// <summary>Page de téléchargement du fabricant, d'après l'identifiant PCI de la carte.</summary>
    internal static string? Page(string identifiantPci)
    {
        var id = identifiantPci.ToUpperInvariant();
        return id.Contains("VEN_1002") ? "https://www.amd.com/fr/support/download/drivers.html"
            : id.Contains("VEN_10DE") ? "https://www.nvidia.com/fr-fr/drivers/"
            : id.Contains("VEN_8086") ? "https://www.intel.fr/content/www/fr/fr/support/detect.html"
            : null;
    }

    /// <summary>Version commerciale d'AMD Software, plus parlante que celle du pilote.</summary>
    private static string? Radeon(string carte)
    {
        using var classe = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(ClasseAffichage);
        foreach (var nom in classe?.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsAsciiDigit)) ?? [])
            using (var cle = classe!.OpenSubKey(nom))
                if (cle?.GetValue("DriverDesc") as string == carte && cle.GetValue("RadeonSoftwareVersion") is string version)
                    return $"AMD Software {version}";
        return null;
    }
}
