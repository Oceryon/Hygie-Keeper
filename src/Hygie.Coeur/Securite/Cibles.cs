using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Hygie.Coeur.Programmes;

namespace Hygie.Coeur.Securite;

/// <summary>Un logiciel de ce PC, prêt à être cherché dans la base.</summary>
/// <param name="Produits">Ses noms dans la base, « éditeur:produit » ; vides, ils se devinent par le nom et l'éditeur.</param>
internal sealed record Cible(string Nom, string Version, string Editeur, IReadOnlyList<string> Produits, bool Esr = false)
{
    public bool EstWindows => Produits.Count == 1 && Produits[0].StartsWith("microsoft:windows_1", StringComparison.Ordinal);
}

/// <summary>
/// Relie un programme installé à son nom dans la base du NIST, qui n'est jamais celui que Windows affiche. Un mauvais
/// rapprochement ferait peur pour rien : sans certitude, le programme reste « non reconnu ».
/// </summary>
internal static partial class Cibles
{
    /// <summary>Ceux que le rapprochement automatique manquerait. Le nom se lit sans numéro de version ni parenthèses.</summary>
    private static readonly (Regex Nom, string[] Produits)[] Connus = new (string, string[])[]
    {
        ("^7-Zip$", ["7-zip:7-zip"]),
        ("^Microsoft Edge$", ["microsoft:edge_chromium"]),
        ("^Mozilla Firefox( ESR)?$", ["mozilla:firefox", "mozilla:firefox_esr"]),
        ("^Mozilla Thunderbird( ESR)?$", ["mozilla:thunderbird"]),
        ("^Microsoft Visual Studio Code", ["microsoft:visual_studio_code"]),
        ("^Visual Studio (Community|Professional|Enterprise|Build Tools) (?<an>20\\d\\d)$", ["microsoft:visual_studio_${an}"]),
        ("^Git$", ["git-scm:git", "git:git", "gitforwindows:git"]),
        ("^Notepad\\+\\+$", ["notepad-plus-plus:notepad++"]),
        ("^Python$", ["python:python", "python:cpython"]),
        ("^Pandoc$", ["jgm:pandoc"]),
        ("^Poppler$", ["freedesktop:poppler"]),
        ("^Steam$", ["valvesoftware:steam", "valvesoftware:steam_client"]),
        ("^WinRAR", ["rarlab:winrar"]),
        ("^(Zoom|Zoom Workplace)$", ["zoom:zoom", "zoom:workplace_desktop", "zoom:workplace", "zoom:meetings"]),
        ("^Adobe Acrobat( Reader)?( DC)?$", ["adobe:acrobat_dc", "adobe:acrobat_reader_dc"]),
        ("^PowerShell( 7)?$", ["microsoft:powershell"]),
        ("^PowerToys", ["microsoft:powertoys"]),
        ("^Oracle (VM )?VirtualBox$", ["oracle:vm_virtualbox", "oracle:virtualbox"]),
        ("^VMware (Workstation|Player)", ["vmware:workstation", "vmware:workstation_player"]),
        ("^Docker Desktop$", ["docker:desktop", "docker:docker_desktop"]),
        ("^PuTTY", ["putty:putty"]),
        ("^FileZilla( Client)?$", ["filezilla-project:filezilla_client", "filezilla-project:filezilla"]),
        ("^KeePass Password Safe", ["keepass:keepass"]),
        ("^KeePassXC$", ["keepassxc:keepassxc"]),
        ("^calibre", ["calibre-ebook:calibre"]),
        ("^FastStone Image Viewer$", ["faststone:image_viewer"]),
        ("^ImageMagick", ["imagemagick:imagemagick"]),
        ("^GPL Ghostscript$", ["artifex:ghostscript"]),
        ("^Foxit (PDF )?Reader$", ["foxit:pdf_reader"]),
        ("^Foxit (PDF Editor|PhantomPDF)", ["foxit:pdf_editor"]),
        ("^PDF-XChange Editor$", ["pdf-xchange:pdf-xchange_editor"]),
        ("^SumatraPDF$", ["sumatrapdfreader:sumatrapdf"]),
        ("^TeamViewer$", ["teamviewer:teamviewer", "teamviewer:remote", "teamviewer:full_client"]),
        ("^NVIDIA .*(Pilote graphique|Graphics Driver)", ["nvidia:gpu_display_driver"]),
        ("^Greenshot$", ["getgreenshot:greenshot"]),
        ("^Joplin$", ["joplin_project:joplin", "joplinapp:joplin"]),
        ("^UltraVNC$", ["uvnc:ultravnc"]),
        ("^Cursor( \\(User\\))?$", ["anysphere:cursor"]),
        ("^Tor Browser$", ["torproject:tor_browser"]),
        ("^Rufus$", ["akeo:rufus"]),
        ("^TortoiseSVN$", ["tigris:tortoisesvn"]),
        ("^Nextcloud$", ["nextcloud:desktop"]),
        ("^Inkscape$", ["inkscape:inkscape"]),
    }.Select(c => (new Regex(c.Item1, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), c.Item2)).ToArray();

