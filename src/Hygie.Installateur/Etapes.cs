using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;

namespace Hygie.Installateur
{
    /// <summary>Un obstacle à dire tel quel à l'utilisateur.</summary>
    public sealed class Obstacle : Exception
    {
        public Obstacle(string message) : base(message) { }
    }

    /// <summary>Ce que l'installation fait, dans l'ordre. La fenêtre ne fait que le raconter.</summary>
    internal static class Etapes
    {
        public const string ArgumentCopier = "--copier";
        public const string ArgumentAdministrateur = "--administrateur";
        public const string PageDotNet = "https://dotnet.microsoft.com/download/dotnet/10.0";

        private const int Refuse = 1223; // ERROR_CANCELLED : refus, ou personne n'a répondu
        private const int CopieFaite = 0, SansAdministrateur = 2;

        private static readonly string Programmes = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

        public static string Cible { get; } = Path.Combine(Programmes, "Hygie");
        public static string Installee { get; } = Path.Combine(Cible, Pose.Executable);

        public static Version Version { get; } = Trois(Assembly.GetExecutingAssembly().GetName().Version);

        /// <summary>Version déjà en place, nulle si Hygie n'est pas installée.</summary>
        public static Version? VersionInstallee() =>
            File.Exists(Installee) && Version.TryParse(FileVersionInfo.GetVersionInfo(Installee).FileVersion, out var v) ? Trois(v) : null;

        private static Version Trois(Version v) => new Version(v.Major, v.Minor, Math.Max(v.Build, 0));

        public static Stream Archive() => Assembly.GetExecutingAssembly().GetManifestResourceStream("application.zip")
            ?? throw new Obstacle(Dit.T("Cet installateur est vide : il se construit par outils\\construire.ps1.", "This installer is empty: it is built by outils\\construire.ps1.", "Este instalador está vacío: se construye con outils\\construire.ps1."));

