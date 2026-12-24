namespace Hygie.Coeur.Systeme;

/// <summary>
/// Les composants de Windows qu'Hygie emploie, par leur identifiant. Leur nom (« Schedule.Service ») se cherche d'abord
/// dans le registre de l'utilisateur, où n'importe quel programme peut le faire mener ailleurs ; l'identifiant, lui, ne se
/// lit que dans celui de la machine dès qu'Hygie est administrateur.
/// </summary>
internal static class ComposantsWindows
{
    public static dynamic Planificateur()
    {
        var service = Creer("0f87369f-a4e5-4cfc-bd3e-73e6154572dd");
        service.Connect();
        return service;
    }

    /// <summary>Lit et écrit les raccourcis.</summary>
    public static dynamic Raccourcis() => Creer("72c24dd5-d70a-438b-8a42-98424b88afb8");

    public static dynamic Explorateur() => Creer("13709620-c279-11ce-a49e-444553540000");

    public static dynamic SessionWindowsUpdate() => Creer("4cb43d7f-7eee-4906-8698-60da1c38f2fe");

    public static dynamic LotWindowsUpdate() => Creer("13639463-00db-4646-803d-528026140d88");

    public static dynamic PareFeu() => Creer("e2b3c97f-6ae1-41ac-817a-f6f92166d7dd");

    /// <summary>Les réseaux où ce PC est branché, avec le genre que Windows leur donne.</summary>
    public static dynamic Reseaux() => Creer("dcb00c01-570f-4a9b-8d69-199fdba5723b");

    private static dynamic Creer(string identifiant) => Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(identifiant))!)!;
}
