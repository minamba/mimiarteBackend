using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Mimiarte.Domain.Orders;

namespace Mimiarte.Domain.Reviews
{
    /// <summary>Statuts d'un avis (valeurs enregistrées en base).</summary>
    public static class ReviewStatuses
    {
        public const string Pending = "en_attente";
        public const string Published = "publie";
        public const string Rejected = "refuse";

        public static readonly string[] All = { Pending, Published, Rejected };

        public static bool IsValid(string? s) => s != null && All.Contains(s);

        public static string Label(string? s) => s switch
        {
            Pending => "En attente de relecture",
            Published => "Publié",
            Rejected => "Non publié",
            _ => s ?? string.Empty,
        };
    }

    /// <summary>
    /// MOTIFS DE REFUS AUTORISÉS (art. D111-17 du Code de la consommation : les modalités de contrôle doivent être claires
    /// et le motif communiqué à l'auteur). UN AVIS NÉGATIF N'EST JAMAIS UN MOTIF : aucune entrée ne porte sur la note ou
    /// sur le fait que l'avis soit défavorable.
    /// </summary>
    public static class ReviewRejectReasons
    {
        public record Reason(string Code, string Label, string AuthorText);

        public static readonly IReadOnlyList<Reason> All = new[]
        {
            new Reason("injurieux", "Propos injurieux, diffamatoires ou discriminatoires",
                "Votre avis contient des propos injurieux, diffamatoires ou discriminatoires."),
            new Reason("donnees_personnelles", "Données personnelles",
                "Votre avis contient des données personnelles (adresse, téléphone, e-mail, nom d’un tiers…)."),
            new Reason("hors_sujet", "Hors sujet",
                "Votre avis ne porte ni sur l’œuvre reçue, ni sur la commande, ni sur la livraison."),
            new Reason("non_lie_achat", "Contenu non lié à l’achat",
                "Votre avis décrit une autre œuvre ou une autre expérience que cet achat."),
            new Reason("publicite", "Publicité ou lien promotionnel",
                "Votre avis contient de la publicité, un lien ou un contenu promotionnel."),
            new Reason("illicite", "Contenu illicite ou contrefaisant",
                "Votre avis ou l’une de vos photos contient un contenu illicite ou qui ne vous appartient pas."),
            new Reason("incomprehensible", "Texte incompréhensible",
                "Votre avis est incompréhensible (texte sans signification, caractères aléatoires)."),
            new Reason("conflit_interets", "Conflit d’intérêts",
                "Votre avis a été rédigé en situation de conflit d’intérêts (salarié, concurrent, contrepartie…)."),
        };

        public static Reason? Find(string? code) => All.FirstOrDefault(r => r.Code == code);
        public static string Label(string? code) => Find(code)?.Label ?? code ?? string.Empty;
    }

    /// <summary>Motifs proposés au visiteur qui signale un avis.</summary>
    public static class ReviewReportReasons
    {
        public static readonly IReadOnlyList<(string Code, string Label)> All = new[]
        {
            ("faux_avis", "Je pense que cet avis est faux"),
            ("injurieux", "Propos injurieux ou discriminatoires"),
            ("donnees_personnelles", "Données personnelles"),
            ("hors_sujet", "Hors sujet"),
            ("autre", "Autre raison"),
        };

        public static bool IsKnown(string? code) => All.Any(r => r.Code == code);
        public static string Label(string? code) => All.FirstOrDefault(r => r.Code == code).Label ?? code ?? string.Empty;
    }

    /// <summary>
    /// LES RÈGLES DES AVIS, SANS BASE (testées) : qui peut noter, validation du formulaire, nom publié, statistiques,
    /// politique affichée sur le site.
    /// </summary>
    public static class ReviewRules
    {
        public const int MinBody = 20;
        public const int MaxBody = 2000;
        public const int MaxTitle = 120;
        public const int MaxCity = 80;
        public const int MaxPhotos = 3;
        public const int MaxReply = 2000;
        public const int MaxReportDetails = 1000;
        /// <summary>Délai de modération annoncé (jours ouvrés).</summary>
        public const int ModerationBusinessDays = 3;
        /// <summary>Durée d'affichage d'un avis publié : au-delà, il n'est plus montré ni compté (politique affichée).</summary>
        public const int RetentionYears = 3;

        public static IReadOnlyDictionary<int, int> EmptyDistribution() =>
            new Dictionary<int, int> { [5] = 0, [4] = 0, [3] = 0, [2] = 0, [1] = 0 };

        /// <summary>
        /// VRAI ACHETEUR : seule une commande LIVRÉE ouvre le droit de noter. Null si oui, sinon la phrase pour le client.
        /// </summary>
        public static string? CannotReview(Order order)
        {
            if (order.Status == OrderStatuses.Delivered) return null;
            return order.Status is OrderStatuses.Cancelled or OrderStatuses.Refunded
                ? "Cette commande a été annulée ou remboursée : elle ne peut pas recevoir d’avis."
                : "Vous pourrez donner votre avis dès que votre commande vous aura été livrée.";
        }

