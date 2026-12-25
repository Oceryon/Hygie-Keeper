using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.RegularExpressions;
using Hygie.Coeur.Securite;
using Hygie.Coeur.Surveillance;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Supervision;

/// <summary>Comment chaque observation se dit, et les petites mesures que plusieurs veilleurs partagent.</summary>
public static partial class CatalogueSupervision
{
    private static string Ou(string valeur) => valeur.Length == 0 ? "rien" : valeur;

    private static string Passage(Changement c) => c.Nature switch
    {
        NatureChangement.Apparu => $"Maintenant : {Ou(c.Apres)}.",
        NatureChangement.Disparu => $"Avant : {Ou(c.Avant)}.",
        _ => $"Avant : {Ou(c.Avant)}. Maintenant : {Ou(c.Apres)}.",
    };

    private static string Majuscule(string mot) => char.ToUpper(mot[0], CultureInfo.GetCultureInfo("fr-FR")) + mot[1..];

    // --- Programmes ---

    private static readonly IdentitesProgrammes Identites = new();

    private static string NomDe(Contexte c, int id) => c.Mesures.Processus().FirstOrDefault(p => p.Id == id)?.Nom ?? "";

    private static IdentiteProgramme Identite(Contexte c, string nom) =>
        Identites.Lire(new EtatProgramme(nom, 0, 0, 1, c.Mesures.Processus().FirstOrDefault(p => p.Nom.Equals(nom, StringComparison.OrdinalIgnoreCase))?.Id ?? 0));

    private static string Nom(Contexte c, string nom) =>
        Identite(c, nom).Description is var description && description.Equals(nom, StringComparison.OrdinalIgnoreCase) ? nom : $"{description} ({nom})";

    private static string? Chemin(Contexte c, string nom) => Identite(c, nom).Chemin;

    private static string PlusGros(Contexte c) => string.Join(", ", c.Mesures.Processus().GroupBy(p => p.Nom)
        .Select(g => (Nom: g.Key, Taille: g.Sum(p => p.MemoireTravail))).OrderByDescending(g => g.Taille).Take(3)
        .Select(g => $"{Nom(c, g.Nom)} {FormatTaille.Texte(g.Taille)}"));

