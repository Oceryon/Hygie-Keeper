using System.Globalization;
using System.Management;
using System.Text;
using Hygie.Coeur.Optimisation;
using Hygie.Coeur.Pilotes;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Entretien;

public enum ResultatEssai { PasEssaye, Marche, Defaut }

/// <summary>Ce que Windows sait du PC, avant d'en dire quoi que ce soit.</summary>
/// <param name="Batteries">Nulle si la lecture a échoué ; vide pour un PC fixe.</param>
/// <param name="Active">Nul si Windows ne le dit pas.</param>
/// <param name="Organisation">Le lien trouvé avec une entreprise ou une école ; vide sans.</param>
public sealed record ReleveExamen(IReadOnlyList<EtatBatterie>? Batteries, IReadOnlyList<SanteDisque> Disques, bool? Active, string Organisation,
    IReadOnlyList<PeripheriqueEnPanne> EnPanne, IReadOnlyList<Plantage> Plantages, DateTime? Installe);

/// <summary>
/// Faire le tour d'un PC d'occasion avant de l'acheter, ou d'un PC neuf avant la fin du délai de retour : ce que Windows en
/// dit, et ce que seuls les yeux et les oreilles peuvent dire. Pas de note : une liste de faits, et une fiche à garder.
/// </summary>
public static class ExamenMateriel
{
    private const int Jours = 30;
    private const string Windows = "55c92734-d682-4d71-983e-d6ec3f16059f";

    public static async Task<(ReleveExamen Releve, IReadOnlyList<string> NonLus)> LireAsync(CancellationToken jeton)
    {
        IReadOnlyList<EtatBatterie>? batteries = null;
        try { batteries = await Batterie.LireAsync(jeton); }
        catch (Exception e) when (ErreurWindows.Est(e) || e is System.ComponentModel.Win32Exception) { Suivi.NoterErreur("examen", e); }
        return await Task.Run(() =>
        {
            var lectures = new Lectures("examen");
            var releve = new ReleveExamen(batteries, lectures.Essayer("les disques", SanteDisques.Lire, []), lectures.Essayer<bool?>("la licence de Windows", () => EstActive(), null),
                lectures.Essayer("le lien avec une organisation", () => Organisation(Registry.LocalMachine) is { Length: > 0 } lien ? lien : Domaine(), ""), lectures.Essayer("les appareils en erreur", PilotesMateriel.EnPanne, []),
                lectures.Essayer("les journaux de Windows", () => Entretien.Plantages.Lire(DateTime.Now.AddDays(-Jours)), []), lectures.Essayer<DateTime?>("la date d'installation", () => InstalleLe(), null));
            return (releve, lectures.Manquees);
        }, jeton);
    }

    private static bool? EstActive()
    {
        using var recherche = new ManagementObjectSearcher($"SELECT LicenseStatus FROM SoftwareLicensingProduct WHERE ApplicationID = '{Windows}' AND PartialProductKey IS NOT NULL");
        bool? active = null;
        foreach (ManagementObject o in recherche.Get())
            using (o)
                active = active == true || Convert.ToInt32(o["LicenseStatus"], CultureInfo.InvariantCulture) == 1;
        return active;
    }

    private static DateTime? InstalleLe()
    {
        using var cle = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return cle?.GetValue("InstallDate") is int secondes && secondes > 0 ? DateTimeOffset.FromUnixTimeSeconds(secondes).LocalDateTime : null;
    }