        /// <summary>Le formulaire nettoyé, ou la raison du refus.</summary>
        public static (ReviewInput? Clean, string? Error) Validate(ReviewInput input)
        {
            if (input.Rating is < 1 or > 5) return (null, "Choisissez une note de 1 à 5 étoiles.");
            var body = Normalize(input.Body);
            if (body.Length < MinBody) return (null, $"Votre avis doit contenir au moins {MinBody} caractères.");
            if (body.Length > MaxBody) return (null, $"Votre avis ne peut pas dépasser {MaxBody} caractères.");
            var title = Normalize(input.Title);
            if (title.Length > MaxTitle) return (null, $"Le titre ne peut pas dépasser {MaxTitle} caractères.");
            var city = Normalize(input.City);
            if (city.Length > MaxCity) return (null, $"La ville ne peut pas dépasser {MaxCity} caractères.");
            if (!input.Consent)
                return (null, "Cochez la case de consentement : elle autorise la publication de votre prénom, de l’initiale de votre nom et de vos photos.");
            return (new ReviewInput(input.Rating, title.Length == 0 ? null : title, body, city.Length == 0 ? null : city, true), null);
        }

        /// <summary>Espaces en trop retirés, paragraphes gardés (deux retours au plus), caractères de contrôle retirés.</summary>
        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            var cleaned = new string(text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Where(c => c == '\n' || !char.IsControl(c)).ToArray());
            var lines = cleaned.Split('\n').Select(l => string.Join(' ', l.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
            var joined = string.Join('\n', lines).Trim();
            while (joined.Contains("\n\n\n")) joined = joined.Replace("\n\n\n", "\n\n");
            return joined;
        }

        /// <summary>Initiale du nom : première lettre, en majuscule (null sans nom).</summary>
        public static string? Initial(string? lastName)
        {
            var c = (lastName ?? string.Empty).Trim().FirstOrDefault(char.IsLetter);
            return c == default ? null : char.ToUpper(c, CultureInfo.GetCultureInfo("fr-FR")).ToString();
        }

        /// <summary>« Camille E. » ; « Camille » sans nom ; « Client Mimiarte » sans prénom.</summary>
        public static string DisplayName(string? firstName, string? lastInitial)
        {
            var first = (firstName ?? string.Empty).Trim();
            if (first.Length == 0) return "Client Mimiarte";
            first = char.ToUpper(first[0], CultureInfo.GetCultureInfo("fr-FR")) + first[1..];
            return string.IsNullOrWhiteSpace(lastInitial) ? first : $"{first} {lastInitial.Trim()[0]}.";
        }

        /// <summary>Moyenne (une décimale), nombre et répartition 5 → 1 d'une liste de notes.</summary>
        public static ReviewSummary Summarize(IEnumerable<int> ratings)
        {
            var list = ratings.Where(r => r is >= 1 and <= 5).ToList();
            var distribution = Enumerable.Range(1, 5).Reverse().ToDictionary(n => n, n => list.Count(r => r == n));
            if (list.Count == 0) return new ReviewSummary(0, 0, distribution);
            var average = Math.Round(list.Average(), 1, MidpointRounding.AwayFromZero);
            return new ReviewSummary(average, list.Count, distribution);
        }

        /// <summary>
        /// MODIFICATION PAR L'AUTEUR : permise tant que l'avis existe ; un avis publié (ou refusé) qui change REPASSE EN
        /// MODÉRATION — il disparaît du site jusqu'à la nouvelle relecture.
        /// </summary>
        public static string StatusAfterAuthorEdit(string current) => ReviewStatuses.Pending;

        /// <summary>Un avis n'est visible du public que publié, et pendant la durée de conservation annoncée.</summary>
        public static DateTime VisibleSince(DateTime nowUtc) => nowUtc.AddYears(-RetentionYears);
    }

    /// <summary>
    /// LIEN « DONNER MON AVIS » SIGNÉ, SANS COMPTE (courriel « Demande d'avis après la livraison », variable {{lien_avis}}).
    /// Le jeton porte le numéro de commande et une signature HMAC-SHA256 dont la clé est le jeton de suivi de la commande
    /// (256 bits aléatoires, jamais publié) : impossible à fabriquer sans avoir reçu l'e-mail, et il ne révèle pas le
    /// jeton de suivi. Aucun secret de configuration n'est nécessaire.
    /// </summary>
    public static class ReviewLinks
    {
        private const string Scope = "avis:";

        public static string Token(string orderNumber, string trackingToken)
            => $"{orderNumber}.{Signature(orderNumber, trackingToken)}";

        /// <summary>Le numéro de commande annoncé par le jeton (à vérifier ensuite avec <see cref="Matches"/>), ou null.</summary>
        public static string? OrderNumberOf(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) || token.Length > 120) return null;
            var dot = token.LastIndexOf('.');
            if (dot <= 0 || dot == token.Length - 1) return null;
            var number = token[..dot];
            return OrderNumbers.Parse(number) == null ? null : number;
        }

        /// <summary>Le jeton correspond-il à cette commande ? (comparaison à temps constant)</summary>
        public static bool Matches(string? token, string orderNumber, string trackingToken)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(trackingToken)) return false;
            var expected = Encoding.ASCII.GetBytes(Token(orderNumber, trackingToken));
            var given = Encoding.ASCII.GetBytes(token);
            return CryptographicOperations.FixedTimeEquals(expected, given);
        }

        private static string Signature(string orderNumber, string trackingToken)
        {
            using var h = new HMACSHA256(Encoding.UTF8.GetBytes(trackingToken));
            var mac = h.ComputeHash(Encoding.UTF8.GetBytes(Scope + orderNumber));
            return Convert.ToBase64String(mac).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
