namespace Hygie.Coeur.Programmes;

/// <summary>
/// Dit qu'Hygie met des logiciels à jour, dans ce processus ou dans celui du passage hebdomadaire : un objet nommé de
/// Windows, qui disparaît de lui-même si le processus s'arrête net.
/// </summary>
public static class PassageMisesAJour
{
    private const string Nom = @"Local\Hygie-mises-a-jour";

    /// <summary>Un installateur lance souvent les siens, et la supervision ne passe que toutes les trente secondes.</summary>
    private static readonly TimeSpan Traine = TimeSpan.FromMinutes(2);

    private static long _vu = long.MinValue;

    /// <summary>Nul si une Hygie administrateur l'a déjà dit : l'objet existe, et il n'appartient qu'à elle.</summary>
    public static IDisposable? Commencer()
    {
        try { return new Mutex(false, Nom); }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static bool EnCours
    {
        get
        {
            try
            {
                if (!Mutex.TryOpenExisting(Nom, out var objet))
                    return false;
                objet.Dispose();
                return true;
            }
            catch (UnauthorizedAccessException) { return true; }  // il existe, mais appartient à une Hygie administrateur
        }
    }

    /// <summary>En cours, ou à peine fini.</summary>
    internal static bool Recent
    {
        get
        {
            if (EnCours)
                _vu = Environment.TickCount64;
            return _vu != long.MinValue && Environment.TickCount64 - _vu < Traine.TotalMilliseconds;
        }
    }
}
