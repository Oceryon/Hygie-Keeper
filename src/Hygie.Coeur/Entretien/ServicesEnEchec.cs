using System.ComponentModel;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text;
using Hygie.Coeur.Demarrage;
using Hygie.Coeur.Systeme;
using Microsoft.Win32;

namespace Hygie.Coeur.Entretien;

/// <summary>Un échec de service noté par Windows.</summary>
/// <param name="Cle">Nom interne du service, quand Windows le donne.</param>
/// <param name="Code">Code d'erreur, quand il y en a un.</param>
public sealed record EchecService(DateTime Date, string Nom, string? Cle, int Numero, int? Code);

/// <param name="Demarrages">Nombre de démarrages du PC où il a échoué, sur <paramref name="Sur"/> depuis son premier échec.</param>
/// <param name="DeWindows">Livré avec Windows : rien à désinstaller ni à mettre à jour à part.</param>
public sealed record ServiceEnEchec(string Nom, string? Cle, int Demarrages, int Sur, DateTime Premier, DateTime Dernier, int Numero, int? Code, bool DeWindows, bool EstPilote)
{
    public string Constat => (Demarrages == Sur ? "Échoue à chaque démarrage" : $"A échoué à {Demarrages} démarrages sur {Sur}") + $" depuis le {Premier:dd/MM/yyyy}.";

    public string Motif => Numero switch
    {
        7009 => "Il n'a pas répondu à temps.",
        7022 => "Il reste bloqué pendant son démarrage.",
        7031 or 7034 => "Il s'arrête tout seul, sans prévenir.",
        _ when Code is { } c => ServicesEnEchec.Dire(c),
        _ when EstPilote => "Ce pilote ne se charge pas.",
        _ => "",
    };

    public string Conseil => DeWindows ? "Il fait partie de Windows. Si rien ne te manque, ce n'est pas grave ; sinon, « Réparer les fichiers de Windows » (Mises à jour, onglet Windows Update)."
        : EstPilote ? "Souvent le reste d'un programme désinstallé : l'onglet Démarrage de la page Programmes dit s'il manque son fichier."
        : "Mets à jour le programme qui l'a posé. Si tu ne t'en sers plus, l'onglet Démarrage de la page Programmes permet de le passer en manuel.";
}

/// <summary>
/// Windows note chaque échec de service, et n'en dit rien : le même peut échouer à chaque démarrage pendant des mois.
/// On les rapproche des démarrages du PC pour séparer l'incident d'un jour de la panne installée.
/// </summary>
public static class ServicesEnEchec
{
    private const int Maximum = 4000;