    /// <summary>Windows, les moteurs .NET posés à côté des programmes, et les programmes installés.</summary>
    public static IReadOnlyList<Cible> Systeme() =>
        [.. Windows(), .. DotNet(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared")),
         .. Installes(new InventaireProgrammes(SourcesProgrammes.Systeme()).Lister())];

    private static IEnumerable<Cible> Windows()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var cle = machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        if (cle?.GetValue("DisplayVersion") is string edition && cle.GetValue("CurrentBuildNumber") is string texte && int.TryParse(texte, out int construction))
            yield return Windows(edition, construction, cle.GetValue("UBR") as int? ?? 0);
    }

    internal static Cible Windows(string edition, int construction, int revision)
    {
        int generation = construction >= 22000 ? 11 : 10;
        return new($"Windows {generation} {edition}", $"10.0.{construction}.{revision}", "Microsoft", [$"microsoft:windows_{generation}_{edition.ToLowerInvariant()}"]);
    }

    /// <summary>Beaucoup sont posés par d'autres programmes, et Windows ne les montre pas : leur dossier, lui, dit tout.</summary>
    internal static IEnumerable<Cible> DotNet(string partages)
    {
        foreach (var (dossier, nom, produit) in new[] { ("Microsoft.NETCore.App", ".NET", "microsoft:.net"), ("Microsoft.AspNetCore.App", "ASP.NET Core", "microsoft:asp.net_core") })
            if (Directory.Exists(Path.Combine(partages, dossier)))
                foreach (var version in Directory.EnumerateDirectories(Path.Combine(partages, dossier)).Select(Path.GetFileName).Where(v => Numero(v) is not null))
                    yield return new($"{nom} {version}", version!, "Microsoft", [produit]);
    }

    internal static IEnumerable<Cible> Installes(IEnumerable<ProgrammeInstalle> programmes)
    {
        foreach (var p in programmes)
        {
            // Vus par leur dossier, ci-dessus ; leur version affichée n'est pas la bonne.
            if (p.Nom.Contains(".NET", StringComparison.Ordinal) && p.Editeur?.Contains("Microsoft", StringComparison.Ordinal) == true)
                continue;
            var nom = Racine(p.Nom);
            var dansLeNom = NumeroDansLeNom().Match(p.Nom) is { Success: true } m ? m.Value : "";
            // Python déclare « 3.14.11150.0 » pour 3.14.11 : le nom dit vrai.
            var version = nom == "Python" ? dansLeNom : p.Version is { Length: > 0 } v && Numero(v) is not null ? v : dansLeNom;
            if (Numero(version) is null)
                continue;
            yield return new(p.Nom, version, p.Editeur ?? "", Reconnaitre(nom), p.Nom.Contains(" ESR", StringComparison.Ordinal));
        }
    }

    internal static string[] Reconnaitre(string nom)
    {
        foreach (var (motif, produits) in Connus)
            if (motif.Match(nom) is { Success: true } m)
                return produits.Select(p => p.Replace("${an}", m.Groups["an"].Value)).ToArray();
        return [];
    }

    /// <summary>« 7-Zip 26.06 (x64) » rend « 7-Zip ».</summary>
    internal static string Racine(string nom) => Espaces().Replace(NumeroDansLeNom().Replace(Parentheses().Replace(nom, " "), " "), " ").Trim(' ', '-');

    /// <summary>
    /// Vrai si ce produit de la base est ce programme : même nom, et un éditeur qui se retrouve dans celui déclaré à
    /// Windows. La base connaît deux « Thorium » : l'un lit des livres, l'autre analyse des virus.
    /// </summary>
    internal static bool Correspond(Cible cible, string produit)
    {
        if (cible.Produits.Count > 0)
            return cible.Produits.Contains(produit, StringComparer.Ordinal);
        int separateur = produit.IndexOf(':');
        var (editeur, nom) = (Serre(produit[..separateur]), Serre(produit[(separateur + 1)..]));
        var (declare, affiche) = (Serre(cible.Editeur), Serre(Racine(cible.Nom)));
        if (editeur.Length < 3 || nom.Length < 3 || affiche != nom && affiche != editeur + nom)
            return false;
        return declare.Contains(editeur, StringComparison.Ordinal) || editeur == nom;
    }

    private static string Serre(string texte) => string.Concat(texte.Normalize(NormalizationForm.FormD).Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    /// <summary>Les nombres d'un numéro de version ; nul s'il n'en est pas un, ou s'il porte des lettres qu'on ne sait pas comparer.</summary>
    internal static long[]? Numero(string? version)
    {
        var m = Debut().Match(version ?? "");
        if (!m.Success)
            return null;
        var nombres = m.Groups[1].Value.Split('.', '-').Select(n => long.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1).ToArray();
        return nombres.Contains(-1) ? null : nombres;
    }

    internal static int Comparer(long[] a, long[] b)
    {
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
            if ((i < a.Length ? a[i] : 0).CompareTo(i < b.Length ? b[i] : 0) is not 0 and var ecart)
                return ecart;
        return 0;
    }

    [GeneratedRegex(@"^\s*[vV]?(\d+(?:[.\-]\d+)*)(?=$|\s|\()")]
    private static partial Regex Debut();

    [GeneratedRegex(@"(?<=\s)v?\d+(\.\d+)+\S*")]
    private static partial Regex NumeroDansLeNom();

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Parentheses();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espaces();
}
