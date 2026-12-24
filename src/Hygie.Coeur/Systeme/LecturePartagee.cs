namespace Hygie.Coeur.Systeme;

/// <summary>
/// Une lecture longue que plusieurs pages demandent à la fois ne se fait qu'une fois : à l'ouverture, l'Accueil et la
/// page affichée lançaient chacun la leur (relevé le 24/12/2026 : deux fois winget, deux fois les signatures).
/// </summary>
public sealed class LecturePartagee<T>(Func<Task<T>> lire)
{
    private readonly Lock _verrou = new();
    private Task<T>? _enCours;

    /// <param name="jeton">Cesse d'attendre, sans arrêter la lecture : une autre page l'attend peut-être.</param>
    public Task<T> LireAsync(CancellationToken jeton = default)
    {
        Task<T> lecture;
        lock (_verrou)
            lecture = _enCours is { IsCompleted: false } ? _enCours : _enCours = Task.Run(lire, CancellationToken.None);
        return lecture.WaitAsync(jeton);
    }
}
