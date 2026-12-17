namespace Mimiarte.Domain.Tracking
{
    /// <summary>État d'un colis lu chez le transporteur, ramené à quelques étapes communes à tous.</summary>
    public enum ParcelStatus
    {
        /// <summary>Réponse inconnue ou illisible : on ne change rien à la commande.</summary>
        Unknown,
        /// <summary>Étiquette créée, colis pas encore pris en charge.</summary>
        PreTransit,
        InTransit,
        OutForDelivery,
        Delivered,
        /// <summary>Problème : retard bloquant, adresse introuvable, retour à l'expéditeur, colis endommagé…</summary>
        Exception,
    }

    /// <summary>État lu chez le transporteur. <paramref name="Description"/> : libellé du transporteur (journal, admin).</summary>
    public sealed record ParcelState(ParcelStatus Status, string? Description, DateTime? At = null, string? Raw = null);

    /// <summary>
    /// Suivi d'un transporteur par son API officielle (gratuite) avec le numéro de suivi. Choix de l'utilisateur
    /// (2026-12-16) : suivi automatique pour les transporteurs qui ont une API accessible (DHL, UPS, FedEx) ;
    /// pour les autres, le client suit son colis avec le lien du transporteur.
    /// </summary>
    public interface ICarrierTracker
    {
        /// <summary>Nom court (« dhl »).</summary>
        string Name { get; }
        string DisplayName { get; }
        /// <summary>Clé présente : sinon le transporteur passe au simple lien de suivi.</summary>
        bool IsConfigured { get; }
        /// <summary>Ce nom de transporteur (champ « carrier » du fabricant) est-il le sien ?</summary>
        bool Handles(string carrier);
        /// <summary>null : numéro inconnu chez le transporteur (pas encore enregistré, ou erreur).</summary>
        Task<ParcelState?> TrackAsync(string trackingNumber, CancellationToken ct = default);
    }

    public static class CarrierNames
    {
        /// <summary>« DHL Express », « dhl_parcel », « D.H.L. » → « dhlexpress », « dhlparcel », « dhl ».</summary>
        public static string Normalize(string? carrier) =>
            new string((carrier ?? string.Empty).Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        /// <summary>Le nom normalisé commence par l'un des préfixes (ex. « dhl » couvre « DHL Express », « DHL Parcel »).</summary>
        public static bool StartsWithAny(string? carrier, params string[] prefixes)
        {
            var n = Normalize(carrier);
            return n.Length > 0 && prefixes.Any(p => n.StartsWith(p, StringComparison.Ordinal));
        }
    }
}
