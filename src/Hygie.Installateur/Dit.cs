using System.Globalization;

namespace Hygie.Installateur
{
    /// <summary>
    /// L'installateur n'a qu'une trentaine de phrases : l'anglais et l'espagnol s'écrivent à côté du français. Le journal de l'installation
    /// sans fenêtre garde ses mots français, qu'un script peut attendre.
    /// </summary>
    internal static class Dit
    {
        private static readonly string Langue = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;

        public static string T(string francais, string anglais, string espagnol) => Langue == "fr" ? francais : Langue == "es" ? espagnol : anglais;
    }
}
