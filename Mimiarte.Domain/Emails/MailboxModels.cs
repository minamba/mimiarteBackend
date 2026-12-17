namespace Mimiarte.Domain.Emails
{
    // MESSAGERIE (repris de School IA, « Mails › Messagerie ») : la boîte commune du Support, et la boîte
    // personnelle @mimiarte.com de chaque membre de l'équipe (« Ma boîte »), lues en IMAP et répondues en SMTP
    // depuis l'administration. Ces types ne dépendent d'aucune bibliothèque : ils traversent l'Api et le front.

    /// <summary>Les deux boîtes de l'écran : « Ma boîte » (personnelle) ou « Support » (commune).</summary>
    public static class MailboxKinds
    {
        public const string Personal = "moi";
        public const string Support = "support";

        /// <summary>« support », sinon la boîte personnelle (comme School IA : la valeur inconnue retombe sur « moi »).</summary>
        public static string Normalize(string? mailbox) =>
            string.Equals(mailbox?.Trim(), Support, StringComparison.OrdinalIgnoreCase) ? Support : Personal;

        /// <summary>
        /// La clé d'attribution de signature de la boîte Support, dans email_signature_assignments.user_id
        /// (les autres lignes portent l'identifiant d'un compte du serveur d'identité, jamais ce texte).
        /// </summary>
        public const string SupportSignatureKey = "boite:support";

        /// <summary>
        /// La ligne de mailbox_accounts qui garde le mot de passe CHIFFRÉ de la boîte Support, saisi par le super-admin
        /// depuis l'écran (même clé que l'attribution de signature : ce n'est l'identifiant d'aucun compte).
        /// </summary>
        public const string SupportAccountKey = "boite:support";
    }

    /// <summary>Les trois dossiers (School IA) : réception et envoyés sont les dossiers IMAP ; les brouillons sont en base.</summary>
    public static class MailFolders
    {
        public const string Inbox = "reception";
        public const string Sent = "envoyes";
        public const string Drafts = "brouillons";

        /// <summary>Un dossier connu, sinon la réception.</summary>
        public static string Normalize(string? folder) => folder?.Trim().ToLowerInvariant() switch
        {
            Sent => Sent,
            Drafts => Drafts,
            _ => Inbox,
        };
    }

    /// <summary>Une adresse, avec son nom quand le message en donne un.</summary>
    public record MailAddressInfo(string? Name, string Address);

    /// <summary>Une ligne de la liste : ce qu'on lit sans ouvrir le message.</summary>
    public class MailSummary
    {
        /// <summary>L'identifiant IMAP (UID) du message dans son dossier.</summary>
        public uint Id { get; set; }
        public string? FromName { get; set; }
        public string? FromAddress { get; set; }
        /// <summary>L'adresse « Répondre à », seulement si elle diffère de l'expéditeur (formulaire de contact).</summary>
        public string? ReplyTo { get; set; }
        public string? ToName { get; set; }
        public string? ToAddress { get; set; }
        public string? Subject { get; set; }
        public DateTime Date { get; set; }
        public bool Read { get; set; }
        /// <summary>Drapeau IMAP \Answered.</summary>
        public bool Answered { get; set; }
        public string? Excerpt { get; set; }
        public bool HasAttachments { get; set; }
    }

    /// <summary>Une pièce jointe reçue, sans son contenu.</summary>
    public record MailAttachmentInfo(string FileName, string ContentType, long Size);

    /// <summary>Le message ouvert, avec son corps NETTOYÉ (scripts retirés, images distantes bloquées par défaut).</summary>
    public class MailDetail : MailSummary
    {
        public List<MailAddressInfo> Recipients { get; set; } = new();
        public List<MailAddressInfo> Copies { get; set; } = new();
        public string? Html { get; set; }
        public string? Text { get; set; }
        /// <summary>Vrai si des images distantes ont été neutralisées.</summary>
        public bool ImagesBlocked { get; set; }
        public List<MailAttachmentInfo> Attachments { get; set; } = new();
    }

    /// <summary>
    /// Le contenu d'un dossier, OU la raison pour laquelle on n'a pas pu le lire (School IA : une boîte injoignable
    /// n'est pas une boîte vide).
    /// </summary>
    public record MailListResult(IReadOnlyList<MailSummary> Messages, string? Error = null, int Total = 0, int Unread = 0);

    /// <summary>Les compteurs des dossiers, lus en une connexion (STATUS).</summary>
    public record MailCounters(int Inbox, int Unread, int Sent, string? Error = null);

    /// <summary>Le compte rendu d'un envoi, tel que le serveur l'a dit (destinataire réel, accusé SMTP, copie dans « Envoyés »).</summary>
    public record MailSendResult(bool Sent, string? Recipient = null, string? ServerReply = null, bool CopySaved = false, string? Detail = null);

    /// <summary>Une boîte enregistrée : adresse et mot de passe CHIFFRÉ (jamais en clair, ni en base ni au journal).</summary>
    public record MailboxAccountRecord(string UserId, string Address, string EncryptedPassword, DateTime UpdatedAt);

    /// <summary>Un brouillon de la messagerie, à son auteur (School IA, BrouillonMail : en base, pas dans « Drafts » en IMAP).</summary>
    /// <remarks><c>OriginId</c> nul : un nouveau message (« Écrire un nouveau message »), pas une réponse.</remarks>
    /// <remarks>
    /// <c>Html</c> / <c>FullHtml</c> : le mode « HTML complet » d'un nouveau message (School IA garde le HTML dans le
    /// brouillon) ; le texte et le HTML sont gardés tous les deux, la case dit lequel part.
    /// </remarks>
    public record MailDraft(
        int Id,
        long? OriginId,
        string? To,
        string? Subject,
        string Body,
        string? Cc,
        string? Bcc,
        DateTime UpdatedAt,
        string? Html = null,
        bool FullHtml = false);

    /// <summary>Ce qu'on enregistre d'un brouillon.</summary>
    public record MailDraftInput(int? Id, long? OriginId, string? To, string? Subject, string? Body, string? Cc, string? Bcc,
        string? Html = null, bool FullHtml = false);

    /// <summary>Une attribution de signature : un compte de l'équipe, ou la boîte Support ; avec la fonction affichée.</summary>
    /// <param name="Title">La ligne sous le nom (« Fondateur & directeur artistique », « Service client ») ; null : le rôle.</param>
    /// <param name="Email">L'adresse affichée dans la signature (ex. contact@mimiarte.com) ; null : celle du compte ou de la boîte.</param>
    public record EmailSignatureAssignmentInfo(string Key, int? SignatureId, string? Title, string? Email = null);
}
