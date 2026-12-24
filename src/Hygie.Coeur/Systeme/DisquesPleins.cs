namespace Hygie.Coeur.Systeme;

public sealed record DisquePlein(string Nom, long Libre, long Total);

public static class DisquesPleins
{
    /// <summary>Lecteurs fixes dont la part libre passe sous le seuil, en pourcentage.</summary>
    public static IReadOnlyList<DisquePlein> Chercher(int seuil) => Lister().Where(d => 100.0 * d.Libre / d.Total < seuil).ToList();

    /// <summary>Tous les lecteurs fixes, avec leur place libre.</summary>
    public static IReadOnlyList<DisquePlein> Lister()
    {
        var disques = new List<DisquePlein>();
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            try
            {
                if (d.IsReady && d.TotalSize > 0)
                    disques.Add(new DisquePlein(d.Name.TrimEnd('\\'), d.AvailableFreeSpace, d.TotalSize));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return disques;
    }
}
