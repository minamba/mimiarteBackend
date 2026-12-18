using Mimiarte.Domain.Repositories;
using Mimiarte.Domain.Site;

namespace Mimiarte.Api.Services.Orders
{
    /// <summary>
    /// Garde unique du paiement et de l'envoi au fabricant (règle de Min's, 18/12/2026) : site en MAINTENANCE →
    /// aucune session de paiement, aucun paiement simulé, aucune validation de commande à la main, aucun envoi au
    /// fabricant. Vaut pour TOUT le monde, administrateurs compris (en maintenance, seule l'équipe voit le site).
    /// Le panier, lui, reste utilisable. Un paiement Stripe déjà fait reste toujours enregistré (webhook) ;
    /// seul l'envoi au fabricant attend la fin de la maintenance.
    /// </summary>
    public interface IPaymentGate
    {
        /// <summary>Paiement et envoi au fabricant suspendus en ce moment ? (lecture directe, sans cache)</summary>
        Task<bool> IsSuspendedAsync();
    }

    public static class PaymentGateRules
    {
        /// <summary>Code renvoyé au site (réponse 409 <c>{ code, message }</c>).</summary>
        public const string Code = "PAIEMENT_MAINTENANCE";

        public const string Message = "Paiement indisponible pendant la maintenance du site. Votre panier est conservé : revenez très bientôt.";

        /// <summary>Point d'attention posé sur une commande payée pendant la maintenance (envoi au fabricant en attente).</summary>
        public const string SubmitSuspended = "Envoi au fabricant suspendu : site en maintenance. "
            + "Après la réouverture, utilisez « Renvoyer au fabricant ».";
    }

    /// <summary>Lit le mode du site (dernière ligne du journal des modes). Erreur de lecture : suspendu (on ne paie pas à l'aveugle).</summary>
    public class SiteModePaymentGate : IPaymentGate
    {
        private readonly ISiteModeRepository _modes;
        private readonly ILogger<SiteModePaymentGate> _logger;

        public SiteModePaymentGate(ISiteModeRepository modes, ILogger<SiteModePaymentGate> logger)
        {
            _modes = modes;
            _logger = logger;
        }

        public async Task<bool> IsSuspendedAsync()
        {
            try
            {
                return (await _modes.GetCurrentAsync())?.Mode == SiteModes.Maintenance;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Mode du site illisible : paiement et envoi au fabricant suspendus par prudence.");
                return true;
            }
        }
    }
}
