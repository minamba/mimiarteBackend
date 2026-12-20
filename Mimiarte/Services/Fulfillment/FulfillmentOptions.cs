namespace Mimiarte.Api.Services.Fulfillment
{
    /// <summary>
    /// Section « Fulfillment » de la configuration.
    /// Provider : fournisseur des NOUVELLES commandes (« printumo », « manual »…). Les commandes déjà passées
    /// restent suivies chez le fournisseur enregistré sur elles. La valeur est relue à chaud (sans redémarrage).
    /// </summary>
    public class FulfillmentOptions
    {
        public const string Section = "Fulfillment";

        public string Provider { get; set; } = ManualFulfillmentProvider.ProviderName;

        public PrintumoOptions Printumo { get; set; } = new();
    }

    /// <summary>
    /// Printumo : adresse de l'API, clé (secret) et correspondance entre NOS codes produits et leur catalogue.
    /// Chez Printumo, un même format n'a pas le même identifiant selon le type d'impression
    /// (40×30 = 63 en papier, 23 en toile) : formats, cadres et passe-partout sont donc décrits PAR SUPPORT.
    /// </summary>
    public class PrintumoOptions
    {
        public string BaseUrl { get; set; } = "https://printumo.com/api/v1";

        /// <summary>Clé utilisée pour les appels. En configuration : la clé SANDBOX (développement et tests).</summary>
        public string? ApiKey { get; set; }

        /// <summary>
        /// Clé LIVE de production (créée chez Printumo sans « Sandbox mode »). Elle remplace ApiKey uniquement quand Stripe
        /// est en clés live (sk_live_…) : avec Stripe en test, on reste en sandbox pour ne jamais fabriquer une commande
        /// payée avec une carte de test. Secret : jamais dans Git.
        /// </summary>
        public string? LiveApiKey { get; set; }

        /// <summary>Met la clé live en service si elle est renseignée ET que Stripe est en live. Renvoie vrai dans ce cas.</summary>
        public static bool ApplyLiveKey(PrintumoOptions o, bool stripeLive)
        {
            if (string.IsNullOrWhiteSpace(o.LiveApiKey) || !stripeLive) return false;
            o.ApiKey = o.LiveApiKey.Trim();
            return true;
        }

        /// <summary>
        /// Clé qui signe les webhooks. Printumo (support, 2026-12-16) : c'est la PLUS ANCIENNE clé LIVE du compte, jamais
        /// une clé sandbox. À renseigner si elle diffère de ApiKey (repli : ApiKey). Secret : hors des fichiers en production.
        /// </summary>
        public string? WebhookKey { get; set; }

        /// <summary>Nos supports (« papier », « toile »…) → leur description chez Printumo.</summary>
        public Dictionary<string, PrintumoSupport> Supports { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Bord des toiles (champ canvas_wrapping de chaque ligne toile). Vide : bord miroir de Printumo (défaut).</summary>
        public PrintumoCanvasEdge CanvasEdge { get; set; } = new();
    }

    /// <summary>
    /// Bord des toiles (https://printumo.com/api-docs, « Canvas wrapping », lu le 20/12/2026) : chaque ligne toile peut
    /// porter canvas_wrapping = {"wrap_type": "solid_color", "wrap_color": "#RRGGBB"}, ou "stretched", ou "mirrored"
    /// (défaut si absent). Jamais sur une ligne papier (422 chez Printumo).
    /// Style « solid_color » sans couleur : aucune toile ne part (sinon bord miroir : le M serait recopié sur la tranche).
    /// La couleur n'a PAS de valeur par défaut : c'est Min's qui la choisit.
    /// </summary>
    public class PrintumoCanvasEdge
    {
        public const string SolidColor = "solid_color";
        public static readonly string[] Styles = { "mirrored", "stretched", SolidColor };

        /// <summary>« solid_color », « stretched » ou « mirrored » ; vide = rien n'est envoyé (miroir chez Printumo).</summary>
        public string? Style { get; set; }

        /// <summary>Couleur du bord uni, « #RRGGBB ».</summary>
        public string? Color { get; set; }
    }

    public class PrintumoSupport
    {
        public int PrintTypeId { get; set; }
        public int MarketId { get; set; }

        /// <summary>Export CSV public des tarifs de ce support ({country} = code pays, ex. FR).</summary>
        public string? PriceCsvUrl { get; set; }

        /// <summary>Nos formats (« 40x30 », « 70x50 », grand côté en premier, en cm) → size_id.</summary>
        public Dictionary<string, int> Sizes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Nos cadres (« aucun », « noir »…) → framing_id.</summary>
        public Dictionary<string, int> Frames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Nos passe-partout (« aucun », « blanc »…) → passepartout_id (vide si le support n'en a pas).</summary>
        public Dictionary<string, int> Mats { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}
