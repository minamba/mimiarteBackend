using System.Globalization;
using System.Security.Cryptography;
using Mimiarte.Domain.Fulfillment;

namespace Mimiarte.Domain.Orders
{
    /// <summary>Statuts d'une commande (valeurs enregistrées en base).</summary>
    public static class OrderStatuses
    {
        public const string PendingPayment = "en_attente_paiement";
        public const string Confirmed = "confirmee";
        public const string Preparation = "preparation";
        public const string Printing = "impression";
        public const string Shipped = "expediee";
        public const string Delivered = "livree";
        public const string Cancelled = "annulee";
        public const string Incident = "incident";
        public const string Refunded = "remboursee";

        public static readonly string[] All =
            { PendingPayment, Confirmed, Preparation, Printing, Shipped, Delivered, Cancelled, Incident, Refunded };

        /// <summary>Statuts suivis chez le fabricant (relus toutes les 30 minutes).</summary>
        public static readonly string[] InProduction = { Confirmed, Preparation, Printing, Shipped, Incident };

        /// <summary>Commandes payées (comptées dans le chiffre d'affaires).</summary>
        public static readonly string[] Paid = { Confirmed, Preparation, Printing, Shipped, Delivered, Incident };

        public static bool IsValid(string? status) => status != null && All.Contains(status);

        public static string Label(string status) => status switch
        {
            PendingPayment => "En attente de paiement",
            Confirmed => "Confirmée",
            Preparation => "Préparation",
            Printing => "Impression",
            Shipped => "Expédiée",
            Delivered => "Livrée",
            Cancelled => "Annulée",
            Incident => "Incident",
            Refunded => "Remboursée",
            _ => status,
        };

        /// <summary>Ordre d'avancement (pour ne jamais faire reculer une commande sur une information en retard).</summary>
        public static int Rank(string status) => status switch
        {
            PendingPayment => 0,
            Confirmed => 1,
            Preparation => 2,
            Printing => 3,
            Shipped => 4,
            Delivered => 5,
            _ => -1,   // hors frise : annulée, incident, remboursée
        };
    }

    /// <summary>
    /// Frise de suivi du client (validée par le propriétaire) : 5 étapes, et la correspondance avec la fabrication.
    /// 1 Commande confirmée = paiement validé ;
    /// 2 Préparation de votre œuvre = envoyée au fabricant (Printumo : PENDING_PAYMENT, UNFULFILLED, PRINTING_SCHEDULED) ;
    /// 3 Impression et encadrement = PRINTING_STARTED, PRINTED ;
    /// 4 Expédition = IN_TRANSIT, PARTIALLY_FULFILLED ou colis avec suivi ;
    /// 5 Livraison = DELIVERED.
    /// Hors frise : annulée, remboursée et incident (PRINTING_ERRORED…) → message dédié, jamais l'erreur brute.
    /// </summary>
    public static class OrderTracking
    {
        public record Step(int Number, string Key, string Label);

        public static readonly IReadOnlyList<Step> Steps = new[]
        {
            new Step(1, "confirmee", "Commande confirmée"),
            new Step(2, "preparation", "Préparation de votre œuvre"),
            new Step(3, "impression", "Impression et encadrement"),
            new Step(4, "expedition", "Expédition"),
            new Step(5, "livraison", "Livraison"),
        };

        /// <summary>Étape actuelle de la frise (1 à 5), ou null (paiement en attente, ou statut hors frise).</summary>
        public static int? StepOf(string status) => status switch
        {
            OrderStatuses.Confirmed => 1,
            OrderStatuses.Preparation => 2,
            OrderStatuses.Printing => 3,
            OrderStatuses.Shipped => 4,
            OrderStatuses.Delivered => 5,
            _ => null,
        };

        /// <summary>Dernière étape atteinte d'après les dates (sert pour les statuts hors frise).</summary>
        public static int ReachedStep(Order o)
            => StepOf(o.Status) ?? (o.DeliveredAt != null ? 5 : o.ShippedAt != null ? 4 : o.SubmittedAt != null ? 2 : o.PaidAt != null ? 1 : 0);