        public static bool DotNetPresent(string? dossier = null)
        {
            dossier = dossier ?? Path.Combine(Programmes, "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            return Directory.Exists(dossier) && Directory.EnumerateDirectories(dossier, "10.*").Any();
        }

        /// <summary>Par winget, le gestionnaire de paquets de Windows : le fichier vient de Microsoft, qui le signe.</summary>
        public static void PoserDotNet()
        {
            try
            {
                Attendre(Winget(), "install --id Microsoft.DotNet.DesktopRuntime.10 --exact --source winget --architecture x64 --silent "
                    + "--accept-source-agreements --accept-package-agreements --disable-interactivity");
            }
            catch (Win32Exception) { }  // pas de winget sur ce PC : le contrôle qui suit le dira
            if (!DotNetPresent())
                throw new Obstacle(Dit.T(".NET 10 n'a pas pu être installé. Prends « .NET Desktop Runtime 10, x64 » sur la page de Microsoft, installe-le, puis réessaie.", ".NET 10 could not be installed. Get \".NET Desktop Runtime 10, x64\" from the Microsoft page, install it, then try again.", ".NET 10 no se ha podido instalar. Descarga «.NET Desktop Runtime 10, x64» en la página de Microsoft, instálalo e inténtalo de nuevo."));
        }

        /// <summary>
        /// En administrateur, winget se prend dans le dossier de son paquet : son raccourci, dans le profil, peut être
        /// remplacé par n'importe quel programme.
        /// </summary>
        private static string Winget()
        {
            if (!EstAdministrateur())
                return "winget.exe";
            using (var paquets = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\Applications"))
                return (paquets?.GetSubKeyNames() ?? new string[0])
                    .Where(n => n.StartsWith("Microsoft.DesktopAppInstaller_", StringComparison.OrdinalIgnoreCase) && n.Contains("_x64__"))
                    .Select(n => Path.Combine(Programmes, "WindowsApps", n, "winget.exe"))
                    .LastOrDefault(File.Exists)
                    ?? throw new Obstacle(Dit.T(".NET 10 manque sur ce PC. Prends « .NET Desktop Runtime 10, x64 » sur la page de Microsoft, installe-le, puis réessaie.", ".NET 10 is missing on this PC. Get \".NET Desktop Runtime 10, x64\" from the Microsoft page, install it, then try again.", "Falta .NET 10 en este PC. Descarga «.NET Desktop Runtime 10, x64» en la página de Microsoft, instálalo e inténtalo de nuevo."));
        }

        /// <summary>Demande à l'Hygie ouverte de se fermer ; rend vrai si une Hygie tournait.</summary>
        public static bool Fermer()
        {
            if (!Ouverte())
                return false;
            // Avant la version 1.20, Hygie ne sait pas se fermer sur demande : elle ouvrirait sa fenêtre.
            if (!(VersionInstallee() >= new Version(1, 20)))
                throw new Obstacle(Dit.T("Hygie est ouverte. Quitte-la d'abord : clic droit sur son icône près de l'horloge, « Quitter ».", "Hygie is open. Quit it first: right-click its icon near the clock, \"Quit\".", "Hygie está abierta. Ciérrala antes: clic derecho en su icono junto al reloj, «Salir»."));
            if (Attendre(Installee, "--quitter") != 0)
                throw new Obstacle(Dit.T("Hygie travaille encore, ou attend une réponse. Laisse-la finir, puis réessaie.", "Hygie is still working, or waiting for an answer. Let it finish, then try again.", "Hygie sigue trabajando, o espera una respuesta. Déjala terminar e inténtalo de nuevo."));
            // La place est rendue un instant avant que Windows ait fini de fermer le programme.
            for (var depart = Stopwatch.StartNew(); Ouverte() && depart.Elapsed < TimeSpan.FromSeconds(10);)
                System.Threading.Thread.Sleep(200);
            return true;
        }

        public static bool Ouverte()
        {
            var processus = Process.GetProcessesByName("Hygie");
            foreach (var p in processus)
                p.Dispose();
            return processus.Length > 0;
        }

        /// <summary>Copie dans Program Files ; Windows demande l'accord si ce programme n'a pas déjà les droits.</summary>
        /// <returns>Faux si Hygie est posée mais s'ouvrira sans droits d'administrateur.</returns>
        public static bool Copier(bool administrateur)
        {
            var compte = WindowsIdentity.GetCurrent().User!.Value;
            int code;
            if (EstAdministrateur())
                code = CopierIci(compte, administrateur);
            else
            {
                var moi = Assembly.GetExecutingAssembly().Location;
                var demande = ArgumentCopier + " " + compte + (administrateur ? " " + ArgumentAdministrateur : "");
                try
                {
                    using (var archive = Archive())
                    // Tenu ouvert : personne ne peut prendre sa place entre la question de Windows et ta réponse.
                    using (new FileStream(moi, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (var relais = Relais.Preparer(archive, File.ReadAllBytes(moi), Path.GetTempPath()))
                        code = relais is null ? Attendre(moi, demande, elever: true) : Attendre(relais.Lanceur, relais.Arguments + " " + demande, elever: true);
                }
                catch (Win32Exception e) when (e.NativeErrorCode == Refuse)
                {
                    throw new Obstacle(Dit.T("Windows n'a pas reçu ton accord : refusé, ou resté sans réponse plus de deux minutes. Rien n'a changé.", "Windows did not get your approval: refused, or left unanswered for more than two minutes. Nothing has changed.", "Windows no ha recibido tu permiso: denegado, o sin respuesta durante más de dos minutos. No ha cambiado nada."));
                }
            }
            if (code != CopieFaite && code != SansAdministrateur)
                throw new Obstacle(Dit.T("La copie dans Program Files a échoué. Rien n'a changé.", "The copy to Program Files failed. Nothing has changed.", "La copia en Program Files ha fallado. No ha cambiado nada."));
            return code == CopieFaite;
        }

        /// <summary>La partie qui demande les droits, seule. Elle dit elle-même ce qui ne va pas.</summary>
        public static int CopierIci(string compte, bool administrateur)
        {
            using (var archive = Archive())
            {
                try { Pose.Installer(archive, Cible); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    throw new Obstacle(Dit.T("Le dossier d'Hygie est occupé. Ferme les fenêtres ouvertes sur " + Cible + ", puis réessaie. ", "The Hygie folder is in use. Close the windows open on " + Cible + ", then try again. ", "La carpeta de Hygie está en uso. Cierra las ventanas abiertas en " + Cible + " e inténtalo de nuevo. ") + e.Message);
                }
            }
            return administrateur && Attendre(Installee, "--activer-administrateur " + compte) != 0 ? SansAdministrateur : CopieFaite;
        }

        /// <summary>Raccourci, « Applications installées », tâches planifiées : Hygie le fait elle-même.</summary>
        public static void Declarer()
        {
            if (Attendre(Installee, "--inscrire") != 0)
                throw new Obstacle(Dit.T("Hygie est en place, mais ne s'est pas déclarée à Windows. Réessaie.", "Hygie is in place, but did not register with Windows. Try again.", "Hygie está en su sitio, pero no se ha registrado en Windows. Inténtalo de nuevo."));
        }

        public static void Ouvrir(IEnumerable<string> arguments) =>
            Process.Start(new ProcessStartInfo(Installee, string.Join(" ", arguments.Select(Citer)))
            {
                UseShellExecute = false,
                WorkingDirectory = Cible,
            })?.Dispose();

        /// <summary>Entoure et échappe un argument selon les règles de découpage de Windows (CommandLineToArgvW).</summary>
        private static string Citer(string argument)
        {
            if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return argument;
            var texte = new System.Text.StringBuilder("\"");
            int barres = 0;
            foreach (char c in argument)
            {
                if (c == '\\')
                {
                    barres++;
                    continue;
                }
                if (c == '"')
                    texte.Append('\\', barres * 2 + 1).Append('"');
                else
                    texte.Append('\\', barres).Append(c);
                barres = 0;
            }
            return texte.Append('\\', barres * 2).Append('"').ToString();
        }

        public static bool EstAdministrateur() => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

        private static int Attendre(string programme, string arguments, bool elever = false)
        {
            using (var processus = Process.Start(new ProcessStartInfo(programme, arguments)
            {
                UseShellExecute = elever,
                Verb = elever ? "runas" : "",
                CreateNoWindow = true,
                WorkingDirectory = Environment.SystemDirectory,
            }))
            {
                processus!.WaitForExit();
                return processus.ExitCode;
            }
        }
    }
}
