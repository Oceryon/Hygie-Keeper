using Microsoft.Win32;
using Hygie.Coeur.Systeme;

namespace Hygie.Coeur.Optimisation;

/// <summary>
/// État de la veille prolongée. <paramref name="Taille"/> : celle de hiberfil.sys, 0 s'il n'existe pas.
/// <paramref name="Reduit"/> : fichier « réduit », qui ne sert plus qu'au démarrage rapide.
/// </summary>
public sealed record EtatVeille(bool Active, bool Reduit, bool DemarrageRapide, long Taille);

public enum ActionVeille { Aucune, Reduire, Desactiver, Reactiver }

public sealed record AvisVeille(string Texte, ActionVeille Action, string Bouton);

/// <summary>
/// Le fichier de veille prolongée (hiberfil.sys) réserve sur C: jusqu'à 40 % de la mémoire vive. Il sert à la veille
/// prolongée et au démarrage rapide. Sans démarrage rapide, sur un PC dont le menu Marche/Arrêt ne propose pas la veille
/// prolongée, il ne sert à rien. Tout passe par powercfg, qui sait le refaire : rien n'est perdu à le couper.
/// </summary>
public static class VeilleProlongee
{
    private const string CleAlimentation = @"SYSTEM\CurrentControlSet\Control\Power";
    private const string CleDemarrage = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";
    private static readonly TimeSpan Limite = TimeSpan.FromMinutes(1);

    public static string Fichier => Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "hiberfil.sys");

    public static EtatVeille Lire() => Lire(Registry.LocalMachine, Fichier);

    internal static EtatVeille Lire(RegistryKey machine, string fichier)
    {
        using var alimentation = machine.OpenSubKey(CleAlimentation);
        using var demarrage = machine.OpenSubKey(CleDemarrage);
        // Absente, HibernateEnabled vaut ce que dit HibernateEnabledDefault ; absentes toutes deux, la veille prolongée est permise.
        var permise = (alimentation?.GetValue("HibernateEnabled") ?? alimentation?.GetValue("HibernateEnabledDefault")) is not int p || p != 0;
        var reduit = alimentation?.GetValue("HiberFileType") is int type && type == 1;
        var rapide = demarrage?.GetValue("HiberbootEnabled") is not int h || h != 0;
        long taille = 0;
        try { taille = File.Exists(fichier) ? new FileInfo(fichier).Length : 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return new(permise && taille > 0, reduit, rapide, taille);
    }

    /// <summary>Ce qu'Hygie en dit, et le seul geste qu'elle propose.</summary>
    public static AvisVeille Juger(EtatVeille etat)
    {
        if (!etat.Active)
            return new("Coupée : pas de fichier hiberfil.sys, donc ni veille prolongée ni démarrage rapide.", ActionVeille.Reactiver, "Réactiver");
        var taille = FormatTaille.Texte(etat.Taille);
        if (!etat.DemarrageRapide)
            return new($"hiberfil.sys occupe {taille} sur le disque du système. Le démarrage rapide est coupé : ce fichier ne sert qu'à la "
                + "veille prolongée, que le menu Marche/Arrêt ne propose pas sans réglage. Si tu ne t'en sers pas, la couper rend toute cette place ; "
                + "« Réactiver » la remet.", ActionVeille.Desactiver, "Couper la veille prolongée");
        if (!etat.Reduit)
            return new($"hiberfil.sys occupe {taille} sur le disque du système. Il sert aussi au démarrage rapide. Le réduire garde le démarrage "
                + "rapide et rend environ la moitié de la place, mais retire la veille prolongée du menu Marche/Arrêt.", ActionVeille.Reduire, "Réduire le fichier");
        return new($"hiberfil.sys occupe {taille}, réduit au démarrage rapide.", ActionVeille.Aucune, "");
    }

    /// <summary>Applique le geste par powercfg (administrateur). Rend null si c'est fait, sinon ce que powercfg a répondu.</summary>
    public static async Task<string?> AppliquerAsync(ActionVeille action, CancellationToken jeton = default)
    {
        var arguments = Arguments(action) ?? throw new ArgumentOutOfRangeException(nameof(action));
        Suivi.Noter("veille prolongée", $"powercfg {arguments}");
        var (code, sortie) = await OutilsWindows.ExecuterAsync("powercfg.exe", arguments, Limite, jeton);
        return code == 0 ? null : sortie.Trim() is { Length: > 0 } texte ? texte : $"powercfg a répondu par le code {code}.";
    }

    internal static string? Arguments(ActionVeille action) => action switch
    {
        ActionVeille.Reduire => "/hibernate /type reduced",
        ActionVeille.Desactiver => "/hibernate off",
        ActionVeille.Reactiver => "/hibernate on",
        _ => null,
    };
}