    /// <summary>
    /// Un PC d'entreprise ou d'école revendu sans avoir été libéré se reverrouille à la réinstallation. Trois traces : le
    /// déploiement automatique (Autopilot), l'inscription à une gestion à distance, le compte de l'organisation.
    /// </summary>
    internal static string Organisation(RegistryKey machine)
    {
        using (var autopilot = machine.OpenSubKey(@"SOFTWARE\Microsoft\Provisioning\Diagnostics\Autopilot"))
            if (autopilot?.GetValue("CloudAssignedTenantDomain") is string { Length: > 0 } domaine)
                return domaine;
        using (var inscriptions = machine.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments"))
            foreach (var nom in inscriptions?.GetSubKeyNames() ?? [])
            {
                using var i = inscriptions!.OpenSubKey(nom);
                if (i?.GetValue("ProviderID") is "MS DM Server" && i.GetValue("EnrollmentState") is 1)
                    return i.GetValue("UPN") is string { Length: > 0 } compte && compte.Contains('@') ? compte[(compte.IndexOf('@') + 1)..] : "une organisation";
            }
        using (var liens = machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CloudDomainJoin\JoinInfo"))
            foreach (var nom in liens?.GetSubKeyNames() ?? [])
            {
                using var l = liens!.OpenSubKey(nom);
                if (l?.GetValue("UserEmail") is string compte && compte.Contains('@'))
                    return compte[(compte.IndexOf('@') + 1)..];
            }
        return "";
    }

    /// <summary>Le réseau d'entreprise à l'ancienne ; vide pour un PC personnel.</summary>
    private static string Domaine()
    {
        using var recherche = new ManagementObjectSearcher("SELECT PartOfDomain, Domain FROM Win32_ComputerSystem");
        foreach (ManagementObject o in recherche.Get())
            using (o)
                if (o["PartOfDomain"] is true)
                    return o["Domain"] as string ?? "un domaine";
        return "";
    }

    public static IReadOnlyList<Constat> Juger(ReleveExamen r, DateTime maintenant)
    {
        var constats = new List<Constat>();
        if (r.Organisation.Length > 0)
            constats.Add(new("Appartient à une organisation", $"Ce PC est lié à {r.Organisation}.", Niveau.Alerte,
                "Il peut se verrouiller à la prochaine réinstallation. Avant d'acheter, demande au vendeur que l'organisation le retire de ses appareils, et vérifie en le réinitialisant."));
        if (r.Active is { } active)
            constats.Add(active ? new("Licence de Windows", "Windows est activé.", Niveau.Bon)
                : new("Licence de Windows", "Windows n'est pas activé.", Niveau.Alerte, "Compte le prix d'une licence, ou demande au vendeur de l'activer devant toi : Paramètres, Système, Activation."));
        foreach (var b in r.Batteries ?? [])
            constats.Add(new("Batterie", $"{b.Sante} % de sa capacité d'origine : {b.Detail}.", b.Sante >= 80 ? Niveau.Bon : b.Sante >= 60 ? Niveau.Information : Niveau.Alerte, b.Avis));
        foreach (var d in r.Disques)
        {
            var detail = $"{FichePc.Net(d.Nom)}, {FormatTaille.Texte(d.Taille)}, état : {d.Sante.ToLowerInvariant()}" + (d.Usure is { } u ? $", usé à {u} %" : "") + (d.HeuresFonctionnement is { } h ? $", {h:N0} heures de marche" : "") + ".";
            constats.Add(new($"Disque {d.Type}".Trim(), detail, d.Alerte || d.Usure >= 90 ? Niveau.Alerte : d.Usure >= 60 ? Niveau.Information : Niveau.Bon,
                d.Alerte ? "Windows le dit abîmé : il faudra le remplacer." : d.Remarque ?? ""));
        }
        constats.Add(r.EnPanne.Count == 0 ? new("Appareils", "Windows n'en signale aucun en erreur.", Niveau.Bon)
            : new("Appareils", string.Join(" ; ", r.EnPanne.Take(5).Select(p => $"{p.Nom} : {PilotesMateriel.Probleme(p.Code)}")), Niveau.Alerte, "Souvent un pilote manquant après une réinstallation ; parfois une pièce qui ne marche plus. Installe les pilotes, puis regarde de nouveau."));
        constats.Add(Pannes(r, maintenant));
        return [.. constats.OrderByDescending(c => c.Niveau == Niveau.Alerte)];
    }

    /// <summary>Un Windows réinstallé la veille n'a rien vu : son silence ne vaut pas un bon passé.</summary>
    private static Constat Pannes(ReleveExamen r, DateTime maintenant)
    {
        int bleus = r.Plantages.Count(p => p.Nature == NaturePlantage.EcranBleu), coupures = r.Plantages.Count(p => p.Nature == NaturePlantage.CoupureBrutale);
        if (bleus + coupures > 0)
            return new("Écrans bleus et coupures", $"{Mots.Nombre(bleus, "écran bleu", "écrans bleus")} et {Mots.Nombre(coupures, "coupure")} en {Jours} jours.", bleus > 0 ? Niveau.Alerte : Niveau.Information,
                bleus > 0 ? "Demande au vendeur ce qu'il en sait : la mémoire, un pilote ou une pièce qui chauffe." : "Une panne de courant ou un appui long sur le bouton suffit ; plusieurs par semaine disent autre chose.");
        return r.Installe is { } d && maintenant - d < TimeSpan.FromDays(14)
            ? new("Écrans bleus et coupures", $"Aucun, mais Windows n'est installé que depuis le {d:dd/MM/yyyy} : ce qui s'est passé avant ne se lit plus.", Niveau.Information)
            : new("Écrans bleus et coupures", $"Aucun en {Jours} jours.", Niveau.Bon);
    }

    /// <summary>La fiche à garder. Ni numéro de série, ni nom : rien qui dise à qui est le PC.</summary>
    public static string EnTexte(DateTime date, IReadOnlyList<ThemeFiche> fiche, IReadOnlyList<Constat> constats, IReadOnlyList<(string Nom, ResultatEssai Resultat)> essais, string remarques)
    {
        var texte = new StringBuilder($"Examen du PC, le {date:dd/MM/yyyy à HH:mm}, par Hygie Keeper\r\n\r\n");
        texte.Append(FichePc.EnTexte(fiche)).Append("\r\nCe que dit Windows\r\n");
        foreach (var c in constats)
            texte.Append($"- {c.Sujet} : {c.Detail}\r\n");
        texte.Append("\r\nCe que j'ai essayé\r\n");
        foreach (var (nom, resultat) in essais)
            texte.Append($"- {nom} : {Dire(resultat)}\r\n");
        if (remarques.Trim().Length > 0)
            texte.Append($"\r\nRemarques\r\n{remarques.Trim()}\r\n");
        return texte.ToString();
    }

    internal static string Dire(ResultatEssai r) => r switch { ResultatEssai.Marche => "marche", ResultatEssai.Defaut => "défaut", _ => "pas essayé" };
}
