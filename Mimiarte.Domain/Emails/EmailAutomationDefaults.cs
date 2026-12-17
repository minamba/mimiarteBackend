namespace Mimiarte.Domain.Emails
{
    /// <summary>Un courriel automatique créé d'office (School IA, ModelesMailSeeder).</summary>
    public sealed record DefaultAutomation(
        string Code,
        string Name,
        string Description,
        string Theme,
        string Subject,
        string Title,
        string Body,
        EmailAutomationSettings Settings,
        string? PreviousBody = null);

    /// <summary>
    /// LES COURRIELS AUTOMATIQUES CRÉÉS D'OFFICE — TOUS ÉTEINTS : le propriétaire les relit (aperçu, test à soi-même) avant
    /// de les allumer. Créés une seule fois par code au démarrage de l'Api (jamais réécrits : ce que l'admin a modifié est
    /// gardé). Comme les courriels reliés à un code chez School IA, ils ne se suppriment pas : ils s'éteignent.
    /// Aucune signature : ils partent de no-reply@ (décision du propriétaire).
    /// </summary>
    public static class EmailAutomationDefaults
    {
        public const string ThemeWelcome = "Bienvenue";
        public const string ThemeOrders = "Commandes";
        public const string ThemeReviews = "Avis";
        public const string ThemeCheckout = "Panier et paiement";
        public const string ThemeLoyalty = "Fidélité";

        /// <summary>Les catégories proposées dans le champ « Catégorie » (on peut en écrire d'autres).</summary>
        public static readonly string[] Themes = { ThemeWelcome, ThemeOrders, ThemeReviews, ThemeCheckout, ThemeLoyalty };

        private static EmailAutomationSettings Event(string trigger, string purpose, int delay, string unit, int? hour) => new()
        {
            Trigger = trigger,
            Purpose = purpose,
            DelayValue = delay,
            DelayUnit = unit,
            SendHour = hour is int h ? new TimeOnly(h, 0) : null,
            Active = false,
        };

        /// <summary>
        /// Texte d'origine de « Demande d'avis après la livraison » (avant la page d'avis : il invitait à répondre par
        /// e-mail). Un modèle dont le message est RESTÉ ce texte est mis à jour au démarrage ; un texte modifié par le
        /// propriétaire n'est jamais touché.
        /// </summary>
        public const string ReviewRequestBodyV1 =
            "Bonjour {{prenom}},\n\n"
            + "Votre œuvre « {{oeuvre}} » vous a été livrée il y a une semaine. A-t-elle trouvé sa place chez vous ?\n\n"
            + "Votre avis nous aide à progresser : la qualité de l’impression, le rendu des couleurs, le cadre, l’emballage, le délai de livraison. Deux ou trois phrases suffisent.\n\n"
            + "Écrivez-nous à {{adresse_contact}} en rappelant votre numéro de commande, {{numero_commande}}. Une photo de l’œuvre accrochée est toujours un plaisir à recevoir.\n\n"
            + "Merci d’avoir choisi Mimiarte.";

        /// <summary>Texte actuel : renvoie vers la page « Donner votre avis » de la commande ({{lien_avis}}). Sans contrepartie.</summary>
        public const string ReviewRequestBody =
            "Bonjour {{prenom}},\n\n"
            + "Votre œuvre « {{oeuvre}} » vous a été livrée il y a une semaine. A-t-elle trouvé sa place chez vous ?\n\n"
            + "Votre avis aide d’autres amateurs d’art à choisir, et nous aide à progresser : la qualité de l’impression, le rendu des couleurs, le cadre, l’emballage, le délai de livraison. Deux ou trois phrases suffisent ; vous pouvez aussi joindre une photo de l’œuvre chez vous.\n\n"
            + "[[Donner mon avis]]({{lien_avis}})\n\n"
            + "Votre avis est publié après relecture, qu’il soit positif ou négatif, avec votre prénom et l’initiale de votre nom.\n\n"
            + "Une question sur votre commande {{numero_commande}} ? Écrivez-nous à {{adresse_contact}}.\n\n"
            + "Merci d’avoir choisi Mimiarte.";

        private static EmailAutomationSettings OrderEmail() => new() { Purpose = EmailPurposes.Service, Trigger = null, Active = false };

        public static readonly IReadOnlyList<DefaultAutomation> All = new[]
        {
            // ---------- BIENVENUE ----------
            new DefaultAutomation(
                "BIENVENUE_COMPTE",
                "Bienvenue après la création du compte",
                "Accueille le nouveau client 30 minutes après la création de son compte, une fois son adresse confirmée. Information sur le compte, sans offre.",
                ThemeWelcome,
                "Bienvenue chez Mimiarte",
                "Bienvenue chez Mimiarte",
                "Bonjour {{prenom}},\n\n"
                + "Votre compte Mimiarte est ouvert. Merci de votre confiance.\n\n"
                + "Chaque œuvre de la galerie est imprimée et encadrée à la commande dans notre atelier européen, sur des papiers et des toiles choisis pour durer. Rien n’est produit d’avance : votre tableau est préparé pour vous.\n\n"
                + "Depuis votre compte, vous retrouvez vos commandes et leur suivi, vos adresses de livraison et vos préférences d’e-mails.\n\n"
                + "[[Accéder à mon compte]]({{lien_compte}})\n\n"
                + "Une question sur un format, une finition ou une livraison ? Écrivez-nous à {{adresse_contact}} : nous vous répondons personnellement.",
                Event(EmailTriggers.Signup, EmailPurposes.Service, 30, EmailDelayUnits.Minutes, null)),

            // ---------- COMMANDES ----------
            new DefaultAutomation(
                OrderEmailCodes.Confirmation,
                "Confirmation de commande",
                "Envoyé dès que le paiement est validé. Éteint : le texte d’origine part. Allumé : ce texte, avec le récapitulatif de la commande ajouté dessous.",
                ThemeOrders,
                "Merci pour votre commande {{numero_commande}}",
                "Merci {{prenom}}, votre commande est confirmée.",
                "Votre œuvre est imprimée et encadrée à la commande dans notre atelier européen, puis expédiée en livraison suivie. Nous vous écrivons à chaque étape.\n\n"
                + "[[Voir le suivi de ma commande]]({{lien_suivi}})",
                OrderEmail()),
            new DefaultAutomation(
                OrderEmailCodes.Shipped,
                "Commande expédiée",
                "Envoyé dès que la commande est expédiée. Éteint : le texte d’origine part. Allumé : ce texte, avec le transporteur et le suivi du colis ajoutés dessous.",
                ThemeOrders,
                "Votre œuvre est en route — {{numero_commande}}",
                "Votre œuvre est en route.",
                "[[Voir le suivi de ma commande]]({{lien_suivi}})",
                OrderEmail()),
            new DefaultAutomation(
                OrderEmailCodes.Delivered,
                "Commande livrée",
                "Envoyé dès que la commande est livrée. Éteint : le texte d’origine part. Allumé : ce texte.",
                ThemeOrders,
                "Votre œuvre est arrivée — {{numero_commande}}",
                "Votre œuvre est arrivée. Belle découverte !",
                "Une question ou un défaut à la réception ? Répondez simplement à cet e-mail : nous trouvons une solution avec vous.\n\n"
                + "[[Voir ma commande]]({{lien_suivi}})",
                OrderEmail()),
            new DefaultAutomation(
                OrderEmailCodes.Refunded,
                "Commande remboursée",
                "Envoyé dès que la commande est remboursée. Éteint : le texte d’origine part. Allumé : ce texte, avec le montant remboursé ajouté dessous.",
                ThemeOrders,
                "Remboursement de votre commande {{numero_commande}}",
                "Votre commande a été remboursée.",
                "Le remboursement apparaît sous 5 à 10 jours selon votre banque.\n\n"
                + "[[Voir ma commande]]({{lien_suivi}})",
                OrderEmail()),
            new DefaultAutomation(
                "COMMANDE_CONSEILS_ACCROCHAGE",
                "Conseils d’accrochage après la livraison",
                "Deux jours après la livraison, à 10 h : comment installer et entretenir l’œuvre. Lié à la commande, sans offre.",
                ThemeOrders,
                "Quelques conseils pour votre œuvre",
                "Pour que votre œuvre garde son éclat",
                "Bonjour {{prenom}},\n\n"
                + "« {{oeuvre}} » est arrivée chez vous il y a deux jours. Voici quelques conseils pour l’installer et la garder belle longtemps.\n\n"
                + "**Choisir l’emplacement.** Évitez le plein soleil et la proximité d’un radiateur : la lumière directe et la chaleur fatiguent les couleurs avec le temps.\n\n"
                + "**Trouver la bonne hauteur.** Placez le centre de l’œuvre à hauteur des yeux, environ 1,50 m du sol. Au-dessus d’un canapé, laissez 20 à 25 cm entre le haut du dossier et le bas du cadre.\n\n"
                + "**L’entretenir.** Un chiffon doux et sec suffit. Aucun produit ménager sur le verre ni sur la toile.\n\n"
                + "Un défaut constaté au déballage ? Écrivez-nous à {{adresse_contact}} en rappelant votre numéro de commande, {{numero_commande}} : nous trouvons une solution avec vous.\n\n"
                + "[[Voir ma commande]]({{lien_suivi}})",
                Event(EmailTriggers.OrderDelivered, EmailPurposes.Service, 2, EmailDelayUnits.Days, 10)),

            // ---------- AVIS ----------
            new DefaultAutomation(
                "AVIS_APRES_LIVRAISON",
                "Demande d’avis après la livraison",
                "Sept jours après la livraison, à 10 h : demande l’avis du client sur l’œuvre reçue. Lié à la commande, sans offre.",
                ThemeReviews,
                "Votre avis sur « {{oeuvre}} »",
                "Comment trouvez-vous votre œuvre ?",
                ReviewRequestBody,
                Event(EmailTriggers.OrderDelivered, EmailPurposes.Service, 7, EmailDelayUnits.Days, 10),
                ReviewRequestBodyV1),

            // ---------- PANIER ET PAIEMENT ----------
            new DefaultAutomation(
                "PAIEMENT_NON_FINALISE",
                "Paiement commencé mais non finalisé",
                "Le lendemain à 11 h, au client dont la commande attend toujours son paiement (aucune autre commande payée depuis). Une seule fois par commande, sans offre.",
                ThemeCheckout,
                "Votre commande {{numero_commande}} n’est pas finalisée",
                "Votre commande vous attend",
                "Bonjour {{prenom}},\n\n"
                + "Vous avez commencé une commande sur Mimiarte, mais le paiement n’a pas été finalisé. Aucun paiement n’a été enregistré.\n\n"
                + "Une difficulté au moment de payer, ou une hésitation sur le format ou la finition ? Écrivez-nous à {{adresse_contact}} : nous vous aidons volontiers.\n\n"
                + "Pour reprendre votre commande, retrouvez l’œuvre sur la galerie :\n\n"
                + "[[Revoir « {{oeuvre}} »]]({{lien_oeuvre}})\n\n"
                + "Si vous avez changé d’avis, ignorez simplement ce message : nous ne vous relancerons pas.",
                Event(EmailTriggers.PaymentAbandoned, EmailPurposes.Service, 1, EmailDelayUnits.Days, 11)),

            // ---------- FIDÉLITÉ (commerciaux : inscrits aux offres seulement) ----------
            new DefaultAutomation(
                "FIDELITE_UN_AN",
                "Un an après la première commande",
                "Un an après la première commande payée, à 10 h. Commercial : seulement aux clients inscrits aux offres, avec le lien de désinscription.",
                ThemeLoyalty,
                "Un an déjà avec votre première œuvre Mimiarte",
                "Un an déjà",
                "Bonjour {{prenom}},\n\n"
                + "Il y a un an, vous passiez votre première commande sur Mimiarte. Merci de nous avoir fait confiance.\n\n"
                + "Depuis, la galerie s’est enrichie de nouvelles œuvres, toujours imprimées et encadrées à la commande dans notre atelier européen.\n\n"
                + "Si l’envie vous prend de compléter un mur ou d’offrir une œuvre, nous serons heureux de vous accueillir à nouveau.\n\n"
                + "[[Découvrir la galerie]]({{lien_galerie}})",
                Event(EmailTriggers.FirstOrder, EmailPurposes.Commercial, 365, EmailDelayUnits.Days, 10)),
            new DefaultAutomation(
                "FIDELITE_CLIENTS_INACTIFS",
                "Clients sans visite depuis 90 jours",
                "Quatre-vingt-dix jours après la dernière visite sur le site, à 10 h. Commercial : seulement aux clients inscrits aux offres.",
                ThemeLoyalty,
                "De nouvelles œuvres vous attendent sur Mimiarte",
                "La galerie a changé depuis votre dernière visite",
                "Bonjour {{prenom}},\n\n"
                + "Votre dernière visite sur Mimiarte remonte à quelques mois. Depuis, de nouvelles œuvres ont rejoint la galerie.\n\n"
                + "Prenez le temps de les découvrir : chaque tableau est imprimé et encadré à la commande, dans le format et la finition de votre choix.\n\n"
                + "[[Voir les nouveautés]]({{lien_galerie}})",
                Event(EmailTriggers.Inactive, EmailPurposes.Commercial, 90, EmailDelayUnits.Days, 10)),
            new DefaultAutomation(
                "FIDELITE_NOUVELLE_COLLECTION",
                "Nouvelle collection du mois",
                "Le 1er de chaque mois à 10 h, aux clients ayant commandé et inscrits aux offres. À compléter avant de l’allumer : le paragraphe entre crochets décrit la collection du mois.",
                ThemeLoyalty,
                "Les nouveautés du mois chez Mimiarte",
                "Les nouveautés du mois",
                "Bonjour {{prenom}},\n\n"
                + "Ce mois-ci, de nouvelles œuvres rejoignent la galerie.\n\n"
                + "[Décrivez ici la collection du mois : son thème, deux ou trois œuvres phares, ce qui les rend singulières.]\n\n"
                + "Comme toujours, chaque œuvre est imprimée et encadrée à la commande, dans le format et la finition de votre choix.\n\n"
                + "[[Découvrir la collection]]({{lien_galerie}})",
                new EmailAutomationSettings
                {
                    Trigger = EmailTriggers.Scheduled,
                    Purpose = EmailPurposes.Commercial,
                    Frequency = EmailFrequencies.Monthly,
                    MonthDay = 1,
                    SendHour = new TimeOnly(10, 0),
                    Segments = EmailSegments.Ordered,
                    Active = false,
                }),
        };
    }
}
