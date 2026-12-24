using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Hygie.Coeur.Systeme;

// Ouvre Hygie en administrateur. Une variable d'environnement suffit à faire charger n'importe quelle bibliothèque par
// .NET avant la première ligne de code d'Hygie, et tout programme de l'utilisateur sait en poser une : c'est une façon
// connue de devenir administrateur sans le demander. Ce lanceur-ci est en code natif, que ces variables ne touchent pas ;
// il les retire, puis ouvre Hygie. Il attend sa fin pour rendre son code au Planificateur de tâches.
// L'installateur s'en sert aussi, pour la même raison, avant qu'Hygie soit en place : voir Relais.cs.

// Les bibliothèques se prennent dans System32 : l'installateur l'extrait dans un dossier où d'autres peuvent écrire.
SetDefaultDllDirectories(0x800);

const int Echec = 1;
return args is ["--installer", var installateur, var empreinte, .. var suite] ? Installer(installateur, empreinte, suite)
    : Lancer(Path.Combine(AppContext.BaseDirectory, "Hygie.exe"), args);

static int Lancer(string programme, IEnumerable<string> arguments)
{
    var depart = new ProcessStartInfo(programme, arguments) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory };
    foreach (var (nom, valeur) in VariablesPiegees.Corriger(depart.Environment.Keys))
        if (valeur is null)
            depart.Environment.Remove(nom);
        else
            depart.Environment[nom] = valeur;
    using var lance = Process.Start(depart);
    if (lance is null)
        return Echec;
    lance.WaitForExit();
    return lance.ExitCode;
}

// Recopie l'installateur là où seul un administrateur écrit, vérifie que c'est bien celui qui a demandé l'accord, et le lance.
static int Installer(string source, string empreinte, string[] arguments)
{
    // Installé, ce lanceur s'ouvre en administrateur sans question : il ne doit servir à lancer rien d'autre qu'Hygie.
    if (File.Exists(Path.Combine(AppContext.BaseDirectory, "Hygie.exe")))
        return Echec;
    const string Prefixe = "Hygie.installation-";
    var programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    var dossier = Path.Combine(programmes, Prefixe + Guid.NewGuid().ToString("N"));
    try
    {
        // Une coupure de courant a pu en laisser un.
        foreach (var ancien in Directory.GetDirectories(programmes, Prefixe + "*"))
            Retirer(ancien, essais: 1);
        Directory.CreateDirectory(dossier);
        var copie = Path.Combine(dossier, "Installer-Hygie-Keeper.exe");
        File.Copy(source, copie);
        using (var tenu = new FileStream(copie, FileMode.Open, FileAccess.Read, FileShare.Read))
            if (!Convert.ToHexString(SHA256.HashData(tenu)).Equals(empreinte, StringComparison.OrdinalIgnoreCase))
                return Echec;
            else
                return Lancer(copie, arguments);
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { return Echec; }
    finally { Retirer(dossier, essais: 10); }
}

// Un antivirus peut tenir le fichier un instant après sa fermeture.
static void Retirer(string dossier, int essais)
{
    for (int i = 0; i < essais && Directory.Exists(dossier); i++)
        try { Directory.Delete(dossier, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
}

[DllImport("kernel32.dll")]
static extern bool SetDefaultDllDirectories(uint options);
