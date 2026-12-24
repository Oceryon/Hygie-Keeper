using System.Globalization;

namespace Hygie.Installateur
{
    /// <summary>
    /// L'installateur n'a qu'une trentaine de phrases : l'anglais s'écrit à côté du français. Le journal de l'installation
    /// sans fenêtre garde ses mots français, qu'un script peut attendre.
    /// </summary>
    internal static class Dit
    {
        private static readonly bool Francais = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr";

        public static string T(string francais, string anglais) => Francais ? francais : anglais;
    }
}
