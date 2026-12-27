using System;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace Hygie.Installateur
{
    /// <summary>
    /// Remplace le dossier d'Hygie d'un seul geste : la nouvelle version est entièrement posée à côté, puis les deux
    /// dossiers échangent leurs noms. Une copie ratée ou une coupure ne laisse jamais une application à moitié remplacée.
    /// </summary>
    public static class Pose
    {
        public const string Executable = "Hygie.exe";

        public static void Installer(Stream archive, string cible, int essais = 20)
        {
            string neuf = cible + ".neuf", ancien = cible + ".ancien";
            // Coupure au milieu d'un échange précédent : l'ancienne version attend encore à côté.
            if (!Directory.Exists(cible) && Directory.Exists(ancien))
                Directory.Move(ancien, cible);
            Supprimer(neuf);
            Supprimer(ancien);

            Directory.CreateDirectory(neuf);
            using (var zip = new ZipArchive(archive, ZipArchiveMode.Read))
                zip.ExtractToDirectory(neuf);
            if (!File.Exists(Path.Combine(neuf, Executable)))
                throw new InvalidDataException("L'installateur est incomplet : télécharge-le de nouveau.");

            bool remplace = Directory.Exists(cible);
            if (remplace)
                Deplacer(cible, ancien, essais);
            try
            {
                Deplacer(neuf, cible, essais);
            }
            catch when (remplace)
            {
                Deplacer(ancien, cible, essais);
                throw;
            }
            // L'ancienne version ne sert plus ; si un fichier résiste, la prochaine installation le retirera.
            try { Supprimer(ancien); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }

        /// <summary>Un antivirus ou l'Explorateur peut tenir un fichier un instant : on insiste quelques secondes.</summary>
        private static void Deplacer(string de, string vers, int essais)
        {
            for (int i = 1; ; i++)
            {
                try
                {
                    Directory.Move(de, vers);
                    return;
                }
                catch (Exception e) when (i < essais && (e is IOException || e is UnauthorizedAccessException))
                {
                    Thread.Sleep(500);
                }
            }
        }

        private static void Supprimer(string dossier)
        {
            if (Directory.Exists(dossier))
                Directory.Delete(dossier, recursive: true);
        }
    }
}
