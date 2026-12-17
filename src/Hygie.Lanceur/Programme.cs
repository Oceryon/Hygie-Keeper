using System.Diagnostics;
using Hygie.Coeur.Systeme;

// Ouvre Hygie en administrateur. Une variable d'environnement suffit à faire charger n'importe quelle bibliothèque par
// .NET avant la première ligne de code d'Hygie, et tout programme de l'utilisateur sait en poser une : c'est une façon
// connue de devenir administrateur sans le demander. Ce lanceur-ci est en code natif, que ces variables ne touchent pas ;
// il les retire, puis ouvre Hygie. Il attend sa fin pour rendre son code au Planificateur de tâches.
var depart = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Hygie.exe"), args)
{
    UseShellExecute = false,
    WorkingDirectory = Environment.SystemDirectory,
};
foreach (var (nom, valeur) in VariablesPiegees.Corriger(depart.Environment.Keys))
    if (valeur is null)
        depart.Environment.Remove(nom);
    else
        depart.Environment[nom] = valeur;
using var hygie = Process.Start(depart);
if (hygie is null)
    return 1;
hygie.WaitForExit();
return hygie.ExitCode;
