// Règles d'accès à l'administration, PARTAGÉES par le serveur d'identité et l'Api.
// Ce fichier est compilé dans les deux projets (lien <Compile Include> dans chaque .csproj) :
// une seule définition des droits, des rôles système, des protections et du bannissement.
// Aucune dépendance : uniquement des règles pures, testables sans base ni serveur.

namespace Mimiarte.Security
{
    /// <summary>Un droit de l'admin : une section du menu, ou un geste sensible rattaché à une section (« bloc »).</summary>
    public sealed record AdminPermissionInfo(string Key, string Label, string Group, string? Parent, string Description);

    /// <summary>Clés des droits (sections de l'admin), identiques côté front (components/admin/users/permissions.js).</summary>
    public static class AdminPermissions
    {
        public const string Collections = "collections";
        public const string Oeuvres = "oeuvres";
        public const string Themes = "themes";
        public const string Commandes = "commandes";
        public const string Clients = "clients";
        /// <summary>Admin · Avis : modérer les avis clients (publier, refuser avec motif, répondre, signalements).</summary>
        public const string Avis = "avis";
        public const string Tarifs = "tarifs";
        public const string Accueil = "accueil";
        /// <summary>Admin · Expositions virtuelles : importer, rattacher, publier ou retirer, régler par collection.</summary>
        public const string Expositions = "expositions";
        public const string Mode = "mode";
        public const string Frequentation = "frequentation";
        /// <summary>Admin · E-mails : écrire aux clients (information, offre, un client précis), modèles, envoi de test.</summary>
        public const string Emails = "emails";
        /// <summary>Historique des e-mails envoyés (séparé comme dans School IA : voir n'est pas écrire).</summary>
        public const string HistoriqueEmails = "historique_emails";
        /// <summary>
        /// Messagerie (School IA, « Mails › Messagerie ») : lire et répondre depuis SA boîte @mimiarte.com (« Ma boîte »).
        /// </summary>
        public const string Messagerie = "messagerie";
        /// <summary>Geste rattaché à « messagerie » : ouvrir la boîte commune du Support, y lire et y répondre.</summary>
        public const string MessagerieSupport = "messagerie.support";

        /// <summary>Gérer les comptes : ajouter un client, modifier nom et e-mail, déverrouiller.</summary>
        public const string Utilisateurs = "utilisateurs";
        /// <summary>Gestes sensibles, rattachés à « utilisateurs ».</summary>
        public const string UtilisateursMotDePasse = "utilisateurs.motdepasse";
        public const string UtilisateursBannir = "utilisateurs.bannir";
        public const string UtilisateursSupprimer = "utilisateurs.supprimer";

        /// <summary>
        /// Admin · Fichiers signés (P, M, G) d'une œuvre : déposer les fichiers d'impression signés et remplacer l'image
        /// du site par la version signée. Réservé au super-admin tant qu'il ne le coche pas pour un rôle (20/12/2026).
        /// </summary>
        public const string FichiersSignes = "fichiers-signes";

        /// <summary>Admin · Réseaux : statistiques des réseaux sociaux et planning des publications (22/12/2026).</summary>
        public const string Reseaux = "reseaux";
        /// <summary>Geste rattaché à « reseaux » : passer une publication à « Prêt » (validée par Min's) ou la refuser.</summary>
        public const string ReseauxValidation = "reseaux-validation";

        /// <summary>Admin · Promotions : visuel promo à la place du héros de l'accueil et offres (remises) (23/12/2026).</summary>
        public const string Promotions = "promotions";

