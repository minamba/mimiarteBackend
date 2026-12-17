using Microsoft.Extensions.Options;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Emails
{
    public sealed record AudienceGroup(string Code, string Label, int Count);

    /// <summary>
    /// Qui reçoit : LA MÊME LISTE pour le décompte affiché sur le bouton d'envoi et pour l'envoi lui-même (School IA).
    /// Les règles (consentement, confirmation, doublons, bannis, exclus) sont dans <see cref="EmailAudienceRules"/>.
    /// </summary>
    public class EmailAudienceService
    {
        private readonly IEmailAudienceRepository _audience;
        private readonly EmailTeamReader _team;
        private readonly IEmailRecipientFilter _filter;

        public EmailAudienceService(IEmailAudienceRepository audience, EmailTeamReader team, IEmailRecipientFilter filter)
        {
            _audience = audience;
            _team = team;
            _filter = filter;
        }

        public async Task<IReadOnlyList<EmailCandidate>> RecipientsAsync(
            bool promotion, IReadOnlyList<string> segments, IReadOnlySet<string>? excluded, CancellationToken ct = default)
        {
            var candidates = await CandidatesAsync(segments, ct);
            var banned = await BannedAsync(candidates, ct);
            return EmailAudienceRules.Select(candidates, promotion, excluded, c => banned.Contains(c.Email.Trim()));
        }

        public async Task<IReadOnlyList<AudienceGroup>> GroupsAsync(bool promotion, CancellationToken ct = default)
        {
            var list = new List<AudienceGroup>();
            foreach (var (code, label) in EmailSegments.All)
            {
                var r = await RecipientsAsync(promotion, new[] { code }, null, ct);
                list.Add(new AudienceGroup(code, label, r.Count));
            }
            return list;
        }

        private async Task<List<EmailCandidate>> CandidatesAsync(IReadOnlyList<string> segments, CancellationToken ct)
        {
            var now = DateTime.UtcNow;
            var list = new List<EmailCandidate>();
            if (segments.Count == 0)
            {
                list.AddRange(await _audience.GetCustomersAsync(null, now, ct));
                return list;
            }
            foreach (var s in segments.Where(s => s != EmailSegments.Team))
                list.AddRange(await _audience.GetCustomersAsync(s, now, ct));
            if (segments.Contains(EmailSegments.Team))
                list.AddRange(await TeamCandidatesAsync(ct));
            return list;
        }

        /// <summary>L'équipe : le consentement aux offres est celui de sa fiche client (aucune fiche = pas d'offre).</summary>
        private async Task<IEnumerable<EmailCandidate>> TeamCandidatesAsync(CancellationToken ct)
        {
            var team = (await _team.GetTeamAsync(ct)).Where(m => !string.IsNullOrWhiteSpace(m.Email)).ToList();
            var fiches = (await _audience.FindByEmailsAsync(team.Select(m => m.Email!).ToList(), ct))
                .GroupBy(c => c.Email.Trim().ToLowerInvariant())
                .ToDictionary(g => g.Key, g => g.First());
            return team.Select(m =>
            {
                fiches.TryGetValue(m.Email!.Trim().ToLowerInvariant(), out var fiche);
                return new EmailCandidate(fiche?.CustomerId, m.UserId, m.Email!, m.FirstName ?? fiche?.FirstName, m.LastName ?? fiche?.LastName,
                    m.EmailConfirmed || (fiche?.EmailConfirmed ?? false), fiche?.OffersEmail ?? false, true);
            });
        }

        private async Task<HashSet<string>> BannedAsync(IEnumerable<EmailCandidate> candidates, CancellationToken ct)
        {
            var banned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in candidates)
                if (await _filter.IsBlockedAsync(c.Email, c.UserId, ct)) banned.Add(c.Email.Trim());
            return banned;
        }
    }

    /// <summary>L'avancement de l'envoi groupé, lu par l'écran toutes les 2 secondes.</summary>
    public sealed class EmailCampaignState
    {
        public bool Running { get; set; }
        public string? Subject { get; set; }
        public bool Promotion { get; set; }
        public int Total { get; set; }
        public int Processed { get; set; }
        public int Sent { get; set; }
        public int Failed { get; set; }
        /// <summary>Écartés au dernier moment (adresse bannie entre le décompte et l'envoi).</summary>
        public int Skipped { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public string? Error { get; set; }
        public string? StartedBy { get; set; }

        public EmailCampaignState Copy() => (EmailCampaignState)MemberwiseClone();
    }

    public sealed record CampaignRequest(
        int TemplateId, bool Promotion, IReadOnlyList<string> Segments, IReadOnlySet<string> Excluded,
        string? SignerUserId, bool Sign, string? SentBy);

    /// <summary>
    /// L'ENVOI GROUPÉ, EN ARRIÈRE-PLAN (School IA, DiffusionService.Lancer) : la requête rend la main tout de suite,
    /// l'écran suit l'avancement. UN SEUL ENVOI À LA FOIS : le verrou est ici, pas dans le contrôleur (double clic, deux
    /// onglets, rechargement : trois façons d'arriver deux fois, une seule réponse). Une connexion SMTP pour toute la liste,
    /// une pause entre deux e-mails, une adresse morte ne prive pas les suivantes, et le COUPE-CIRCUIT arrête tout après
    /// 5 échecs d'affilée (serveur d'envoi en panne : inutile d'insister sur 3 000 clients).
    /// </summary>
    public class EmailCampaignRunner
    {
        private const int MaxConsecutiveFailures = 5;

        private readonly IServiceScopeFactory _scopes;
        private readonly EmailOptions _options;
        private readonly ILogger<EmailCampaignRunner> _logger;
        private readonly object _lock = new();
        private readonly EmailCampaignState _state = new();

        public EmailCampaignRunner(IServiceScopeFactory scopes, IOptions<EmailOptions> options, ILogger<EmailCampaignRunner> logger)
        {
            _scopes = scopes;
            _options = options.Value;
            _logger = logger;
        }

        public EmailCampaignState State { get { lock (_lock) return _state.Copy(); } }

        public bool TryStart(CampaignRequest request, string subject)
        {
            lock (_lock)
            {
                if (_state.Running) return false;
                _state.Running = true;
                _state.Subject = subject;
                _state.Promotion = request.Promotion;
                _state.Total = _state.Processed = _state.Sent = _state.Failed = _state.Skipped = 0;
                _state.StartedAt = DateTime.UtcNow;
                _state.FinishedAt = null;
                _state.Error = null;
                _state.StartedBy = request.SentBy;
            }
            _ = Task.Run(() => RunAsync(request));
            return true;
        }

        private void Update(Action<EmailCampaignState> change) { lock (_lock) change(_state); }

        private async Task RunAsync(CampaignRequest r)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var sp = scope.ServiceProvider;
                var repo = sp.GetRequiredService<IEmailRepository>();
                var audience = sp.GetRequiredService<EmailAudienceService>();
                var composer = sp.GetRequiredService<IEmailComposer>();
                var transport = sp.GetRequiredService<IMailTransport>();
                var filter = sp.GetRequiredService<IEmailRecipientFilter>();
                var links = sp.GetRequiredService<UnsubscribeLinks>();

                var template = await repo.GetTemplateAsync(r.TemplateId);
                if (template == null) { Update(s => s.Error = "Modèle introuvable."); return; }
                // RELU AU DÉPART (le modèle a pu changer depuis le clic) : mêmes règles que l'écran, HTML complet compris.
                if (Mimiarte.Api.Controllers.AdminEmailsController.ContentProblem(template, r.Promotion) is { } contentProblem)
                {
                    Update(s => s.Error = contentProblem);
                    return;
                }

                // PAS DE LIEN, PAS D'OFFRE : la configuration manquante se voit ici, pas dans les plaintes.
                if (r.Promotion && !links.Available)
                {
                    Update(s => s.Error = "Clé de désinscription absente (Emails:UnsubscribeKey) : l’offre n’est pas partie.");
                    return;
                }
                if (transport.ConfigurationProblem is { } problem) { Update(s => s.Error = problem); return; }

                var recipients = await audience.RecipientsAsync(r.Promotion, r.Segments, r.Excluded);
                Update(s => s.Total = recipients.Count);
                if (recipients.Count == 0) { Update(s => s.Error = "Aucun destinataire."); return; }
                if (recipients.Count > _options.MaxRecipients)
                {
                    Update(s => s.Error = $"{recipients.Count} destinataires : au-delà du plafond de {_options.MaxRecipients} (Emails:MaxRecipients). Rien n’est parti.");
                    return;
                }

                var pieces = await repo.GetPiecesAsync(template.Id);
                var draft = MessageDraft.Of(template, pieces);
                // Envoi groupé depuis no-reply@ : jamais de signature personnelle (AdminEmailsController.NoReplySignature).
                var signature = Mimiarte.Api.Controllers.AdminEmailsController.NoReplySignature;
                var kind = r.Promotion ? EmailKinds.Promotion : EmailKinds.Information;

                await using var session = transport.Open();
                var consecutive = 0;
                foreach (var c in recipients)
                {
                    // Banni entre le décompte et l'envoi : écarté, jamais envoyé.
                    if (await filter.IsBlockedAsync(c.Email, c.UserId))
                    {
                        Update(s => { s.Skipped++; s.Processed++; });
                        continue;
                    }

                    var unsubscribe = r.Promotion && c.CustomerId is int id ? links.PageUrl(id) : null;
                    var (email, attachments) = composer.ComposeDraft(draft,
                        new MessageContext(r.Promotion, signature, c.FirstName, c.LastName, unsubscribe));
                    var mail = new OutgoingEmail(c.Email, EmailAudienceRules.DisplayName(c.FirstName, c.LastName), email)
                    {
                        ReplyTo = string.IsNullOrWhiteSpace(_options.ReplyTo) ? null : _options.ReplyTo,
                        Attachments = attachments,
                        Headers = r.Promotion && c.CustomerId is int cid ? links.Headers(cid) : null,
                    };

                    string? error = null;
                    try { await session.SendAsync(mail); }
                    catch (Exception ex)
                    {
                        // UNE ADRESSE MORTE NE PRIVE PAS LES SUIVANTES.
                        error = ex.Message;
                        _logger.LogWarning(ex, "Envoi groupé : échec vers un destinataire.");
                    }
                    await EmailHistory.TryAddAsync(repo, _logger, mail, new MailLog(kind, c.CustomerId, r.SentBy, template.Id), error, CancellationToken.None);

                    consecutive = error == null ? 0 : consecutive + 1;
                    Update(s => { s.Processed++; if (error == null) s.Sent++; else s.Failed++; });

                    if (consecutive >= MaxConsecutiveFailures)
                    {
                        Update(s => s.Error = $"Arrêt après {MaxConsecutiveFailures} échecs d’affilée : le serveur d’envoi ne répond pas ({error}).");
                        break;
                    }
                    if (_options.DelayBetweenMs > 0) await Task.Delay(_options.DelayBetweenMs);
                }

                var st = State;
                await repo.MarkTemplateSentAsync(template.Id, DateTime.UtcNow,
                    $"{(r.Promotion ? "Offre envoyée" : "Envoyé")} à {st.Sent} client{(st.Sent > 1 ? "s" : "")}{(st.Failed > 0 ? $" ({st.Failed} échec{(st.Failed > 1 ? "s" : "")})" : "")}");
                _logger.LogWarning("Envoi groupé « {Subject} » terminé : {Sent} envoyé(s), {Failed} échec(s), {Skipped} écarté(s).",
                    template.Subject, st.Sent, st.Failed, st.Skipped);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Envoi groupé : échec général.");
                Update(s => s.Error = ex.Message);
            }
            finally
            {
                // TOUJOURS RELÂCHÉ : un verrou resté fermé interdirait tout envoi jusqu'au prochain redémarrage.
                Update(s => { s.Running = false; s.FinishedAt = DateTime.UtcNow; });
            }
        }
    }
}