        /// <summary>Statut de commande correspondant à l'état chez le fabricant (traduit en termes neutres par l'adaptateur).</summary>
        public static string FromFulfillment(FulfillmentStatus status, bool hasShipment = false) => status switch
        {
            FulfillmentStatus.Submitted or FulfillmentStatus.Accepted => hasShipment ? OrderStatuses.Shipped : OrderStatuses.Preparation,
            FulfillmentStatus.InProduction => hasShipment ? OrderStatuses.Shipped : OrderStatuses.Printing,
            FulfillmentStatus.Shipped => OrderStatuses.Shipped,
            FulfillmentStatus.Delivered => OrderStatuses.Delivered,
            FulfillmentStatus.Failed => OrderStatuses.Incident,
            FulfillmentStatus.Cancelled => OrderStatuses.Cancelled,
            _ => OrderStatuses.Preparation,
        };

        /// <summary>Titre et phrase de l'encart « Votre œuvre » pour le client (jamais de message technique).</summary>
        public static (string Title, string Text) CustomerMessage(string status) => status switch
        {
            OrderStatuses.PendingPayment => ("Paiement en attente.", "Votre commande sera confirmée dès la validation de votre paiement."),
            OrderStatuses.Confirmed => ("Merci, votre commande est confirmée.", "Nous transmettons votre œuvre à notre atelier d’impression."),
            OrderStatuses.Preparation => ("Votre œuvre se prépare.", "Notre atelier a reçu votre commande : papier, toile et cadre sont sélectionnés pour votre tableau."),
            OrderStatuses.Printing => ("Votre œuvre prend vie.", "Votre tableau est en cours d’impression et d’encadrement."),
            OrderStatuses.Shipped => ("Votre œuvre est en route.", "Votre tableau a quitté l’atelier, soigneusement emballé. Suivez son trajet avec le lien du transporteur."),
            OrderStatuses.Delivered => ("Votre œuvre est arrivée.", "Nous espérons qu’elle trouvera la plus belle place chez vous."),
            OrderStatuses.Incident => ("Votre œuvre demande un soin particulier.", "Un contrôle de l’atelier retarde légèrement votre commande. Nous nous en occupons et revenons vers vous très vite."),
            OrderStatuses.Cancelled => ("Commande annulée.", "Cette commande a été annulée. Si vous avez été débité, vous serez remboursé sous quelques jours."),
            OrderStatuses.Refunded => ("Commande remboursée.", "Le remboursement a été envoyé sur votre moyen de paiement ; il apparaît sous quelques jours selon votre banque."),
            _ => ("Votre commande", "Nous suivons votre commande avec attention."),
        };
    }

    /// <summary>Numéros de commande lisibles : MA-AAAA-NNNN (4 chiffres minimum, numérotation reprise à 1 chaque année).</summary>
    public static class OrderNumbers
    {
        public const string Prefix = "MA";

        public static string Format(int year, int sequence)
            => $"{Prefix}-{year.ToString(CultureInfo.InvariantCulture)}-{sequence.ToString("D4", CultureInfo.InvariantCulture)}";

        public static string YearPrefix(int year) => $"{Prefix}-{year.ToString(CultureInfo.InvariantCulture)}-";

        /// <summary>Lit l'année et le rang d'un numéro (null si le format est faux).</summary>
        public static (int Year, int Sequence)? Parse(string? number)
        {
            if (string.IsNullOrWhiteSpace(number)) return null;
            var parts = number.Trim().ToUpperInvariant().Split('-');
            if (parts.Length != 3 || parts[0] != Prefix || parts[1].Length != 4 || parts[2].Length < 4) return null;
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var year)) return null;
            if (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var seq) || seq <= 0) return null;
            return (year, seq);
        }

        /// <summary>Numéro suivant dans l'année, d'après le plus grand numéro déjà attribué cette année-là.</summary>
        public static string Next(int year, IEnumerable<string> numbersOfYear)
        {
            var max = numbersOfYear.Select(Parse).Where(p => p?.Year == year).Select(p => p!.Value.Sequence).DefaultIfEmpty(0).Max();
            return Format(year, max + 1);
        }

        /// <summary>Jeton de suivi : 32 octets aléatoires en base64 URL (256 bits, impossible à deviner).</summary>
        public static string NewTrackingToken()
            => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
