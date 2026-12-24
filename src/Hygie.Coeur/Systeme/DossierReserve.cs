using System.Security.AccessControl;
using System.Security.Principal;

namespace Hygie.Coeur.Systeme;

/// <summary>
/// Un dossier neuf où faire écrire un outil de Windows. Le dossier temporaire est à l'utilisateur : un programme sans
/// droits y poserait d'avance, sous le nom attendu, un lien vers un fichier de Windows, que l'outil lancé par Hygie
/// administrateur écraserait. Dans ce cas, le dossier naît donc réservé aux administrateurs ; les autres peuvent y lire.
/// </summary>
internal static class DossierReserve
{
    /// <exception cref="IOException">Le dossier ne peut pas être créé, ou mène ailleurs.</exception>
    public static string Creer(string prefixe)
    {
        if (!Privileges.EstAdministrateur())
            return Directory.CreateTempSubdirectory(prefixe).FullName;
        var dossier = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp", $"{prefixe}{Guid.NewGuid():N}");
        // Les droits sont posés à la création même : il n'y a pas d'instant où le dossier serait ouvert.
        Droits().CreateDirectory(dossier);
        return CheminReel.EstDirect(dossier) ? dossier : throw new IOException($"{dossier} mène ailleurs : Hygie n'y écrit pas en administrateur.");
    }

    internal static DirectorySecurity Droits()
    {
        var administrateurs = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var droits = new DirectorySecurity();
        droits.SetOwner(administrateurs);
        droits.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var (compte, acces) in new[]
        {
            (administrateurs, FileSystemRights.FullControl),
            (new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl),
            (new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute),
        })
            droits.AddAccessRule(new(compte, acces, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return droits;
    }
}