        public static readonly IReadOnlyList<AdminPermissionInfo> All = new[]
        {
            new AdminPermissionInfo(Collections, "Collections", "Catalogue", null, "Créer et modifier les collections."),
            new AdminPermissionInfo(Oeuvres, "Œuvres", "Catalogue", null, "Créer, modifier et générer des œuvres, fichiers d’impression."),
            new AdminPermissionInfo(Themes, "Thèmes", "Catalogue", null, "Créer et modifier les thèmes de création."),
            new AdminPermissionInfo(Commandes, "Commandes", "Ventes", null, "Suivre et traiter les commandes."),
            new AdminPermissionInfo(Clients, "Clients", "Ventes", null, "Voir la liste des clients et leurs fiches, et modifier une fiche à la demande du client (contact, adresses, e-mails d’offres)."),
            new AdminPermissionInfo(Avis, "Avis", "Ventes", null, "Modérer les avis clients : publier, refuser avec un motif, répondre, masquer une photo, traiter un signalement."),
            new AdminPermissionInfo(Tarifs, "Tarifs", "Ventes", null, "Régler les prix, coûts et marges."),
            new AdminPermissionInfo(Accueil, "Page d’accueil", "Site", null, "Changer les images de la page d’accueil."),
            new AdminPermissionInfo(Expositions, "Expositions", "Site", null, "Importer, rattacher, publier ou retirer les expositions virtuelles et régler celle de chaque collection."),
            new AdminPermissionInfo(Mode, "Mode", "Site", null, "Ouvrir, fermer ou mettre le site en maintenance."),
            new AdminPermissionInfo(Frequentation, "Fréquentation", "Site", null, "Consulter les statistiques de visite."),
            new AdminPermissionInfo(Emails, "E-mails", "Communication", null, "Écrire aux clients (information, offre, un client), gérer les modèles et les courriels automatiques, s’envoyer un test."),
            new AdminPermissionInfo(HistoriqueEmails, "Historique des e-mails", "Communication", null, "Voir les e-mails envoyés, leur aperçu, et les supprimer."),
            new AdminPermissionInfo(Messagerie, "Messagerie", "Communication", null, "Connecter sa boîte @mimiarte.com, y lire ses messages et y répondre."),
            new AdminPermissionInfo(MessagerieSupport, "Boîte Support", "Communication", Messagerie, "Lire la boîte commune du Support et répondre depuis son adresse."),
            new AdminPermissionInfo(Utilisateurs, "Comptes clients", "Équipe", null, "Ajouter un client, modifier son nom ou son e-mail, déverrouiller un compte."),
            new AdminPermissionInfo(UtilisateursMotDePasse, "Modifier un mot de passe", "Équipe", Utilisateurs, "Définir un nouveau mot de passe pour un client."),
            new AdminPermissionInfo(UtilisateursBannir, "Bannir", "Équipe", Utilisateurs, "Bannir un client ou lever un bannissement."),
            new AdminPermissionInfo(UtilisateursSupprimer, "Supprimer un compte", "Équipe", Utilisateurs, "Supprimer définitivement un compte client."),
            new AdminPermissionInfo(FichiersSignes, "Fichiers signés", "Catalogue", null, "Déposer les fichiers d’impression signés (P, M, G) d’une œuvre et remplacer son image par la version signée."),
            new AdminPermissionInfo(Reseaux, "Réseaux", "Communication", null, "Voir les statistiques des réseaux sociaux, préparer et programmer les publications du planning."),
            new AdminPermissionInfo(ReseauxValidation, "Valider les publications", "Communication", Reseaux, "Passer une publication à « Prêt » (validée par Min’s) ou la refuser ; sans ce droit, rien n’est publié."),
            new AdminPermissionInfo(Promotions, "Promotions", "Ventes", null, "Afficher un visuel promo (image ou vidéo) à la place du héros de l’accueil et créer des offres (remises) sur le site, des collections, des œuvres ou des supports."),
        };

        /// <summary>
        /// Règle de Min's : « Toute nouvelle fonctionnalité d'administration devient un droit, visible pour le super admin
        /// et invisible pour les autres comptes. » Ces clés ne sont JAMAIS données par défaut à un administrateur
        /// « jamais réglé » : seul le super-admin les a d'office, les autres les reçoivent quand il les coche.
        /// Les prochaines fonctions s'ajoutent ici.
        /// </summary>
        public static readonly IReadOnlySet<string> SuperAdminOnlyByDefault = new HashSet<string>(StringComparer.Ordinal)
        {
            FichiersSignes,
            Reseaux,
            ReseauxValidation,
            Promotions,
        };