    private static Dictionary<string, double> HorsPremierPlan(Contexte c, IReadOnlyDictionary<string, double> parts)
    {
        var devant = NomDe(c, MesuresCommunes.PremierPlan());
        // dwm dessine le bureau pour tout le monde : sa charge est celle de la fenêtre qu'on regarde.
        return parts.Where(p => !p.Key.Equals(devant, StringComparison.OrdinalIgnoreCase) && !p.Key.Equals("dwm", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static Dictionary<string, double> ParNom(Contexte c, IReadOnlyDictionary<int, double> parts)
    {
        var noms = c.Mesures.Processus().ToDictionary(p => p.Id, p => p.Nom);
        return parts.Where(p => noms.ContainsKey(p.Key)).GroupBy(p => noms[p.Key], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => Math.Min(100, g.Sum(p => p.Value)));
    }

    private static IEnumerable<(string, Vu)> Connexions(Contexte c, Func<Connexion, bool> retenir, Func<string, IEnumerable<Connexion>, Vu> decrire)
    {
        // Le processus 0 porte les connexions déjà fermées.
        var parProgramme = TableConnexions.Lire().Where(x => x.Processus != 0 && retenir(x)).GroupBy(x => NomDe(c, x.Processus)).Where(g => g.Key.Length > 0);
        return parProgramme.Select(g => (g.Key, decrire(g.Key, g)));
    }

    /// <summary>Part du processeur entier prise par chaque programme depuis la lecture précédente.</summary>
    internal sealed class ChargeProcesseur
    {
        private Dictionary<(int, long), TimeSpan> _avant = [];
        private long _instant;

        public Dictionary<string, double> Lire(IReadOnlyList<ProcessusVu> processus, long instant)
        {
            double disponible = _instant == 0 ? 0 : (instant - _instant) * (double)Environment.ProcessorCount;
            var parts = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            if (disponible > 0)
                foreach (var p in processus)
                    if (_avant.TryGetValue((p.Id, p.Creation), out var avant))
                        parts[p.Nom] = parts.GetValueOrDefault(p.Nom) + 100 * (p.Cpu - avant).TotalMilliseconds / disponible;
            _avant = processus.ToDictionary(p => (p.Id, p.Creation), p => p.Cpu);
            _instant = instant;
            return parts;
        }
    }

    /// <summary>Exécutables lancés, chacun regardé une fois. Les numéros du chemin ne comptent pas : une mise à jour n'est pas un inconnu.</summary>
    internal sealed partial class Lancements
    {
        private HashSet<(int, long)> _regardes = [];

        public IEnumerable<(string, Vu)> Lire(IReadOnlyList<ProcessusVu> processus)
        {
            var demande = Programmes.PassageMisesAJour.Recent ? "pendant les mises à jour demandées à Hygie"
                : Programmes.InventaireProgrammes.DesinstallationRecente ? "pendant une désinstallation demandée à Hygie" : null;
            var vus = new List<(string, Vu)>();
            var neufs = processus.Where(p => !_regardes.Contains((p.Id, p.Creation))).ToList();
            _regardes = processus.Select(p => (p.Id, p.Creation)).ToHashSet();
            if (neufs.Count == 0)
                return vus;
            var protege = SondeDossiers.Protege();
            foreach (var p in neufs)
                if (Processus.Chemin(p.Id) is { } chemin && !protege(chemin))
                    vus.Add((Cle(chemin), Decrire(p.Nom, chemin, demande)));
            return vus;
        }

        /// <summary>
        /// Un installateur se déplie chaque fois dans un dossier au nom tiré au sort : là, seul le nom du programme compte,
        /// et pour la journée seulement. N'importe quoi peut s'appeler « setup.exe ».
        /// </summary>
        internal static string Cle(string chemin, DateTime? jour = null) => !EstPassager(chemin) ? Nombres().Replace(chemin, "#")
            : $"temporaire:{Nombres().Replace(Path.GetFileName(chemin), "#")}:{jour ?? DateTime.Today:yyyy-MM-dd}";

        /// <summary>Dossiers temporaires et Téléchargements : là où passent les installateurs, et les programmes malveillants.</summary>
        internal static bool EstPassager(string chemin) =>
            new[] { Path.GetTempPath(), Suggestions.Examen.DossierTelechargements(), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp") }
                .Any(d => Chemins.EstDans(chemin, d.TrimEnd('\\')));

        /// <summary>Une mise à jour lance plusieurs installateurs à la suite : une ligne pour tous, qui les nomme.</summary>
        internal static IEnumerable<Vu> Reunir(IReadOnlyList<Vu> vus)
        {
            var passagers = vus.Where(v => v.Chemin is { } c && EstPassager(c)).ToList();
            if (passagers.Count < 2)
                return vus;
            return vus.Except(passagers).Append(new Vu(passagers.Max(p => p.Gravite), $"{passagers.Count} programmes lancés pour la première fois depuis un dossier temporaire",
                $"{string.Join(", ", passagers.Select(p => Path.GetFileName(p.Chemin)).Distinct())}. Des installateurs, en général.", passagers[0].Chemin));
        }

        /// <param name="demande">Ce qu'Hygie est en train de faire : installateurs et désinstallateurs partent d'un dossier temporaire.</param>
        internal static Vu Decrire(string nom, string chemin, string? demande = null)
        {
            bool douteux = EstPassager(chemin);
            return new Vu(douteux && demande is null ? Gravite.Attention : Gravite.Information, $"Premier lancement de {nom}",
                !douteux ? chemin : $"Depuis {Path.GetDirectoryName(chemin)} : {demande ?? "un installateur, en général"}.", chemin);
        }

        [GeneratedRegex(@"\d+")]
        private static partial Regex Nombres();
    }

    /// <summary>Bureau, Documents, Images… sans ceux qui sont rangés dans un autre.</summary>
    internal static List<string> DossiersPersonnels()
    {
        var dossiers = new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos }
            .Select(Environment.GetFolderPath).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return dossiers.Where(d => !dossiers.Any(autre => autre != d && Chemins.EstDans(d, autre))).ToList();
    }

    // --- Changements et journaux ---

    internal static Vu Tache(Changement c)
    {
        // Un identifiant retiré du chemin y laisse deux barres.
        var nom = c.Cle.Replace(@"\\", @"\");
        return c.Nature switch
        {
            // Les astuces de Windows : une tâche par message, sans programme à lancer.
            NatureChangement.Apparu when c.Apres.Length == 0 && nom.StartsWith(@"SoftLanding\", StringComparison.OrdinalIgnoreCase) =>
                new(Gravite.Information, $"Nouvelle tâche planifiée : {nom}", "Windows s'en sert pour ses conseils et notifications ; elle ne lance aucun programme."),
            NatureChangement.Apparu => new(Gravite.Attention, $"Nouvelle tâche planifiée : {nom}", Signe(c.Apres)),
            NatureChangement.Disparu => new(Gravite.Information, $"Tâche planifiée retirée : {nom}"),
            NatureChangement.Revenu => new(Gravite.Information, $"Tâche planifiée de retour : {nom}", "La même qu'avant : des logiciels retirent et remettent la leur à chaque mise à jour."),
            _ => new(Gravite.Attention, $"Tâche planifiée modifiée : {nom}", Passage(c)),
        };
    }

    /// <summary>Changer de Wi-Fi change de DNS, et le quitter n'apprend rien : seuls des serveurs jamais vus se disent.</summary>
    internal static Vu? DecrireReseau(Changement c)
    {
        if (!c.Cle.StartsWith("Serveurs DNS", StringComparison.Ordinal))
            return new(Gravite.Attention, $"{c.Cle} : modifié", Passage(c));
        return c.Nature is NatureChangement.Disparu or NatureChangement.Revenu ? null
            : new(Gravite.Information, $"{c.Cle} : {c.Apres}", c.Avant.Length == 0 ? "" : $"Avant : {c.Avant}.");
    }

    /// <summary>Un pilote mis à jour arrive sous un nouveau nom, à côté de l'ancien : même fichier dans la réserve de Windows, donc même pilote.</summary>
    internal static Changement? RemplacerPilote(Changement c, IReadOnlyDictionary<string, string> avant, IReadOnlyDictionary<string, string> actuel)
    {
        if (c.Nature == NatureChangement.Modifie || FichierEnReserve(c.Nature == NatureChangement.Disparu ? c.Avant : c.Apres) is not { } fichier)
            return c;
        var autres = (c.Nature == NatureChangement.Disparu ? actuel : avant).Where(a => a.Key != c.Cle && fichier.Equals(FichierEnReserve(a.Value), StringComparison.OrdinalIgnoreCase)).ToList();
        return autres.Count == 0 ? c : c.Nature == NatureChangement.Disparu ? null : c with { Nature = NatureChangement.Modifie, Avant = autres[0].Value };
    }

    /// <summary>Nom du fichier, s'il vient de la réserve de pilotes de Windows, qui n'accepte que les signés.</summary>
    private static string? FichierEnReserve(string valeur) =>
        Releves.Parties(valeur)[^1] is var chemin && chemin.Contains(@"\DriverStore\FileRepository\", StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(chemin) : null;

    /// <summary>Ce qu'Hygie vient de poser elle-même n'apprend rien. La commande doit être exactement l'une des siennes : un nom s'imite.</summary>
    internal static bool EstHygie(Changement c, string? executable = null)
    {
        executable ??= Environment.ProcessPath!;
        var commande = Releves.Parties(c.Nature == NatureChangement.Disparu ? c.Avant : c.Apres)[^1];
        return OuvertureAdministrateur.DossierSur(executable) && new[]
            {
                Installation.ArgumentZone, NettoyagePlanifie.Argument, NettoyagePlanifie.ArgumentMisesAJour, $"{OuvertureAdministrateur.ArgumentTache} $(Arg0)",
            }.Any(a => new[] { executable, OuvertureAdministrateur.Lanceur(executable) }.Any(e => commande.Equals($"\"{e}\" {a}", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Beaucoup de programmes portent leur version dans leur nom : leur mise à jour ressemble à une installation suivie
    /// d'une désinstallation. Le nouveau se dit alors « mis à jour », et le départ de l'ancien se tait.
    /// </summary>
    internal sealed partial class Versions
    {
        private static readonly TimeSpan Delai = TimeSpan.FromHours(6);
        private readonly Dictionary<string, long> _remplaces = new(StringComparer.OrdinalIgnoreCase);

        public Changement? Rapprocher(Changement c, IReadOnlyDictionary<string, string> avant, IReadOnlyDictionary<string, string> actuel)
        {
            if (c.Nature == NatureChangement.Modifie)
                return c;
            var racine = Racine(c.Cle);
            if (c.Nature == NatureChangement.Disparu)
            {
                if (_remplaces.Remove(c.Cle, out long quand) && Environment.TickCount64 - quand < Delai.TotalMilliseconds)
                    return null;
                // Hygie a pu être relancée entre l'arrivée de la nouvelle version et le départ de l'ancienne : elle
                // ne sait plus qu'elle a déjà dit la mise à jour. Le programme est toujours là, dire « désinstallé » tromperait.
                var reste = actuel.Where(a => a.Key != c.Cle && racine.Equals(Racine(a.Key), StringComparison.OrdinalIgnoreCase)).Select(Numero).FirstOrDefault();
                return string.IsNullOrEmpty(reste) ? c : c with { Apres = reste };
            }
            // Plusieurs versions peuvent vivre côte à côte (.NET, Python) : la plus proche est celle qu'on remplace.
            var ancien = avant.Where(a => a.Key != c.Cle && racine.Equals(Racine(a.Key), StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(a => Commun(Numero(a), Numero(new(c.Cle, c.Apres)))).Select(a => a.Key).FirstOrDefault();
            if (ancien is null)
                return c;
            _remplaces[ancien] = Environment.TickCount64;
            return new Changement(NatureChangement.Modifie, racine, avant[ancien], c.Apres);
        }

        /// <summary>« 7-Zip 26.06 (x64) » et « 7-Zip 24.09 (x64) » rendent « 7-Zip (x64) ».</summary>
        internal static string Racine(string nom) => Numeros().Replace(nom, "").Trim();

        private static string Numero(KeyValuePair<string, string> programme) =>
            Numeros().Match(programme.Key) is { Success: true } m ? m.Value.TrimStart(' ', '-', 'v') : programme.Value;

        private static int Commun(string a, string b) => a.Zip(b).TakeWhile(x => x.First == x.Second).Count();

        [GeneratedRegex(@"(\s+-)?\s+v?\d+(\.\d+)+\b")]
        private static partial Regex Numeros();
    }

    /// <summary>La commande, précédée de qui a signé son programme : c'est ce qui aide à reconnaître un nouveau venu.</summary>
    internal static string Signe(string commande)
    {
        var programme = Hygie.Coeur.Demarrage.LigneCommande.Resoudre(Hygie.Coeur.Demarrage.LigneCommande.Executable(commande));
        // La signature de PowerShell ne dit rien du script qu'il lance.
        return programme is null || Hygie.Coeur.Securite.ARecognaitre.EstInterprete(programme) || Hygie.Coeur.Securite.Signatures.Lire(programme).Phrase is not { Length: > 0 } phrase
            ? commande : $"{phrase} {commande}";
    }

    internal static Vu Demarrage(Changement c)
    {
        var nom = Releves.Parties(c.Cle)[^1];
        if (c.Nature == NatureChangement.Disparu)
            return new(Gravite.Information, $"{nom} ne se lance plus au démarrage");
        var apres = c.Apres.Split(Releves.Separateur, 2);
        if (c.Nature == NatureChangement.Apparu)
            return new(Gravite.Attention, $"{nom} se lance maintenant au démarrage", Signe(apres[^1]));
        var avant = c.Avant.Split(Releves.Separateur, 2);
        return avant[0] != apres[0]
            ? new(Gravite.Information, $"{nom} au démarrage : {apres[0]}")
            : new(Gravite.Attention, $"{nom} a changé de commande au démarrage", $"Avant : {avant[^1]}. Maintenant : {apres[^1]}.");
    }

    internal static Vu? Capteur(Changement c)
    {
        if (c.Nature == NatureChangement.Disparu)
            return null;
        var (objet, qui) = (Releves.Parties(c.Cle)[0], Releves.Parties(c.Apres)[^1]);
        var chemin = qui.Contains('\\') ? qui : null;
        var nom = chemin is null ? qui : Path.GetFileNameWithoutExtension(qui);
        long[] avant = Instants(c.Avant), apres = Instants(c.Apres);
        // Windows remet la fin à zéro tant que l'usage dure.
        bool enCours = apres[1] < apres[0];
        var debut = DateTime.FromFileTime(apres[0]);
        var detail = enCours ? "En cours." : $"Pendant {Mots.Duree(TimeSpan.FromTicks(apres[1] - apres[0]))}.";
        if (c.Nature == NatureChangement.Apparu)
            return new(Gravite.Attention, $"{nom} utilise {objet} pour la première fois", detail, chemin, debut);
        if (avant[0] != apres[0])
            return new(Gravite.Information, $"{nom} utilise {objet}", detail, chemin, debut);
        return enCours ? null : new(Gravite.Information, $"{nom} a fini d'utiliser {objet}", detail, chemin, DateTime.FromFileTime(apres[1]));
    }

    private static long[] Instants(string valeur) => valeur.Length == 0 ? [0, 0] : [.. Releves.Parties(valeur).Take(2).Select(v => long.Parse(v, CultureInfo.InvariantCulture))];

    private static Vu? OuvertureADistance(EventRecord e) => SondeJournal.Propriete(e, 2) is { Length: > 0 } origine && origine != "LOCAL"
        ? new(Gravite.Alerte, $"Session ouverte à distance par {SondeJournal.Propriete(e, 0)}", $"Depuis {origine}.") : null;

    /// <summary>
    /// Une ouverture de session ratée (événement 4625). Windows n'écrit que « - » comme compte quand le code PIN est faux.
    /// </summary>
    /// <param name="programme">Le programme qui a demandé, tel que Windows le note.</param>
    /// <param name="aLOuverture">Il venait de s'ouvrir, ou s'est refermé depuis.</param>
    /// <param name="signature">Comment lire la signature d'un programme ; celle de Windows par défaut.</param>
    internal static Vu Refus(string compte, string raison, string genre, string origine, string programme = "", bool aLOuverture = false, Func<string, Signature>? signature = null)
    {
        programme = CheminDuNoyau.Traduire(programme);
        // Edge, Chrome et leurs cousins essaient un mot de passe vide à l'ouverture d'un profil neuf, pour savoir si le compte
        // en a un. Un navigateur ouvert depuis longtemps, lui, a pu demander le mot de passe avant de montrer ceux qu'il garde.
        if (genre == "2" && aLOuverture && EstUnNavigateur(programme, signature ?? Signatures.LireRecente))
            return new(Gravite.Information, $"{NomDuNavigateur(programme)} a vérifié que ton compte a un mot de passe",
                "Il en essaie un vide en ouvrant un profil neuf, et Windows note un refus. Personne n'a cherché à entrer.", programme);
        var quoi = unchecked((uint)(long.TryParse(raison, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code) ? code : 0)) switch
        {
            0xC0000380 => "Code PIN refusé",  // STATUS_SMARTCARD_WRONG_PIN
            0xC0000064 => "Compte inconnu",
            0xC0000072 => "Compte désactivé",
            0xC0000234 => "Compte verrouillé",
            0xC000006A => "Mot de passe refusé",
            _ => compte.Length > 1 ? "Mot de passe refusé" : "Mot de passe ou code PIN refusé",
        };
        var adresse = origine is { Length: > 1 } and not ("127.0.0.1" or "::1") ? origine : "";
        var detail = genre switch
        {
            "10" => adresse.Length > 0 ? $"Par le Bureau à distance, depuis {adresse}." : "Par le Bureau à distance.",
            "3" when adresse.Length > 0 => $"Depuis le réseau, par {adresse}.",
            "2" or "7" or "11" when adresse.Length == 0 => "Au clavier de ce PC : une faute de frappe, ou quelqu'un d'autre devant l'écran.",
            _ => adresse.Length > 0 ? $"Depuis {adresse}." : "",
        };
        if (programme.Length > 1 && !programme.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\", StringComparison.OrdinalIgnoreCase))
            detail = $"Demandé par {Path.GetFileName(programme)}. {(genre is "2" or "7" or "11" ? "" : detail)}".TrimEnd();
        else
            programme = "";
        return new(Gravite.Attention, compte.Length > 1 ? $"{quoi} pour {compte}" : $"{quoi} sur ce PC", detail, programme.Length > 0 ? programme : null);
    }

    private static readonly Dictionary<string, (string Nom, string Signataire)> Navigateurs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge.exe"] = ("Edge", "Microsoft Corporation"), ["chrome.exe"] = ("Chrome", "Google LLC"), ["brave.exe"] = ("Brave", "Brave Software, Inc."),
        ["vivaldi.exe"] = ("Vivaldi", "Vivaldi Technologies AS"), ["opera.exe"] = ("Opera", "Opera Norway AS"),
    };

    private static string NomDuNavigateur(string programme) => Navigateurs[Path.GetFileName(programme)].Nom;

    /// <summary>
    /// Ailleurs que dans Program Files, n'importe quel programme peut prendre ce nom : la signature de l'éditeur tranche.
    /// Chrome s'installe dans le profil quand on refuse les droits d'administrateur, Vivaldi et Opera d'eux-mêmes.
    /// </summary>
    private static bool EstUnNavigateur(string programme, Func<string, Signature> signature) =>
        Navigateurs.TryGetValue(Path.GetFileName(programme), out var navigateur) && Path.IsPathFullyQualified(programme)
        && (new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Any(d => Chemins.EstDans(Path.GetFullPath(programme), Environment.GetFolderPath(d)))
            || signature(programme) is { Etat: EtatSignature.Valide } s && s.Signataire == navigateur.Signataire);

    /// <summary>Windows note le numéro du programme « 0x3f2c ».</summary>
    internal static bool VientDOuvrir(string numero, DateTime quand)
    {
        bool lu = numero.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? int.TryParse(numero.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var id)
            : int.TryParse(numero, NumberStyles.None, CultureInfo.InvariantCulture, out id);
        return lu && Recent(id, quand);
    }

    private static bool Recent(int id, DateTime quand)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(id);
            return quand - p.StartTime < TimeSpan.FromMinutes(2);
        }
        catch (ArgumentException) { return true; }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static Vu Plantage(EventRecord e) => e.Id == 1000
        ? new(Gravite.Attention, $"{SondeJournal.Propriete(e, 0)} a planté", $"Dans {SondeJournal.Propriete(e, 3)}.", SondeJournal.Propriete(e, 10) is { Length: > 0 } chemin ? chemin : null)
        : new(Gravite.Attention, $"{SondeJournal.Propriete(e, 0)} ne répondait plus");

    internal const string PlusDeFaille = " : plus de faille connue";

    internal static Vu? Faille(Changement c)
    {
        if (c.Cle == Releves.BasePresente)
            return null;
        if (c.Nature == NatureChangement.Disparu)
            return new(Gravite.Information, $"{c.Cle}{PlusDeFaille}");
        var (avant, apres) = (Releves.Parties(c.Avant), Releves.Parties(c.Apres));
        if (apres[0].Length > 0 && (c.Nature == NatureChangement.Apparu || avant[0] != apres[0] && apres[0].Split(' ').Except(avant[0].Split(' ')).Any()))
            return new(Gravite.Alerte, $"Des attaquants utilisent une faille de {c.Cle}", "Mets ce logiciel à jour maintenant, ou cesse de t'en servir d'ici là.");
        return c.Nature != NatureChangement.Apparu ? null
            : new(apres[1] == "grave" ? Gravite.Attention : Gravite.Information, $"Faille connue dans {c.Cle}", "La page Sécurité dit laquelle, et quelle version la corrige.");
    }

    internal static Vu? Defender(EventRecord e) => e.Id switch
    {
        1116 => new(Gravite.Alerte, $"Menace détectée : {SondeJournal.Propriete(e, 7)}", ObjetVise(SondeJournal.Propriete(e, 21))),
        1117 => new(Gravite.Attention, $"Menace traitée : {SondeJournal.Propriete(e, 7)}", $"Defender a choisi : {SondeJournal.Propriete(e, 30).ToLower(CultureInfo.CurrentCulture)}. {ObjetVise(SondeJournal.Propriete(e, 21))}"),
        // Tout réglage passe par 5007 ; seules les exclusions ouvrent une brèche.
        5007 => SondeJournal.Propriete(e, 3) is var valeur && valeur.Contains(@"\Exclusions\", StringComparison.OrdinalIgnoreCase)
            ? new(Gravite.Alerte, "L'antivirus ne regarde plus un emplacement", valeur) : null,
        1121 or 1123 or 1126 or 1127 => Hygie.Coeur.Securite.AttaquesBloquees.Decrire(e),
        _ => new(Gravite.Alerte, "Protection de l'antivirus coupée", SondeJournal.Message(e)),
    };

    /// <summary>
    /// Ce que Defender a visé. Il note « file:_C:\... » pour un fichier, et « CmdLine:_... » pour une commande, parfois longue
    /// de plusieurs écrans : sans un mot d'explication, une commande de développement y ressemble à un virus installé.
    /// </summary>
    internal static string ObjetVise(string brut)
    {
        const string Commande = "CmdLine:_";
        if (!brut.StartsWith(Commande, StringComparison.OrdinalIgnoreCase))
            return brut.StartsWith("file:_", StringComparison.OrdinalIgnoreCase) ? brut[6..] : brut;
        var ligne = brut[Commande.Length..].Trim();
        int fin = ligne.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        var programme = fin < 0 ? "" : $" de {Path.GetFileName(ligne[..(fin + 4)].Trim('"'))}";
        return $"Une commande{programme}, pas un fichier. Si tu ne l'as pas lancée, toi ou un de tes outils, cherche d'où elle vient. {(ligne.Length > 160 ? ligne[..160] + "…" : ligne)}";
    }

    private static Vu ErreurGrave(EventRecord e) => e.ProviderName switch
    {
        "Microsoft-Windows-Kernel-Power" => new(Gravite.Alerte, "Le PC s'est éteint sans prévenir", "Coupure de courant, bouton maintenu, ou blocage complet."),
        "Microsoft-Windows-WER-SystemErrorReporting" => new(Gravite.Alerte, "Écran bleu", $"Code {SondeJournal.Propriete(e, 0)}."),
        "disk" => new(Gravite.Alerte, "Erreur de lecture ou d'écriture d'un disque", SondeJournal.Message(e)),
        "Ntfs" or "Microsoft-Windows-Ntfs" => new(Gravite.Alerte, "Structure d'un volume endommagée", SondeJournal.Message(e)),
        "Microsoft-Windows-WHEA-Logger" => new(Gravite.Alerte, "Erreur matérielle", SondeJournal.Message(e)),
        "Display" => new(Gravite.Attention, "Le pilote graphique a cessé de répondre, puis repris", SondeJournal.Message(e)),
        _ => new(Gravite.Information, $"Service arrêté brutalement : {SondeJournal.Propriete(e, 0)}"),
    };

    private static Vu? MiseAJour(EventRecord e) => e.Id == 19
        ? DecrireMiseAJour(SondeJournal.Propriete(e, 0), null)
        : DecrireMiseAJour(SondeJournal.Propriete(e, 1), int.TryParse(SondeJournal.Propriete(e, 0), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code) ? code : 0);

    internal static Vu? DecrireMiseAJour(string nom, int? echec)
    {
        const int ApplicationOuverte = unchecked((int)0x80073D02);
        // « 9NMPJ99VJBWV-Microsoft.YourPhone » : le Store préfixe le nom de son identifiant.
        nom = IdentifiantStore().Replace(nom, "");
        return echec switch
        {
            null when nom.Contains("KB2267602", StringComparison.Ordinal) => null,
            null => new(Gravite.Information, $"Mise à jour posée : {nom}"),
            ApplicationOuverte => new(Gravite.Information, $"Mise à jour remise à plus tard : {nom}", "L'application était ouverte ; Windows réessaiera."),
            _ => new(Gravite.Attention, $"Mise à jour échouée : {nom}", $"Code 0x{echec:X8}. Windows réessaie de lui-même ; à regarder si cela se répète."),
        };
    }

    [GeneratedRegex("^9[A-Z0-9]{11}-")]
    private static partial Regex IdentifiantStore();
}
