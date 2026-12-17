namespace Mimiarte.Dal.Entities
{
    /// <summary>Modèle d'e-mail de l'admin (table email_templates).</summary>
    public partial class EmailTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Description { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string? Title { get; set; }
        public string Body { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastSentAt { get; set; }
        public string? LastSentSummary { get; set; }

        // ---------- Courriels automatiques (School IA, ModeleMail : une seule table pour les deux natures) ----------

        /// <summary>« diffusion » ou « automatique ».</summary>
        public string Nature { get; set; } = "diffusion";
        /// <summary>Code d'un courriel créé d'office (unique) ; null pour un modèle créé depuis l'écran.</summary>
        public string? Code { get; set; }
        /// <summary>Catégorie de la liste (« Avis », « Fidélité »…).</summary>
        public string? Theme { get; set; }
        /// <summary>« service » ou « commercial » (automatiques seulement).</summary>
        public string? Purpose { get; set; }
        public string? Trigger { get; set; }
        public int DelayValue { get; set; }
        public string? DelayUnit { get; set; }
        /// <summary>Heure d'envoi, horloge de Paris.</summary>
        public TimeOnly? SendHour { get; set; }
        public string? Frequency { get; set; }
        public int? WeekDay { get; set; }
        public int? MonthDay { get; set; }
        public string? Segments { get; set; }
        public bool Active { get; set; }
        public DateTime? ActivatedAt { get; set; }
        public DateTime? LastOccurrence { get; set; }
        public DateTime? LastRunAt { get; set; }
        public string? LastResult { get; set; }

        // ---------- Mode « HTML complet » (School IA ; migration AddEmailFullHtml) ----------

        /// <summary>Le HTML entier du courriel, gardé à côté du texte (basculer ne perd rien).</summary>
        public string? FullHtml { get; set; }
        /// <summary>Case « HTML complet » cochée : c'est le HTML qui part, sans le gabarit du site.</summary>
        public bool IsFullHtml { get; set; }

        public virtual ICollection<EmailTemplatePiece> Pieces { get; set; } = new List<EmailTemplatePiece>();
    }

    /// <summary>
    /// Le journal des courriels automatiques (table email_automation_sends ; School IA, EnvoiAutomatique). LA GARDE CONTRE
    /// LE DOUBLON : une ligne est écrite AVANT l'envoi, l'index unique (template_id, key) refuse la seconde. Entre un e-mail
    /// manquant et un e-mail en double, le premier se pardonne.
    /// </summary>
    public partial class EmailAutomationSend
    {
        public long Id { get; set; }
        public int TemplateId { get; set; }
        /// <summary>Ce qui ne doit arriver qu'une fois : « commande:12 », « client:7 », « envoi:202612011000:a@b.fr ».</summary>
        public string Key { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string Recipient { get; set; } = string.Empty;
        /// <summary>L'instant où l'envoi était dû (UTC).</summary>
        public DateTime Occurrence { get; set; }
        /// <summary>reserve, envoye, echec, ecarte.</summary>
        public string Status { get; set; } = string.Empty;
        public string? Error { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? SentAt { get; set; }

        public virtual EmailTemplate? Template { get; set; }
    }

    /// <summary>Image ou document d'un modèle (table email_template_pieces). Le contenu est en base : 5 Mo au plus par message.</summary>
    public partial class EmailTemplatePiece
    {
        public int Id { get; set; }
        public int TemplateId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long Size { get; set; }
        public int Position { get; set; }
        public byte[] Data { get; set; } = Array.Empty<byte>();
        public DateTime CreatedAt { get; set; }

        public virtual EmailTemplate? Template { get; set; }
    }

    /// <summary>Modèle de signature (table email_signatures) : des choix, la mise en page est celle du site.</summary>
    public partial class EmailSignature
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? Closing { get; set; }
        public string? FreeLine { get; set; }
        public string? Phone { get; set; }
        public bool ShowRole { get; set; } = true;
        public bool ShowEmail { get; set; } = true;
        public bool ShowSite { get; set; } = true;
        public string Color { get; set; } = "#151515";
        public bool IsDefault { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    /// <summary>
    /// Signature attribuée (table email_signature_assignments) : user_id = compte du serveur d'identité, ou
    /// « boite:support » pour la boîte Support (MailboxKinds.SupportSignatureKey).
    /// </summary>
    public partial class EmailSignatureAssignment
    {
        public string UserId { get; set; } = string.Empty;
        /// <summary>Null : le modèle par défaut (la ligne ne sert alors qu'à garder la fonction saisie).</summary>
        public int? SignatureId { get; set; }
        /// <summary>La fonction affichée sous le nom (80 caractères) ; null : le rôle du compte, ou « Service client ».</summary>
        public string? Title { get; set; }
        /// <summary>L'adresse affichée dans la signature (256) ; null : l'adresse du compte, ou de la boîte Support.</summary>
        public string? DisplayEmail { get; set; }
        public DateTime UpdatedAt { get; set; }

        public virtual EmailSignature? Signature { get; set; }
    }

    /// <summary>Historique des e-mails (table email_logs) : un e-mail parti (ou tenté) vers un destinataire.</summary>
    public partial class EmailLog
    {
        public long Id { get; set; }
        public DateTime SentAt { get; set; }
        public string Recipient { get; set; } = string.Empty;
        public int? CustomerId { get; set; }
        public string Subject { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string? Error { get; set; }
        public string? SentBy { get; set; }
        public int? TemplateId { get; set; }
        /// <summary>Le message tel qu'il est parti (aperçu de l'historique) ; null pour les e-mails à lien secret.</summary>
        public string? Html { get; set; }
    }

    /// <summary>
    /// La boîte personnelle d'un membre de l'équipe (table mailbox_accounts ; School IA, BoiteMailAdmin) : une par compte,
    /// son adresse @mimiarte.com et son mot de passe CHIFFRÉ (AES-GCM, clé hors base : voir MailboxSecretProtector).
    /// </summary>
    public partial class MailboxAccount
    {
        public int Id { get; set; }
        public string UserId { get; set; } = string.Empty;
        public string Address { get; set; } = string.Empty;
        /// <summary>Nonce, étiquette et texte chiffré, en base64 — jamais le mot de passe en clair.</summary>
        public string EncryptedPassword { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    /// <summary>
    /// Un brouillon de la messagerie (table mailbox_drafts ; School IA, BrouillonMail) : enregistré au fil de la frappe,
    /// en base plutôt que dans « Drafts » en IMAP (une connexion toutes les deux secondes serait refusée par l'hébergeur).
    /// À SON AUTEUR, même sur la boîte commune du Support.
    /// </summary>
    public partial class MailboxDraft
    {
        public int Id { get; set; }
        public string UserId { get; set; } = string.Empty;
        /// <summary>« moi » ou « support ».</summary>
        public string Mailbox { get; set; } = string.Empty;
        /// <summary>L'UID IMAP du message de la réception auquel on répond ; nul pour un nouveau message.</summary>
        public long? OriginId { get; set; }
        public string? To { get; set; }
        public string? Cc { get; set; }
        public string? Bcc { get; set; }
        public string? Subject { get; set; }
        public string Body { get; set; } = string.Empty;
        /// <summary>Le HTML complet d'un nouveau message (gardé à côté du texte).</summary>
        public string? Html { get; set; }
        /// <summary>Case « HTML complet » cochée.</summary>
        public bool FullHtml { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