        private static readonly Dictionary<string, AdminPermissionInfo> ByKey =
            All.ToDictionary(p => p.Key, StringComparer.Ordinal);

        public static bool IsKnown(string? key) => key != null && ByKey.ContainsKey(key);

        public static IReadOnlyList<string> AllKeys { get; } = All.Select(p => p.Key).ToArray();

        /// <summary>Droits d'un administrateur jamais réglé (liste vide) : toutes les clés SAUF celles réservées au super-admin.</summary>
        public static IReadOnlyList<string> DefaultAdminKeys { get; } = AllKeys.Where(k => !SuperAdminOnlyByDefault.Contains(k)).ToArray();

        /// <summary>
        /// Nettoie une liste de droits : clés inconnues retirées, doublons retirés, ordre du catalogue.
        /// Un geste sensible sans sa section parente est retiré ; « utilisateurs » ajoute « clients »
        /// (les comptes se gèrent depuis la liste des clients).
        /// </summary>
        public static IReadOnlyList<string> Normalize(IEnumerable<string>? keys)
        {
            var set = new HashSet<string>((keys ?? Array.Empty<string>())
                .Select(k => k?.Trim().ToLowerInvariant() ?? string.Empty)
                .Where(IsKnown), StringComparer.Ordinal);

            set.RemoveWhere(k => ByKey[k].Parent is { } parent && !set.Contains(parent));
            if (set.Contains(Utilisateurs)) set.Add(Clients);

            return All.Where(p => set.Contains(p.Key)).Select(p => p.Key).ToArray();
        }

        public static string ToCsv(IEnumerable<string>? keys) => string.Join(',', Normalize(keys));

