using System;
using System.Text.RegularExpressions;

namespace Mimiarte.Services.Marketing
{
    /// <summary>
    /// Réglages de l'API Conversions de Meta (section « MetaCapi »). Par défaut tout est COUPÉ : sans
    /// <see cref="Enabled"/> = true, sans identifiant de dataset valide ou sans jeton lisible, rien ne part et le site
    /// fonctionne comme avant. Le jeton n'est jamais dans le code ni dans appsettings versionné : il vient du fichier
    /// <see cref="AccessTokenFile"/> (secret du serveur, 600) ou de la variable d'environnement MetaCapi__AccessToken.
    /// </summary>
    public sealed class MetaCapiOptions
    {
        public const string Section = "MetaCapi";

        public bool Enabled { get; set; }
        /// <summary>Dataset (pixel) Meta, ex. celui des pubs MimiArte. Chiffres seuls (10 à 20).</summary>
        public string DatasetId { get; set; } = "";
        /// <summary>Chemin d'un fichier qui contient le jeton seul (relu quand il change).</summary>
        public string? AccessTokenFile { get; set; }
        /// <summary>Jeton passé par variable d'environnement (MetaCapi__AccessToken) : à défaut du fichier.</summary>
        public string? AccessToken { get; set; }
        /// <summary>Code « Événements de test » du Gestionnaire d'événements : vide en production normale.</summary>
        public string? TestEventCode { get; set; }
        /// <summary>
        /// Envoyer aussi, hachés, e-mail, téléphone, nom, adresse et identifiant client avec le Purchase. FAUX par défaut :
        /// la page de confidentialité promet que Meta reçoit les achats « sans nom, e-mail, téléphone ni adresse ».
        /// À passer à true seulement après la décision de Min's et la mise à jour de ce texte dans les 7 langues.
        /// </summary>
        public bool SendCustomerData { get; set; }
        public string GraphVersion { get; set; } = "v27.0";
        public string GraphBaseUrl { get; set; } = "https://graph.facebook.com";
        /// <summary>Hôtes acceptés pour event_source_url.</summary>
        public string[] AllowedHosts { get; set; } = { "mimiarte.com", "www.mimiarte.com" };
        /// <summary>Durée de mémoire du contexte visiteur entre la création du paiement et sa confirmation.</summary>
        public int ContextHours { get; set; } = 48;
        public int QueueCapacity { get; set; } = 1000;
        /// <summary>Appels par minute et par adresse IP acceptés sur POST /api/meta/events.</summary>
        public int BrowserEventsPerMinute { get; set; } = 120;

        private static readonly Regex DatasetPattern = new(@"^\d{10,20}$", RegexOptions.CultureInvariant);
        public bool HasValidDataset => DatasetPattern.IsMatch(DatasetId ?? "");

        private static readonly Regex VersionPattern = new(@"^v\d{1,3}\.\d$", RegexOptions.CultureInvariant);
        public string SafeGraphVersion => VersionPattern.IsMatch(GraphVersion ?? "") ? GraphVersion! : "v27.0";

        public Uri EventsUri => new($"{GraphBaseUrl.TrimEnd('/')}/{SafeGraphVersion}/{DatasetId}/events");
    }
}
