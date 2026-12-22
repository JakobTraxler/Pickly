namespace UltraFastRawCuller.Core.Models;

/// <summary>Bewertung eines Fotos. Werte sind bewusst stabil (SQLite-Persistenz).</summary>
public enum PhotoRating
{
    /// <summary>Noch nicht bewertet.</summary>
    Unrated = 0,

    /// <summary>Passt (positiv).</summary>
    Pick = 1,

    /// <summary>Raus / passt nicht (negativ).</summary>
    Reject = 2,

    /// <summary>Vielleicht – Grenzfall für eine zweite, kurze Runde.</summary>
    Maybe = 3,
}