    /// <summary>« dam » ne sert qu'aux appareils à veille connectée ; ailleurs, il refuse de se charger et Windows le note, partout.</summary>
    private static readonly HashSet<string> Attendus = new(["dam"], StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ServiceEnEchec> Lire(DateTime depuis)
    {
        var echecs = new List<EchecService>();
        var demarrages = new List<DateTime>();
        var quand = depuis.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        using var lecteur = new EventLogReader(new EventLogQuery("System", PathType.LogName,
            "*[System[((Provider[@Name='Service Control Manager'] and (EventID=7000 or EventID=7009 or EventID=7022 or EventID=7023 or EventID=7024 or EventID=7026 or EventID=7031 or EventID=7034))"
            + $" or (Provider[@Name='Microsoft-Windows-Kernel-General'] and EventID=12)) and TimeCreated[@SystemTime > '{quand}']]]"));
        for (int i = 0; i < Maximum && lecteur.ReadEvent() is { } e; i++)
            using (e)
                if (e.Id == 12)
                    demarrages.Add(e.TimeCreated ?? DateTime.Now);
                else
                    echecs.AddRange(Decrire(e.Id, e.TimeCreated ?? DateTime.Now, e.Properties.Select(p => p.Value).ToList()));
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        return Regrouper(echecs, demarrages, s => EstDeWindows(machine, s));
    }

    /// <summary>
    /// 7000, 7023, 7024 : nom, code. 7009 : délai, nom. 7022, 7031, 7034 : nom. 7026 : les noms internes des pilotes, un
    /// par ligne. Le nom interne d'un service suit en binaire quand il y est.
    /// </summary>
    internal static IEnumerable<EchecService> Decrire(int numero, DateTime date, IReadOnlyList<object?> p)
    {
        string Rang(int i) => i < p.Count ? Convert.ToString(p[i], CultureInfo.InvariantCulture)?.Trim() ?? "" : "";
        if (numero == 7026)
            return Rang(0).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(n => !Attendus.Contains(n)).Select(n => new EchecService(date, n, n, numero, null));
        var nom = Rang(numero == 7009 ? 1 : 0);
        var cle = p.OfType<byte[]>().LastOrDefault() is { Length: > 2 } octets ? Encoding.Unicode.GetString(octets).TrimEnd('\0') : null;
        // Selon la version de Windows, ce binaire porte autre chose après le nom : « Nom/4 ».
        cle = cle?.Split('/')[0];
        return nom.Length == 0 ? [] : [new(date, nom, string.IsNullOrWhiteSpace(cle) || cle.Any(char.IsControl) ? null : cle, numero, numero is 7000 or 7023 or 7024 ? Code(Rang(1)) : null)];
    }

    /// <summary>« %%1053 », ou un HRESULT écrit en décimal sans signe.</summary>
    private static int? Code(string texte) =>
        long.TryParse(texte.TrimStart('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= uint.MaxValue ? unchecked((int)n) : null;

    internal static string Dire(int code)
    {
        var texte = new Win32Exception(code).Message.TrimEnd('.', ' ');
        return $"{texte} (code {(code < 0 ? $"0x{code:X8}" : code.ToString(CultureInfo.InvariantCulture))}).";
    }

    /// <summary>
    /// Ne garde que ce qui échoue encore, et souvent : à trois démarrages au moins, dont l'un des trois derniers, et à la
    /// moitié de ceux qui ont suivi le premier échec.
    /// </summary>
    internal static IReadOnlyList<ServiceEnEchec> Regrouper(IReadOnlyList<EchecService> echecs, IReadOnlyList<DateTime> demarrages, Func<EchecService, bool> deWindows)
    {
        var debuts = demarrages.Order().ToList();
        // Le démarrage qui précède l'échec. Quelques secondes de marge : l'horloge se recale pendant l'allumage.
        int Session(DateTime d) => debuts.FindLastIndex(b => b <= d.AddSeconds(5));
        return echecs.GroupBy(e => e.Cle ?? e.Nom, StringComparer.OrdinalIgnoreCase).Select(g =>
            {
                var sessions = g.Select(e => Session(e.Date)).Where(s => s >= 0).ToHashSet();
                if (sessions.Count < 3 || sessions.Max() < debuts.Count - 3)
                    return null;
                int sur = debuts.Count - sessions.Min();
                if (sessions.Count * 2 < sur)
                    return null;
                var dernier = g.MaxBy(e => e.Date)!;
                // 7009 (« pas répondu à temps ») et 7000 vont par deux : le premier en dit plus.
                var parlant = g.Where(e => Session(e.Date) == Session(dernier.Date)).OrderBy(e => e.Numero == 7009 ? 0 : 1).ThenByDescending(e => e.Date).First();
                return new ServiceEnEchec(dernier.Nom, dernier.Cle, sessions.Count, sur, g.Min(e => e.Date), dernier.Date, parlant.Numero, parlant.Code, deWindows(dernier), dernier.Numero == 7026);
            })
            .OfType<ServiceEnEchec>().OrderBy(s => s.DeWindows).ThenByDescending(s => s.Demarrages).ToList();
    }

    private static bool EstDeWindows(RegistryKey machine, EchecService echec)
    {
        try
        {
            using var cle = echec.Cle is { } nom ? machine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{nom}") : null;
            if (cle?.GetValue("ImagePath") is not string image)
                return false;
            var executable = LigneCommande.Resoudre(LigneCommande.Executable(ServicesTiers.NormaliserChemin(image)));
            return ServicesTiers.EstMicrosoft(GestionnaireDemarrage.Editeur(executable), executable);
        }
        catch (Exception e) when (ErreurWindows.Est(e)) { return false; }
    }
}
