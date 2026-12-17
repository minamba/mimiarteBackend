using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>Réglages du moteur (section « Emails:Automations »). Aucun secret.</summary>
    public class EmailAutomationOptions
    {
        public const string Section = "Emails:Automations";

        /// <summary>Coupe-circuit : faux, aucun courriel automatique ne part (les e-mails de commande, eux, partent toujours).</summary>
        public bool Enabled { get; set; } = true;
        /// <summary>Un passage toutes les N minutes (School IA : 5).</summary>
        public int IntervalMinutes { get; set; } = 5;
        /// <summary>Laisse finir le démarrage (migrations, création des courriels par défaut) avant le premier passage.</summary>
        public int StartupDelaySeconds { get; set; } = 60;
        /// <summary>
        /// Plafond par courriel et par passage (School IA : 100). Une première activation qui trouverait des centaines de
        /// clients n'épuise pas d'un coup le quota du serveur d'envoi : la suite part au passage suivant.
        /// </summary>
        public int MaxPerPass { get; set; } = 100;
    }

    /// <summary>Les destinataires d'un envoi programmé : la même liste que la diffusion de masse (consentement, confirmation, bannis).</summary>
    public interface IScheduledAudience
    {
        Task<IReadOnlyList<EmailCandidate>> RecipientsAsync(bool commercial, IReadOnlyList<string> segments, CancellationToken ct = default);
    }

    public class ScheduledAudience : IScheduledAudience
    {
        private readonly EmailAudienceService _audience;

        public ScheduledAudience(EmailAudienceService audience) => _audience = audience;

        public Task<IReadOnlyList<EmailCandidate>> RecipientsAsync(bool commercial, IReadOnlyList<string> segments, CancellationToken ct = default) =>
            _audience.RecipientsAsync(commercial, segments, null, ct);
    }

    /// <summary>
    /// LES VARIABLES D'UN COURRIEL AUTOMATIQUE, remplies pour chaque destinataire. Toutes les clés du déclencheur existent
    /// toujours (vides au besoin) : jamais de « {{lien_oeuvre}} » brut chez le client.
    /// </summary>
    public static class EmailAutomationVariables
    {
        private static readonly Regex FirstNameWithSpace = new(@"(?:[ \t ]|&nbsp;)*\{\{\s*prenom\s*\}\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static Dictionary<string, EmailVariable> For(EmailAutomationCandidate c, string site, string? contactEmail)
        {
            site = site.TrimEnd('/');
            var v = new Dictionary<string, EmailVariable>
            {
                ["lien_galerie"] = new("la galerie Mimiarte", site),
                ["lien_compte"] = new("mon compte", $"{site}/account"),
                ["adresse_contact"] = string.IsNullOrWhiteSpace(contactEmail) ? new("notre service client") : new(contactEmail.Trim(), $"mailto:{contactEmail.Trim()}"),
                ["numero_commande"] = new(c.OrderNumber ?? string.Empty),
                ["oeuvre"] = new(c.ArtworkTitle ?? "votre œuvre"),
                ["lien_oeuvre"] = string.IsNullOrWhiteSpace(c.ArtworkSlug) ? new(string.Empty) : new(c.ArtworkTitle ?? "voir l’œuvre", $"{site}/artworks/{Uri.EscapeDataString(c.ArtworkSlug)}"),
                ["montant_total"] = new(c.TotalCents is long total ? OrderEmails.Money(total, c.Currency ?? "EUR") : string.Empty),
                ["lien_suivi"] = string.IsNullOrWhiteSpace(c.TrackingToken) ? new(string.Empty) : new("suivre ma commande", $"{site}/suivi/{c.TrackingToken}"),
                // Page « Donner votre avis » de la commande : lien signé, sans connexion (Mimiarte.Domain.Reviews.ReviewLinks).
                ["lien_avis"] = string.IsNullOrWhiteSpace(c.TrackingToken) || string.IsNullOrWhiteSpace(c.OrderNumber)
                    ? new(string.Empty)
                    : new("donner mon avis", $"{site}/avis/{Uri.EscapeDataString(Mimiarte.Domain.Reviews.ReviewLinks.Token(c.OrderNumber, c.TrackingToken))}"),
                ["transporteur"] = new(c.Carrier ?? "Livraison suivie"),
                ["numero_suivi"] = new(c.TrackingNumber ?? string.Empty),
                ["lien_colis"] = EmailLayout.IsSafeUrl(c.TrackingUrl) ? new("suivre mon colis", c.TrackingUrl) : new(string.Empty),
            };
            return v;
        }

        /// <summary>
        /// SANS PRÉNOM (School IA, SansPrenomVide) : « Bonjour {{prenom}}, » donnerait « Bonjour , ». La variable est retirée
        /// AVEC l'espace qui la précède → « Bonjour, ».
        /// </summary>
        public static string WithoutFirstName(string? text) => FirstNameWithSpace.Replace(text ?? string.Empty, string.Empty);

        /// <summary>Un destinataire d'exemple pour l'aperçu et le test : vos prénom et nom, une commande fictive.</summary>
        public static EmailAutomationCandidate Sample(string? firstName, string? lastName, string email) => new(
            "exemple", null, email, firstName ?? "Camille", lastName ?? "Martin", true, true, true, DateTime.UtcNow,
            0, "MA-2026-0042", "exemple", "Lumière d’automne", "lumiere-d-automne", 18900, "EUR",
            "Colissimo", "6A12345678901", "https://www.laposte.fr/outils/suivre-vos-envois");
    }

    /// <summary>
    /// LE MOTEUR DES COURRIELS AUTOMATIQUES (School IA, EnvoisAutomatiquesService + EnvoisAutomatiquesWorker, en un seul
    /// moteur pour tous les déclencheurs).
    ///
    /// SUR ÉVÉNEMENT : à chaque passage, les envois DUS (événement + délai, à l'heure choisie, horloge de Paris) entre la
    /// date d'activation et maintenant — au plus 3 jours de rattrapage après un arrêt du serveur. Chaque destinataire est
    /// RELU juste avant l'envoi (commande payée entre-temps, annulée…), puis RÉSERVÉ au journal : l'index unique refuse un
    /// second envoi, même après un redémarrage.
    ///
    /// PROGRAMMÉ : School IA à l'identique — l'occurrence la plus récente est prise par une écriture conditionnelle AVANT
    /// l'envoi ; plus de 6 h de retard, elle est notée « manquée » et n'est pas rattrapée.
    ///
    /// COMMERCIAL : seulement les clients inscrits aux offres, adresse confirmée, lien de désinscription et List-Unsubscribe ;
    /// au plus UNE offre par adresse et par 24 h (le client passe son tour, School IA PlafondMarketing).
    /// SERVICE : à tous, sans lien de désinscription ; refusé s'il contient {{lien_desinscription}}.
    /// TOUT PASSE PAR IMailer : adresses bannies jamais servies, boîte de test en développement, Historique des e-mails.
    /// </summary>
    public class EmailAutomationEngine
    {
        public const string OrderFooter = "Vous recevez ce message au sujet de votre commande sur mimiarte.com.";

        private readonly IEmailAutomationRepository _repo;
        private readonly IEmailRepository _emails;
        private readonly IEmailComposer _composer;
        private readonly IMailer _mailer;
        private readonly IMailTransport _transport;
        private readonly UnsubscribeLinks _links;
        private readonly IScheduledAudience _audience;
        private readonly SiteUrls _urls;
        private readonly EmailOptions _options;
        private readonly EmailAutomationOptions _automation;
        private readonly ILogger<EmailAutomationEngine> _logger;

        public EmailAutomationEngine(IEmailAutomationRepository repo, IEmailRepository emails, IEmailComposer composer, IMailer mailer,
            IMailTransport transport, UnsubscribeLinks links, IScheduledAudience audience, SiteUrls urls,
            IOptions<EmailOptions> options, IOptions<EmailAutomationOptions> automation, ILogger<EmailAutomationEngine> logger)
        {
            _repo = repo;
            _emails = emails;
            _composer = composer;
            _mailer = mailer;
            _transport = transport;
            _links = links;
            _audience = audience;
            _urls = urls;
            _options = options.Value;
            _automation = automation.Value;
            _logger = logger;
        }

        /// <summary>Un passage : chaque courriel allumé. Rend une ligne par courriel qui a fait quelque chose.</summary>
        public async Task<IReadOnlyList<string>> RunAsync(DateTime nowUtc, CancellationToken ct = default)
        {
            var notes = new List<string>();
            // SERVEUR D'ENVOI MAL RÉGLÉ : rien n'est réservé, tout repartira au passage suivant une fois corrigé.
            if (_transport.ConfigurationProblem is { } problem)
            {
                _logger.LogWarning("Courriels automatiques en pause : {Problem}", problem);
                return notes;
            }

            foreach (var t in await _repo.GetActiveAsync(ct))
            {
                if (t.Automation is not { } s) continue;
                string? result;
                var sent = false;
                try
                {
                    (result, sent) = s.Trigger == EmailTriggers.Scheduled
                        ? await RunScheduledAsync(t, s, nowUtc, ct)
                        : await RunEventAsync(t, s, nowUtc, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Courriel automatique {Id} « {Name} » : échec du passage.", t.Id, t.Name);
                    result = "Échec du passage : voir le journal du serveur.";
                }

                // Un même message d'erreur n'est pas réécrit toutes les 5 minutes.
                if (result == null || (!sent && result == s.LastResult)) continue;
                await _repo.NoteRunAsync(t.Id, nowUtc, result, sent, ct);
                notes.Add($"{t.Name} : {result}");
                _logger.LogInformation("Courriel automatique « {Name} » : {Result}.", t.Name, result);
            }
            return notes;
        }

        /// <summary>Pourquoi ce courriel ne peut pas partir tel qu'il est écrit, ou null.</summary>
        public string? ContentProblem(EmailTemplate t, EmailAutomationSettings s)
        {
            // Le contenu qui part : le HTML complet si sa case est cochée, sinon le texte.
            if (string.IsNullOrWhiteSpace(t.Subject) || string.IsNullOrWhiteSpace(t.EffectiveBody)) return "Objet ou message vide : rien n’est parti.";
            if (s.Purpose != EmailPurposes.Commercial && EmailMarkupRules.ContainsUnsubscribe(t.Subject, t.EffectiveTitle, t.EffectiveBody))
                return "Courriel de service contenant {{lien_desinscription}} : rien n’est parti.";
            if (EmailFullHtmlRules.SendProblem(t.IsFullHtml, t.FullHtml, s.Purpose == EmailPurposes.Commercial) is { } htmlProblem)
                return $"{htmlProblem} Rien n’est parti.";
            if (s.Purpose == EmailPurposes.Commercial && !_links.Available)
                return "Clé de désinscription absente (Emails:UnsubscribeKey) : aucun courriel commercial ne part.";
            return null;
        }

        // ---------- Sur événement ----------

        private async Task<(string? Result, bool Sent)> RunEventAsync(EmailTemplate t, EmailAutomationSettings s, DateTime now, CancellationToken ct)
        {
            var trigger = EmailTriggers.Find(s.Trigger);
            if (trigger == null || trigger.Code == EmailTriggers.Scheduled) return ("Déclencheur inconnu : rien n’est parti.", false);
            if (ContentProblem(t, s) is { } problem) return (problem, false);

            var commercial = s.Purpose == EmailPurposes.Commercial;
            var (dueFrom, _) = EmailAutomationSchedule.DueWindow(now, s.ActivatedAt);
            var (eventFrom, eventTo) = EmailAutomationSchedule.EventWindow(now, s.ActivatedAt, s.DelayValue, s.DelayUnit);
            var candidates = await _repo.GetCandidatesAsync(trigger.Code, eventFrom, eventTo, 2000, null, ct);

            var max = Math.Max(1, _automation.MaxPerPass);
            int sent = 0, failed = 0, blocked = 0, postponed = 0;
            var more = false;
            IReadOnlyList<EmailPiece>? pieces = null;

            foreach (var c in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var due = EmailAutomationSchedule.DueUtc(c.EventAtUtc, s.DelayValue, s.DelayUnit, s.SendHour);
                if (due > now || due < dueFrom) continue;
                if (EmailAutomationRules.Refusal(c, s.Purpose, trigger.OrderBased) != null) continue;
                if (sent + failed >= max) { more = true; break; }

                // UNE OFFRE PAR 24 H : ce client passe son tour, il repartira au passage suivant (dans la fenêtre).
                if (commercial && await _repo.ReceivedCommercialSinceAsync(c.Email, now.AddHours(-24), ct)) { postponed++; continue; }

                // RELU JUSTE AVANT L'ENVOI : la commande a pu être payée, annulée… depuis la lecture de la liste.
                var fresh = (await _repo.GetCandidatesAsync(trigger.Code, eventFrom, eventTo, 1, c.Key, ct)).FirstOrDefault();
                if (fresh == null || EmailAutomationRules.Refusal(fresh, s.Purpose, trigger.OrderBased) != null) continue;

                var reservation = await _repo.ReserveAsync(t.Id, fresh.Key, fresh.CustomerId, fresh.Email, due, ct);
                if (reservation is not long id) continue;   // déjà servi

                pieces ??= await _emails.GetPiecesAsync(t.Id, ct);
                var (outcome, error) = await SendAsync(t, pieces, fresh, commercial, trigger.OrderBased, ct);
                await _repo.MarkAsync(id, Status(outcome), error, ct);
                switch (outcome)
                {
                    case MailOutcome.Sent: sent++; break;
                    case MailOutcome.Blocked: blocked++; break;
                    default: failed++; break;
                }
                if (_options.DelayBetweenMs > 0 && outcome != MailOutcome.Blocked) await Task.Delay(_options.DelayBetweenMs, ct);
            }

            if (sent + failed + blocked == 0) return (null, false);
            return (Result(sent, failed, blocked, postponed, more), sent > 0);
        }

        // ---------- Programmé ----------

        private async Task<(string? Result, bool Sent)> RunScheduledAsync(EmailTemplate t, EmailAutomationSettings s, DateTime now, CancellationToken ct)
        {
            var occurrence = EmailAutomationSchedule.PreviousOccurrence(now, s);
            if (occurrence is not DateTime occ) return (null, false);
            if (s.LastOccurrence is { } last && last >= occ) return (null, false);
            if (!await _repo.TryTakeOccurrenceAsync(t.Id, occ, ct)) return (null, false);

            if (now - occ > EmailAutomationSchedule.MaxLateness)
            {
                _logger.LogWarning("Courriel automatique « {Name} » : occurrence {Occurrence:u} manquée, non rattrapée.", t.Name, occ);
                return ($"Envoi du {ParisTime.ToLocal(occ):dd/MM à HH:mm} manqué (serveur arrêté) : il n’a pas été rattrapé.", false);
            }
            if (ContentProblem(t, s) is { } problem) return (problem, false);

            var commercial = s.Purpose == EmailPurposes.Commercial;
            var segments = EmailSegments.Clean((s.Segments ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries));
            var recipients = await _audience.RecipientsAsync(commercial, segments, ct);
            if (recipients.Count == 0) return ("Aucun destinataire.", false);
            if (recipients.Count > _options.MaxRecipients)
                return ($"{recipients.Count} destinataires : au-delà du plafond de {_options.MaxRecipients} (Emails:MaxRecipients). Rien n’est parti.", false);

            int sent = 0, failed = 0, blocked = 0, postponed = 0, consecutive = 0;
            var pieces = await _emails.GetPiecesAsync(t.Id, ct);
            foreach (var r in recipients)
            {
                ct.ThrowIfCancellationRequested();
                var c = new EmailAutomationCandidate(EmailAutomationRules.ScheduledKey(occ, r.Email), r.CustomerId, r.Email, r.FirstName, r.LastName,
                    r.CustomerId != null, r.EmailConfirmed, r.OffersEmail, occ);
                if (EmailAutomationRules.Refusal(c, s.Purpose, false) != null) continue;
                if (commercial && await _repo.ReceivedCommercialSinceAsync(c.Email, now.AddHours(-24), ct)) { postponed++; continue; }

                var reservation = await _repo.ReserveAsync(t.Id, c.Key, c.CustomerId, c.Email, occ, ct);
                if (reservation is not long id) continue;
                var (outcome, error) = await SendAsync(t, pieces, c, commercial, false, ct);
                await _repo.MarkAsync(id, Status(outcome), error, ct);
                if (outcome == MailOutcome.Sent) { sent++; consecutive = 0; }
                else if (outcome == MailOutcome.Blocked) blocked++;
                else { failed++; consecutive++; }

                // LE COUPE-CIRCUIT (comme l'envoi groupé) : serveur d'envoi en panne, inutile d'insister.
                if (consecutive >= 5)
                {
                    return (Result(sent, failed, blocked, postponed, false) + " — arrêt après 5 échecs d’affilée (serveur d’envoi indisponible)", sent > 0);
                }
                if (_options.DelayBetweenMs > 0 && outcome != MailOutcome.Blocked) await Task.Delay(_options.DelayBetweenMs, ct);
            }
            return (Result(sent, failed, blocked, postponed, false), sent > 0);
        }

        // ---------- Envoi d'un courriel ----------

        /// <summary>Le courriel tel que CE destinataire le reçoit (aussi pour l'aperçu et le test).</summary>
        public (ComposedEmail Email, IReadOnlyList<MailAttachment> Attachments) Compose(EmailTemplate t, IReadOnlyList<EmailPiece> pieces,
            EmailAutomationCandidate c, bool commercial, bool orderBased, string? unsubscribeUrl)
        {
            var noName = string.IsNullOrWhiteSpace(c.FirstName);
            string Clean(string? text) => noName ? EmailAutomationVariables.WithoutFirstName(text) : text ?? string.Empty;
            var draft = new MessageDraft(Clean(t.Subject), string.IsNullOrWhiteSpace(t.Title) ? null : Clean(t.Title), Clean(t.Body), pieces,
                t.IsFullHtml ? Clean(t.FullHtml) : null);
            var footer = !commercial && orderBased ? EmailLayout.TransactionalFooter(OrderFooter) : null;
            return _composer.ComposeDraft(draft, new MessageContext(commercial, null, c.FirstName?.Trim(), c.LastName?.Trim(), unsubscribeUrl,
                EmailAutomationVariables.For(c, _urls.Site, _options.ContactEmail), footer));
        }

        private async Task<(MailOutcome Outcome, string? Error)> SendAsync(EmailTemplate t, IReadOnlyList<EmailPiece> pieces,
            EmailAutomationCandidate c, bool commercial, bool orderBased, CancellationToken ct)
        {
            string? unsubscribe = null;
            if (commercial)
            {
                // PAS DE LIEN, PAS D'OFFRE.
                unsubscribe = c.CustomerId is int cid ? _links.PageUrl(cid) : null;
                if (unsubscribe == null) return (MailOutcome.Failed, "Lien de désinscription indisponible : offre non envoyée.");
            }
            var (email, attachments) = Compose(t, pieces, c, commercial, orderBased, unsubscribe);
            var mail = new OutgoingEmail(c.Email, EmailAudienceRules.DisplayName(c.FirstName, c.LastName), email)
            {
                ReplyTo = string.IsNullOrWhiteSpace(_options.ReplyTo) ? null : _options.ReplyTo,
                Attachments = attachments,
                Headers = commercial && c.CustomerId is int hid ? _links.Headers(hid) : null,
            };
            var sentBy = $"Automatique · {t.Name}";
            return await _mailer.SendAsync(mail,
                new MailLog(commercial ? EmailKinds.Promotion : EmailKinds.Automatic, c.CustomerId, sentBy.Length > 256 ? sentBy[..256] : sentBy, t.Id), ct);
        }

        private static string Status(MailOutcome outcome) => outcome switch
        {
            MailOutcome.Sent => EmailAutomationSendStatuses.Sent,
            MailOutcome.Blocked => EmailAutomationSendStatuses.Blocked,
            _ => EmailAutomationSendStatuses.Failed,
        };

        public static string Result(int sent, int failed, int blocked, int postponed, bool more)
        {
            var r = $"{sent} envoyé(s), {failed} échec(s)";
            if (blocked > 0) r += $", {blocked} écarté(s) (adresse bannie)";
            if (postponed > 0) r += $", {postponed} reporté(s) (une offre déjà reçue dans les 24 h)";
            if (more) r += " — plafond du passage atteint, la suite au passage suivant";
            return r;
        }
    }

    /// <summary>
    /// LE PLANIFICATEUR (School IA, EnvoisAutomatiquesWorker) : UN PASSAGE TOUTES LES CINQ MINUTES, pas une longue attente
    /// jusqu'à l'heure — attendre d'un seul Task.Delay jusqu'à 10 h perdrait l'envoi à chaque redémarrage. Chaque passage
    /// regarde ce qui est dû et le compare au journal : un envoi en retard se voit au passage suivant (REPRISE APRÈS
    /// REDÉMARRAGE), et rien n'est envoyé deux fois.
    /// </summary>
    public class EmailAutomationWorker : BackgroundService
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly EmailAutomationOptions _options;
        private readonly ILogger<EmailAutomationWorker> _logger;

        public EmailAutomationWorker(IServiceScopeFactory scopes, IOptions<EmailAutomationOptions> options, ILogger<EmailAutomationWorker> logger)
        {
            _scopes = scopes;
            _options = options.Value;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            if (!_options.Enabled)
            {
                _logger.LogWarning("Courriels automatiques désactivés par configuration (Emails:Automations:Enabled = false).");
                return;
            }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(0, _options.StartupDelaySeconds)), ct); }
            catch (OperationCanceledException) { return; }

            var interval = TimeSpan.FromMinutes(Math.Clamp(_options.IntervalMinutes, 1, 60));
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var scope = _scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<EmailAutomationEngine>().RunAsync(DateTime.UtcNow, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Échec d’un passage des courriels automatiques.");
                }
                try { await Task.Delay(interval, ct); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    /// <summary>Crée au démarrage les courriels automatiques par défaut qui manquent (éteints). Jamais bloquant.</summary>
    public static class EmailAutomationSeeder
    {
        public static async Task RunAsync(IServiceProvider services, ILogger logger)
        {
            try
            {
                using var scope = services.CreateScope();
                var repo = scope.ServiceProvider.GetRequiredService<IEmailAutomationRepository>();
                var created = await repo.EnsureDefaultsAsync(EmailAutomationDefaults.All);
                if (created > 0) logger.LogWarning("Courriels automatiques : {Count} modèle(s) par défaut créé(s), ÉTEINTS — à relire avant de les allumer.", created);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Courriels automatiques : les modèles par défaut n’ont pas pu être créés.");
            }
        }
    }
}
