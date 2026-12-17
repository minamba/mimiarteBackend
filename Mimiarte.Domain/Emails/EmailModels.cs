namespace Mimiarte.Domain.Emails
{
    /// <summary>
    /// Un modèle d'e-mail (« template ») de l'admin · E-mails, repris de School IA (Message de diffusion) :
    /// nom et description pour le retrouver dans la liste, objet, titre affiché, texte et pièces.
    /// UN MESSAGE ENVOYÉ EST TOUJOURS UN MODÈLE : ce qui est parti chez les clients se retrouve dans la liste.
    /// </summary>
    public class EmailTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Subject { get; set; } = string.Empty;
        /// <summary>Titre affiché en haut du message (vide : l'objet).</summary>
        public string? Title { get; set; }
        /// <summary>Texte saisi : paragraphes, **gras**, liens, [[bouton]](url), [image:N], {{variables}}.</summary>
        public string Body { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSentAt { get; set; }
        /// <summary>« Envoyé à 120 clients (offre) », « Envoyé à un client »…</summary>
        public string? LastSentSummary { get; set; }
        public IReadOnlyList<EmailPieceInfo> Pieces { get; set; } = Array.Empty<EmailPieceInfo>();

        /// <summary>Diffusion (envoyée d'un clic) ou courriel automatique (School IA, NatureModeleMail).</summary>
        public string Nature { get; set; } = EmailTemplateNatures.Diffusion;
        /// <summary>Le code d'un courriel créé d'office (« AVIS_APRES_LIVRAISON », « COMMANDE_CONFIRMATION ») ; null sinon.</summary>
        public string? Code { get; set; }
        /// <summary>La catégorie qui regroupe les modèles dans la liste (« Avis », « Fidélité »…) ; vide : « Autres ».</summary>
        public string? Theme { get; set; }
        /// <summary>La programmation d'un courriel automatique ; null pour une diffusion.</summary>
        public EmailAutomationSettings? Automation { get; set; }

        /// <summary>
        /// LE MODE « HTML COMPLET » (School IA) : le HTML entier d'un courriel déjà mis en page, qui part tel quel, sans le
        /// gabarit du site. Gardé À CÔTÉ du texte (<see cref="Body"/>) : basculer d'un mode à l'autre ne perd rien.
        /// </summary>
        public string? FullHtml { get; set; }
        /// <summary>Case « HTML complet » cochée : c'est <see cref="FullHtml"/> qui part, pas le texte.</summary>
        public bool IsFullHtml { get; set; }

        /// <summary>Le contenu qui part réellement : le HTML complet si la case est cochée, sinon le texte.</summary>
        public string EffectiveBody => IsFullHtml ? FullHtml ?? string.Empty : Body;
        /// <summary>Le titre affiché, qui n'existe pas en HTML complet (la maquette porte le sien).</summary>
        public string? EffectiveTitle => IsFullHtml ? null : Title;
    }

    /// <summary>
    /// Ce que l'admin saisit pour créer ou modifier un modèle. <paramref name="Theme"/> null : inchangé (modification) ;
    /// <paramref name="Nature"/> : seulement à la création. <paramref name="FullHtml"/> et <paramref name="IsFullHtml"/>
    /// null : inchangés (anciens écrans).
    /// </summary>
    public record EmailTemplateInput(string? Name, string? Description, string? Subject, string? Title, string? Body,
        string? Theme = null, string? Nature = null, string? FullHtml = null, bool? IsFullHtml = null);

    /// <summary>
    /// LES RÈGLES DU MODE « HTML COMPLET », communes aux écrans et aux envois (garde-fous Mimiarte, en plus de School IA) :
    /// taille maximale, HTML vide refusé, et AUCUN COURRIEL COMMERCIAL EN HTML COMPLET SANS {{lien_desinscription}}.
    /// </summary>
    public static class EmailFullHtmlRules
    {
        /// <summary>Environ 200 Ko (même valeur que Mimiarte.Emails.EmailFullHtml.MaxLength).</summary>
        public const int MaxLength = 200_000;

        public const string TooLong =
            "Le HTML du courriel dépasse 200 000 caractères (environ 200 Ko) : allégez-le — les images se citent par leur adresse https, pas en base64.";

        public const string Empty =
            "Collez le HTML du courriel (du <!DOCTYPE html> au </html>), ou décochez « HTML complet ».";

        public const string CommercialWithoutUnsubscribe =
            "Ce courriel commercial en HTML complet ne contient pas {{lien_desinscription}} : ajoutez-le (par exemple <a href=\"{{lien_desinscription}}\">Se désinscrire</a>). Il devient le lien de désinscription propre à chaque client — sans lui, aucune offre ne part.";

        public const string NotForOrderEmails =
            "Un e-mail de commande garde le gabarit du site (le récapitulatif de la commande y est ajouté) : le HTML complet n’est pas proposé ici.";

        private static readonly System.Text.RegularExpressions.Regex Comments =
            new("<!--.*?-->", System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.Compiled);

        /// <summary>Vrai si le HTML contient {{lien_desinscription}} ailleurs que dans un commentaire (retiré à l'envoi).</summary>
        public static bool ContainsUnsubscribe(string? html) =>
            !string.IsNullOrEmpty(html) && EmailMarkupRules.ContainsUnsubscribe(Comments.Replace(html, string.Empty));

        /// <summary>La taille seule (enregistrement d'un brouillon, d'un modèle encore en cours d'écriture).</summary>
        public static string? LengthProblem(string? html) => (html?.Length ?? 0) > MaxLength ? TooLong : null;

        /// <summary>
        /// Pourquoi ce courriel ne peut pas partir en HTML complet, ou null (mode texte : rien à dire ici).
        /// <paramref name="commercial"/> : une offre (diffusion « Offre / nouveauté » ou automatique commercial).
        /// </summary>
        public static string? SendProblem(bool isFullHtml, string? html, bool commercial)
        {
            if (!isFullHtml) return null;
            if (string.IsNullOrWhiteSpace(html)) return Empty;
            if (LengthProblem(html) is { } tooLong) return tooLong;
            if (commercial && !ContainsUnsubscribe(html)) return CommercialWithoutUnsubscribe;
            return null;
        }
    }

    /// <summary>Une image (placée dans le texte par [image:N]) ou un document joint, sans son contenu.</summary>
    public record EmailPieceInfo(int Id, string Kind, string FileName, string ContentType, long Size, int Position);

    /// <summary>Une pièce avec son contenu (envoi, aperçu).</summary>
    public record EmailPiece(int Id, string Kind, string FileName, string ContentType, byte[] Data, int Position);

    public static class EmailPieceKinds
    {
        public const string Image = "image";
        public const string Document = "document";
        public static bool IsValid(string? kind) => kind is Image or Document;
    }

    /// <summary>
    /// Un modèle de signature (School IA, « Signatures ») : des CHOIX, pas du HTML. La mise en page est celle du site ;
    /// le nom, le rôle et l'adresse sont ceux de la personne qui écrit, au moment de l'envoi.
    /// </summary>
    public record EmailSignatureModel(
        int Id,
        string Name,
        string? Closing,
        string? FreeLine,
        string? Phone,
        bool ShowRole,
        bool ShowEmail,
        bool ShowSite,
        string Color,
        bool IsDefault,
        int AccountsCount);

    public record EmailSignatureInput(
        string? Name,
        string? Closing,
        string? FreeLine,
        string? Phone,
        bool ShowRole,
        bool ShowEmail,
        bool ShowSite,
        string? Color,
        bool IsDefault);

    /// <summary>Un compte de l'équipe (ouvre l'admin) : il signe avec le modèle attribué, ou celui par défaut.</summary>
    public record EmailSigner(string UserId, string? Email, string? FirstName, string? LastName, string RoleName, bool IsSuperAdmin, int? SignatureId);

    /// <summary>Une ligne de l'historique : un e-mail parti (ou tenté) vers un destinataire.</summary>
    public record EmailLogEntry(
        long Id,
        DateTime SentAt,
        string Recipient,
        int? CustomerId,
        string? CustomerName,
        string Subject,
        string Kind,
        string Status,
        string? Error,
        string? SentBy,
        bool HasPreview);

    /// <summary>Ce qu'on inscrit à l'historique au moment de l'envoi.</summary>
    public record EmailLogWrite(
        string Recipient,
        int? CustomerId,
        string Subject,
        string Kind,
        string Status,
        string? Error,
        string? SentBy,
        string? Html,
        int? TemplateId);

    public record EmailLogQuery(string? Search, DateTime? FromUtc, DateTime? ToUtc, string? Kind, string? Status, int Limit);

    /// <summary>Nature d'un e-mail, à l'historique.</summary>
    public static class EmailKinds
    {
        /// <summary>Information de service à tous les clients choisis (case « Offre » décochée).</summary>
        public const string Information = "information";
        /// <summary>Offre ou nouveauté : seulement aux inscrits aux offres, avec lien de désinscription.</summary>
        public const string Promotion = "promotion";
        /// <summary>Message écrit à un client précis, signé par la personne qui écrit.</summary>
        public const string Client = "client";
        /// <summary>Envoi de test à soi-même.</summary>
        public const string Test = "test";
        /// <summary>E-mails du compte (serveur d'identité : confirmation, mot de passe).</summary>
        public const string Account = "compte";
        /// <summary>E-mails des commandes (confirmation, expédition…), si le module Commandes les inscrit.</summary>
        public const string Order = "commande";
        /// <summary>Courriel automatique de SERVICE (les automatiques commerciaux sont inscrits en « promotion »).</summary>
        public const string Automatic = "automatique";

        public static readonly string[] All = { Information, Promotion, Client, Test, Account, Order, Automatic };
    }

    public static class EmailStatuses
    {
        public const string Sent = "envoye";
        public const string Failed = "echec";
        public static readonly string[] All = { Sent, Failed };
    }

    /// <summary>
    /// Les groupes de destinataires (School IA, « groupes de parents ») : aucun coché = tous les clients ;
    /// plusieurs = un client reçoit le message s'il est dans au moins un groupe (une seule fois par adresse).
    /// </summary>
    public static class EmailSegments
    {
        /// <summary>Clients qui ont au moins une commande payée.</summary>
        public const string Ordered = "commande";
        /// <summary>Clients qui n'ont encore jamais commandé (aucune commande payée).</summary>
        public const string NeverOrdered = "sans_commande";
        /// <summary>Clients inscrits depuis moins de 30 jours.</summary>
        public const string NewCustomers = "nouveaux";
        /// <summary>Les comptes de l'équipe (ceux qui ouvrent l'admin).</summary>
        public const string Team = "equipe";

        public static readonly IReadOnlyList<(string Code, string Label)> All = new[]
        {
            (Ordered, "Clients ayant commandé"),
            (NeverOrdered, "Clients sans commande"),
            (NewCustomers, "Nouveaux clients (30 jours)"),
            (Team, "L’équipe"),
        };

        public static bool IsKnown(string? code) => All.Any(s => s.Code == code);

        public static IReadOnlyList<string> Clean(IEnumerable<string>? codes) =>
            (codes ?? Array.Empty<string>()).Select(c => c?.Trim() ?? string.Empty).Where(IsKnown).Distinct().ToArray();
    }

    /// <summary>Un destinataire possible, tel que lu en base (client ou membre de l'équipe).</summary>
    public record EmailCandidate(
        int? CustomerId,
        string? UserId,
        string Email,
        string? FirstName,
        string? LastName,
        bool EmailConfirmed,
        bool OffersEmail,
        bool IsTeam);

    /// <summary>« Déjà reçu » (School IA, avertissement de l'écran d'envoi) : même objet, ou un e-mail non transactionnel dans les 24 h.</summary>
    public record EmailAlreadyServed(string Email, int? CustomerId, string? Name, string Reason, DateTime At);

    public static class EmailAlreadyServedReasons
    {
        public const string SameSubject = "meme_objet";
        public const string Last24Hours = "mail_24h";
    }

    /// <summary>Signataire au moment de l'envoi : la personne connectée.</summary>
    public record EmailSignerIdentity(string? FirstName, string? LastName, string? RoleName, string? Email);
}