        public static IReadOnlyList<string> FromCsv(string? csv) =>
            Normalize((csv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>Rôles système : non supprimables, non renommables.</summary>
    public static class SystemRoles
    {
        /// <summary>Client du site : aucun accès à l'admin. Un compte sans rôle est un client.</summary>
        public const string Customer = "client";
        /// <summary>Administrateur : ouvre toujours l'admin ; ses sections sont réglables par le super-admin (toutes par défaut).</summary>
        public const string Admin = "administrateur";
        /// <summary>Super-admin : tout + les rôles. Un seul compte, défini par la configuration (SuperAdmin:Email).</summary>
        public const string SuperAdmin = "superadmin";

        public const string CustomerName = "Client";
        public const string AdminName = "Administrateur";
        public const string SuperAdminName = "Super-admin";

        public static readonly IReadOnlyList<(string Key, string Name)> All = new[]
        {
            (Customer, CustomerName), (Admin, AdminName), (SuperAdmin, SuperAdminName),
        };

        public static bool IsSystem(string? key) => key is Customer or Admin or SuperAdmin;

        /// <summary>Droits réels d'un rôle : fixés pour les rôles système, lus dans la liste pour les autres.</summary>
        /// Administrateur : sa liste réglée par le super-admin, ou toutes les sections tant qu'elle n'a jamais été réglée (vide),
        /// sauf les clés réservées au super-admin (AdminPermissions.SuperAdminOnlyByDefault).
        public static IReadOnlyList<string> EffectivePermissions(string? systemKey, string? csv) => systemKey switch
        {
            SuperAdmin => AdminPermissions.AllKeys,
            Admin => string.IsNullOrWhiteSpace(csv) ? AdminPermissions.DefaultAdminKeys : AdminPermissions.FromCsv(csv),
            Customer => Array.Empty<string>(),
            _ => AdminPermissions.FromCsv(csv),
        };

        /// <summary>Un rôle « ouvre l'admin » s'il donne au moins une section (Administrateur : toujours).</summary>
        public static bool OpensAdmin(string? systemKey, string? csv) => systemKey == Admin || EffectivePermissions(systemKey, csv).Count > 0;

        /// <summary>Rôles système dont le super-admin peut régler les sections (le nom, lui, ne change jamais).</summary>
        public static bool HasEditableSections(string? systemKey) => systemKey == null || systemKey == Admin;

        /// <summary>Le Super-admin n'est jamais attribuable : il est fixé par la configuration.</summary>
        public static bool IsAssignable(string? systemKey) => systemKey != SuperAdmin;

        /// <summary>
        /// Vérifie le nom d'un rôle personnalisé. <paramref name="otherNames"/> : noms des AUTRES rôles existants.
        /// Retourne le message d'erreur, ou null si le nom convient.
        /// </summary>
        public static string? ValidateName(string? name, IEnumerable<string> otherNames)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (trimmed.Length < 2) return "Le nom du rôle doit contenir au moins 2 caractères.";
            if (trimmed.Length > 60) return "Le nom du rôle est trop long (60 caractères au plus).";
            if (All.Any(r => string.Equals(r.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
                return "Ce nom est réservé à un rôle système.";
            if (otherNames.Any(n => string.Equals(n?.Trim(), trimmed, StringComparison.OrdinalIgnoreCase)))
                return "Un rôle porte déjà ce nom.";
            return null;
        }
    }

    /// <summary>Droits de la personne connectée (relus en base à chaque requête, avec un cache très court).</summary>
    public sealed record AccessProfile(
        string UserId,
        string? Email,
        bool IsSuperAdmin,
        int? RoleId,
        string RoleName,
        string RoleSystemKey,
        IReadOnlyList<string> Permissions)
    {
        public bool OpensAdmin => IsSuperAdmin || Permissions.Count > 0;

        public bool Has(string permission) => IsSuperAdmin || Permissions.Contains(permission);

        /// <summary>Au moins un des droits demandés.</summary>
        public bool HasAny(IEnumerable<string> permissions) => IsSuperAdmin || permissions.Any(Permissions.Contains);

        /// <summary>
        /// Construit le profil à partir de la ligne lue en base. Le super-admin a toujours tout ;
        /// un compte sans rôle est un client.
        /// </summary>
        public static AccessProfile Create(string userId, string? email, bool isSuperAdmin,
            int? roleId, string? roleName, string? roleSystemKey, string? roleCsv)
        {
            if (isSuperAdmin)
                return new AccessProfile(userId, email, true, roleId, SystemRoles.SuperAdminName, SystemRoles.SuperAdmin, AdminPermissions.AllKeys);

            // Rôle Super-admin en base sur un autre compte que celui de la configuration : traité comme Administrateur.
            var key = roleSystemKey == SystemRoles.SuperAdmin ? SystemRoles.Admin : roleSystemKey;
            if (roleId == null && key == null) key = SystemRoles.Customer;
            var name = key switch
            {
                SystemRoles.Customer => SystemRoles.CustomerName,
                SystemRoles.Admin => SystemRoles.AdminName,
                _ => string.IsNullOrWhiteSpace(roleName) ? "Rôle personnalisé" : roleName!,
            };
            return new AccessProfile(userId, email, false, roleId, name, key ?? string.Empty,
                SystemRoles.EffectivePermissions(key, roleCsv));
        }

        public static AccessProfile Customer(string userId, string? email) =>
            new(userId, email, false, null, SystemRoles.CustomerName, SystemRoles.Customer, Array.Empty<string>());
    }

    /// <summary>Gestes possibles sur un compte depuis l'admin.</summary>
    public enum AccountAction { Create, Edit, Password, Role, Ban, Delete, Unlock }

    /// <summary>Le compte visé par un geste.</summary>
    /// <param name="IsTeam">Le compte ouvre l'admin (Administrateur ou rôle personnalisé avec au moins une section).</param>
    public sealed record AccountTarget(string UserId, bool IsSuperAdmin, bool IsTeam);

    /// <summary>Protections des comptes (super-admin, soi-même, équipe) et droits requis pour chaque geste.</summary>
    public static class AccountRules
    {
        /// <summary>Droit nécessaire au geste (null : réservé au super-admin).</summary>
        public static string? RequiredPermission(AccountAction action) => action switch
        {
            AccountAction.Create or AccountAction.Edit or AccountAction.Unlock => AdminPermissions.Utilisateurs,
            AccountAction.Password => AdminPermissions.UtilisateursMotDePasse,
            AccountAction.Ban => AdminPermissions.UtilisateursBannir,
            AccountAction.Delete => AdminPermissions.UtilisateursSupprimer,
            _ => null,   // changer un rôle : super-admin uniquement
        };

        /// <summary>
        /// Le geste est-il permis ? Retourne la raison du refus (en français), ou null s'il est permis.
        /// Règles :
        /// - chaque geste demande son droit (changer un rôle : super-admin seulement) ;
        /// - le super-admin ne peut être ni modifié par un autre, ni supprimé, ni banni, ni rétrogradé ;
        /// - personne ne se bannit, ne se supprime ni ne change son propre rôle ;
        /// - un membre de l'équipe (compte qui ouvre l'admin) n'est géré que par le super-admin.
        /// </summary>
        public static string? Check(AccessProfile actor, AccountTarget target, AccountAction action)
        {
            var required = RequiredPermission(action);
            if (required == null ? !actor.IsSuperAdmin : !actor.Has(required))
                return required == null
                    ? "Seul le super-admin peut changer le rôle d’un compte."
                    : "Vous n’avez pas le droit de faire cette action.";

            var self = string.Equals(actor.UserId, target.UserId, StringComparison.Ordinal);

            if (target.IsSuperAdmin)
            {
                if (!self) return "Le compte super-admin ne peut être modifié que par son titulaire.";
                return action switch
                {
                    AccountAction.Role => "Le rôle du super-admin est fixé par la configuration.",
                    AccountAction.Ban => "Le compte super-admin ne peut pas être banni.",
                    AccountAction.Delete => "Le compte super-admin ne peut pas être supprimé.",
                    _ => null,
                };
            }

            if (self && action is AccountAction.Ban or AccountAction.Delete or AccountAction.Role)
                return action switch
                {
                    AccountAction.Ban => "Vous ne pouvez pas bannir votre propre compte.",
                    AccountAction.Delete => "Vous ne pouvez pas supprimer votre propre compte.",
                    _ => "Vous ne pouvez pas changer votre propre rôle.",
                };

            if (target.IsTeam && !self && !actor.IsSuperAdmin)
                return "Seul le super-admin peut agir sur le compte d’un membre de l’équipe.";

            return null;
        }

        /// <summary>Vérifie l'attribution d'un rôle (en plus de <see cref="Check"/> avec <see cref="AccountAction.Role"/>).</summary>
        public static string? CheckRoleAssignment(AccessProfile actor, AccountTarget target, string? newRoleSystemKey)
        {
            var denied = Check(actor, target, AccountAction.Role);
            if (denied != null) return denied;
            if (!SystemRoles.IsAssignable(newRoleSystemKey)) return "Le rôle Super-admin ne peut pas être attribué.";
            return null;
        }

        /// <summary>Rôle choisi à la création d'un compte : seul le super-admin crée un membre de l'équipe.</summary>
        public static string? CheckCreate(AccessProfile actor, string? newRoleSystemKey, bool newRoleOpensAdmin)
        {
            if (!actor.Has(AdminPermissions.Utilisateurs)) return "Vous n’avez pas le droit d’ajouter un compte.";
            if (!SystemRoles.IsAssignable(newRoleSystemKey)) return "Le rôle Super-admin ne peut pas être attribué.";
            if (newRoleOpensAdmin && !actor.IsSuperAdmin) return "Seul le super-admin peut ajouter un membre de l’équipe.";
            return null;
        }
    }

    /// <summary>Bannissement par adresse e-mail : survit à la suppression du compte, durée facultative, historique conservé.</summary>
    public static class BanRules
    {
        public const string Code = "BANNI";

        /// <summary>Message neutre montré à la personne bannie (connexion, inscription, site).</summary>
        public const string Message = "Ce compte n’est plus accessible. Si vous pensez qu’il s’agit d’une erreur, contactez-nous.";

        public const int ReasonMaxLength = 500;

        /// <summary>Durée maximale d'un bannissement temporaire (au-delà : choisir « définitif »).</summary>
        public static readonly TimeSpan MaxDuration = TimeSpan.FromDays(3650);

        /// <summary>Un bannissement est actif s'il n'a pas été levé et n'est pas arrivé à échéance.</summary>
        public static bool IsActive(DateTime? liftedAt, DateTime? expiresAt, DateTime now) =>
            liftedAt == null && (expiresAt == null || expiresAt.Value > now);

        /// <summary>Vérifie la date de fin choisie (null : définitif). Retourne l'erreur ou null.</summary>
        public static string? ValidateUntil(DateTime? until, DateTime now)
        {
            if (until == null) return null;
            if (until.Value <= now.AddMinutes(1)) return "La date de fin doit être dans le futur.";
            if (until.Value > now + MaxDuration) return "Durée trop longue : choisissez plutôt un bannissement définitif.";
            return null;
        }

        /// <summary>Vérifie le motif (obligatoire : il sert de trace).</summary>
        public static string? ValidateReason(string? reason)
        {
            var trimmed = reason?.Trim() ?? string.Empty;
            if (trimmed.Length < 3) return "Indiquez le motif du bannissement.";
            if (trimmed.Length > ReasonMaxLength) return $"Le motif est trop long ({ReasonMaxLength} caractères au plus).";
            return null;
        }

        /// <summary>Même normalisation qu'ASP.NET Core Identity (NormalizedEmail).</summary>
        public static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Mode du site lu par le serveur d'identité (GET /api/site/mode de l'Api).
    /// <paramref name="Known"/> : false si l'Api n'a jamais pu être lue (aucune valeur connue).
    /// </summary>
    public sealed record SiteModeRead(string? Mode, bool Known)
    {
        public static readonly SiteModeRead Unknown = new(null, false);
    }

    /// <summary>
    /// Site en maintenance : seule l'équipe (compte qui ouvre l'admin) peut se connecter, s'inscrire n'est pas possible,
    /// les sessions des autres sont coupées (renouvellement refusé, Api : 403 MAINTENANCE).
    /// Panne de lecture du mode : l'équipe n'est JAMAIS bloquée ; pour les autres, la dernière valeur connue fait foi,
    /// et si aucune n'a jamais été lue, la connexion est refusée (choix le plus sûr : l'Api hors service, le site ne
    /// fonctionne pas de toute façon pour un client).
    /// </summary>
    public static class MaintenanceRules
    {
        public const string Code = "MAINTENANCE";
        public const string MaintenanceMode = "maintenance";
        public const string Message = "Le site est en maintenance : la connexion est réservée à l’équipe Mimiarte pour le moment.";
        public const string RegisterMessage = "Le site est en maintenance : les inscriptions sont fermées pour le moment. Revenez bientôt.";

        public static bool IsMaintenance(SiteModeRead read) => read.Known && read.Mode == MaintenanceMode;

        /// <summary>La connexion (ou le renouvellement de session) est-elle refusée ?</summary>
        public static bool BlocksSignIn(SiteModeRead read, bool isTeam) => !isTeam && (!read.Known || read.Mode == MaintenanceMode);

        /// <summary>L'inscription est-elle refusée ? (mêmes règles : personne ne s'inscrit en maintenance ni à l'aveugle)</summary>
        public static bool BlocksRegistration(SiteModeRead read) => !read.Known || read.Mode == MaintenanceMode;
    }

    /// <summary>Actions inscrites au journal d'audit des comptes.</summary>
    public static class AuditActions
    {
        public const string Created = "compte_cree";
        public const string Updated = "compte_modifie";
        public const string PasswordChanged = "mot_de_passe_change";
        public const string RoleChanged = "role_change";
        public const string Banned = "banni";
        public const string Unbanned = "ban_leve";
        public const string Unlocked = "compte_deverrouille";
        public const string Deleted = "compte_supprime";
        public const string RoleCreated = "role_cree";
        public const string RoleUpdated = "role_modifie";
        public const string RoleDeleted = "role_supprime";
        /// <summary>Fiche client modifiée par l'équipe (contact, adresses, consentement) — écrit par l'API Mimiarte.</summary>
        public const string CustomerUpdated = "fiche_client_modifiee";
    }
}
