using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Orders;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Emails
{
    /// <summary>
    /// Les liens de désinscription en un clic (page du site + en-tête List-Unsubscribe pour les messageries).
    /// Clé : Emails:UnsubscribeKey (secrets). En développement sans clé, une clé jetable est tirée au démarrage ;
    /// en production sans clé, <see cref="Available"/> est faux et AUCUNE OFFRE NE PART.
    /// </summary>
    public class UnsubscribeLinks
    {
        private readonly SiteUrls _urls;

        public UnsubscribeLinks(IOptions<EmailOptions> options, IWebHostEnvironment env, SiteUrls urls, ILogger<UnsubscribeLinks> logger)
        {
            _urls = urls;
            var key = options.Value.UnsubscribeKey;
            if (!string.IsNullOrWhiteSpace(key) && key.Length >= 32)
                Tokens = new UnsubscribeTokens(Encoding.UTF8.GetBytes(key));
            else if (env.IsDevelopment())
            {
                Tokens = new UnsubscribeTokens(RandomNumberGenerator.GetBytes(32));
                logger.LogWarning("Emails:UnsubscribeKey absente : clé jetable de développement (les liens ne survivent pas au redémarrage).");
            }
            else
                logger.LogError("Emails:UnsubscribeKey absente (32 caractères ou plus) : AUCUNE OFFRE ne partira (pas de lien de désinscription).");
        }

        public UnsubscribeTokens? Tokens { get; }

        public bool Available => Tokens != null;

        /// <summary>La page « Me désinscrire » du site, propre à ce client.</summary>
        public string? PageUrl(int customerId) =>
            Tokens == null ? null : $"{_urls.Site}/desinscription?jeton={Uri.EscapeDataString(Tokens.Create(customerId))}";

        /// <summary>L'adresse de désinscription en un clic des messageries (RFC 8058), sur l'Api.</summary>
        public string? OneClickUrl(int customerId) =>
            Tokens == null || string.IsNullOrWhiteSpace(_urls.Api) ? null
                : $"{_urls.Api}/api/emails/unsubscribe/one-click?token={Uri.EscapeDataString(Tokens.Create(customerId))}";

        /// <summary>En-têtes List-Unsubscribe d'une offre : Gmail et Apple Mail affichent alors « Se désabonner ».</summary>
        public IReadOnlyDictionary<string, string>? Headers(int customerId)
        {
            var oneClick = OneClickUrl(customerId);
            if (oneClick == null) return null;
            return new Dictionary<string, string>
            {
                ["List-Unsubscribe"] = $"<{oneClick}>",
                ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
            };
        }
    }

    /// <summary>Le message saisi dans l'admin (un modèle).</summary>
    /// <param name="FullHtml">Mode « HTML complet » (School IA) : non nul, c'est CE HTML qui part, tel quel, sans le
    /// gabarit du site — titre, texte et signature ne sont pas utilisés.</param>
    public sealed record MessageDraft(string Subject, string? Title, string Body, IReadOnlyList<EmailPiece> Pieces, string? FullHtml = null)
    {
        /// <summary>Le brouillon d'un modèle, dans le mode choisi par sa case « HTML complet ».</summary>
        public static MessageDraft Of(EmailTemplate t, IReadOnlyList<EmailPiece> pieces) =>
            new(t.Subject, t.Title, t.Body, pieces, t.IsFullHtml ? t.FullHtml ?? string.Empty : null);
    }

    /// <summary>Pour qui on compose : offre ou information, signature, destinataire (variables, lien de désinscription).</summary>
    /// <remarks>
    /// Courriels automatiques : <paramref name="Extra"/> ajoute les variables du déclencheur ({{numero_commande}}…),
    /// <paramref name="FooterHtml"/> remplace le pied d'information (e-mail lié à une commande), <paramref name="AfterBodyHtml"/>
    /// est placé sous le texte (récapitulatif d'une commande, déjà sûr).
    /// </remarks>
    public sealed record MessageContext(bool Promotion, string? SignatureHtml, string? FirstName, string? LastName, string? UnsubscribeUrl,
        IReadOnlyDictionary<string, EmailVariable>? Extra = null, string? FooterHtml = null, string? AfterBodyHtml = null);

    /// <summary>
    /// LA MISE EN PAGE COMMUNE (gabarit + signature), pour TOUS les modules de l'Api.
    /// Module Commandes : <c>Compose(sujet, titre, corpsHtml, TeamSignOff(), TransactionalFooter(...))</c>, puis
    /// <see cref="IMailer.SendAsync"/> (filtre des bannis, boîte de test en développement, historique).
    /// </summary>
    public interface IEmailComposer
    {
        /// <summary>Un e-mail dans le gabarit Mimiarte. <paramref name="bodyHtml"/> : HTML sûr (EmailLayout.Paragraph, EmailMarkup…).</summary>
        ComposedEmail Compose(string subject, string? heading, string bodyHtml, string? signatureHtml = null, string? footerHtml = null, string? preheader = null);

        /// <summary>
        /// « Belle journée, L'équipe Mimiarte » : repli de la Messagerie quand aucun modèle n'existe. JAMAIS sur un envoi
        /// de no-reply@ (diffusions, compte, commandes) : ceux-là partent sans signature.
        /// </summary>
        string TeamSignOff();

        /// <summary>
        /// La signature personnelle d'un compte de l'équipe (son modèle, son nom, sa fonction et son adresse affichées).
        /// <paramref name="mailboxAddress"/> : l'adresse de sa boîte quand il répond depuis « Ma boîte ».
        /// </summary>
        Task<string> SignatureForUserAsync(string userId, CancellationToken ct = default, string? mailboxAddress = null);

        /// <summary>La signature de la boîte Support : le modèle attribué à la boîte (ou par défaut), au nom du Support.</summary>
        Task<string> SignatureForSupportAsync(string supportName, string supportAddress, string defaultTitle, CancellationToken ct = default);

        /// <summary>Le message saisi dans l'admin, composé pour un destinataire, avec ses documents joints.</summary>
        (ComposedEmail Email, IReadOnlyList<MailAttachment> Attachments) ComposeDraft(MessageDraft draft, MessageContext context);

        /// <summary>Le HTML d'aperçu (images en base64, lisibles dans un navigateur).</summary>
        string PreviewHtml(ComposedEmail email);
    }

    public class EmailComposer : IEmailComposer
    {
        private readonly EmailOptions _options;
        private readonly SiteUrls _urls;
        private readonly IEmailRepository _repo;
        private readonly EmailTeamReader _team;

        public EmailComposer(IOptions<EmailOptions> options, SiteUrls urls, IEmailRepository repo, EmailTeamReader team)
        {
            _options = options.Value;
            _urls = urls;
            _repo = repo;
            _team = team;
        }

        public ComposedEmail Compose(string subject, string? heading, string bodyHtml, string? signatureHtml = null, string? footerHtml = null, string? preheader = null)
        {
            var html = EmailLayout.Render(new EmailLayoutContent
            {
                Subject = subject,
                Heading = heading,
                BodyHtml = bodyHtml,
                SignatureHtml = signatureHtml,
                FooterHtml = footerHtml ?? EmailLayout.InformationFooter(_options.ContactEmail),
                Preheader = preheader,
                SiteUrl = _urls.Site,
            });
            return new ComposedEmail(subject, html, EmailLayout.ToPlainText(html), EmailLayout.UsedAssets(html));
        }

        public string TeamSignOff() => EmailLayout.TeamSignOff();

        public async Task<string> SignatureForUserAsync(string userId, CancellationToken ct = default, string? mailboxAddress = null)
        {
            var model = await _repo.GetSignatureForUserAsync(userId, ct);
            var member = await _team.GetAsync(userId, ct);
            if (model == null || member == null) return EmailLayout.TeamSignOff();
            var display = await _repo.GetSignatureDisplayAsync(userId, ct);
            return EmailSignatureRenderer.Render(model, EmailTeamReader.Identity(member, display?.Title, display?.Email, mailboxAddress), _urls.Site);
        }

        public async Task<string> SignatureForSupportAsync(string supportName, string supportAddress, string defaultTitle, CancellationToken ct = default)
        {
            var model = await _repo.GetSignatureForUserAsync(MailboxKinds.SupportSignatureKey, ct);
            if (model == null) return EmailLayout.TeamSignOff();
            var display = await _repo.GetSignatureDisplayAsync(MailboxKinds.SupportSignatureKey, ct);
            return EmailSignatureRenderer.Render(model, SupportIdentity(supportName, supportAddress, defaultTitle, display?.Title, display?.Email), _urls.Site);
        }

        /// <summary>
        /// Qui signe pour la boîte Support : le nom du Support (« Support Mimiarte »), la fonction saisie (repli :
        /// « Service client »), l'adresse saisie (repli : celle du Support).
        /// </summary>
        public static EmailSignerIdentity SupportIdentity(string supportName, string supportAddress, string defaultTitle, string? customTitle, string? customEmail) =>
            new(supportName, null, MailboxRules.ResolveTitle(customTitle, defaultTitle), MailboxRules.ResolveEmail(customEmail, supportAddress));

        public (ComposedEmail Email, IReadOnlyList<MailAttachment> Attachments) ComposeDraft(MessageDraft draft, MessageContext ctx)
        {
            var variables = new Dictionary<string, EmailVariable>
            {
                [EmailMarkup.FirstNameVariable] = new(ctx.FirstName?.Trim() ?? string.Empty),
                [EmailMarkup.LastNameVariable] = new(ctx.LastName?.Trim() ?? string.Empty),
                // Une information ne porte pas de lien de désinscription : la variable disparaît proprement.
                [EmailMarkup.UnsubscribeVariable] = ctx.Promotion && ctx.UnsubscribeUrl != null
                    ? new("me désinscrire", ctx.UnsubscribeUrl)
                    : new(string.Empty),
            };
            if (ctx.Extra != null)
                foreach (var (key, value) in ctx.Extra)
                    if (key != EmailMarkup.UnsubscribeVariable) variables[key] = value;

            var images = draft.Pieces.Where(p => p.Kind == EmailPieceKinds.Image).OrderBy(p => p.Position).ToList();
            var documents = draft.Pieces.Where(p => p.Kind == EmailPieceKinds.Document).OrderBy(p => p.Position).ToList();

            if (draft.FullHtml != null) return ComposeFullHtml(draft, ctx, variables, images, documents);

            var subject = EmailMarkup.ReplaceVariables(draft.Subject, variables).Trim();
            var heading = EmailMarkup.ReplaceVariables(string.IsNullOrWhiteSpace(draft.Title) ? draft.Subject : draft.Title, variables).Trim();
            var bodyHtml = EmailMarkup.ToHtml(draft.Body, images.Count, variables) + (ctx.AfterBodyHtml ?? string.Empty);
            var footer = ctx.Promotion
                ? EmailLayout.CommercialFooter(ctx.UnsubscribeUrl, _options.LegalMention, _options.ContactEmail)
                : ctx.FooterHtml ?? EmailLayout.InformationFooter(_options.ContactEmail);

            var html = EmailLayout.Render(new EmailLayoutContent
            {
                Subject = subject,
                Heading = heading,
                BodyHtml = bodyHtml,
                SignatureHtml = ctx.SignatureHtml,
                AttachmentsHtml = EmailLayout.AttachmentsBlock(documents.Select(d => d.FileName).ToList()),
                FooterHtml = footer,
                Preheader = Preheader(EmailMarkup.ToPlainText(draft.Body, variables)),
                SiteUrl = _urls.Site,
            });

            // La version texte : écrite depuis le texte saisi (plus propre qu'un HTML aplati), signature et pied compris.
            var text = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(heading)) text.Append(heading).Append("\n\n");
            text.Append(EmailMarkup.ToPlainText(draft.Body, variables));
            if (!string.IsNullOrEmpty(ctx.AfterBodyHtml)) text.Append("\n\n").Append(EmailLayout.ToPlainText(ctx.AfterBodyHtml).Trim());
            if (!string.IsNullOrEmpty(ctx.SignatureHtml)) text.Append("\n\n").Append(EmailLayout.ToPlainText(ctx.SignatureHtml));
            if (documents.Count > 0) text.Append("\n\nDocuments joints : ").Append(string.Join(", ", documents.Select(d => d.FileName)));
            text.Append("\n\n—\nMimiarte — ").Append(_urls.Site).Append("\n").Append(EmailLayout.ToPlainText(footer));

            var inline = EmailLayout.UsedAssets(html).ToList();
            for (var i = 0; i < images.Count; i++)
            {
                var id = EmailMarkup.ImageContentId(i + 1);
                if (html.Contains($"cid:{id}\"", StringComparison.Ordinal))
                    inline.Add(new EmailInlineImage(id, images[i].FileName, images[i].ContentType, images[i].Data));
            }

            var attachments = documents.Select(d => new MailAttachment(d.FileName, d.ContentType, d.Data)).ToList();
            return (new ComposedEmail(subject, html, text.ToString().Trim(), inline), attachments);
        }

        /// <summary>
        /// LE MODE « HTML COMPLET » (School IA, DiffusionService.ComposerHtmlComplet) : le HTML collé part TEL QUEL — pas de
        /// gabarit, pas de titre, PAS DE SIGNATURE (la maquette porte son en-tête et son pied). Il est nettoyé (rien ne peut
        /// s'y exécuter), ses variables sont remplacées avec leurs valeurs échappées, et la version texte est écrite depuis
        /// lui. Une offre sans {{lien_desinscription}} (refusée avant par l'écran et les contrôleurs) reçoit quand même le
        /// pied commercial ; une information reçoit le pied « Vous recevez ce message… » s'il ne le dit pas déjà.
        /// Les logos du site (<c>cid:mimiarte-logo</c>, <c>cid:mimiarte-logo-sombre</c>) et les images du modèle
        /// (<c>cid:image-1</c>…) cités sont joints au message.
        /// </summary>
        private (ComposedEmail Email, IReadOnlyList<MailAttachment> Attachments) ComposeFullHtml(MessageDraft draft, MessageContext ctx,
            IReadOnlyDictionary<string, EmailVariable> variables, IReadOnlyList<EmailPiece> images, IReadOnlyList<EmailPiece> documents)
        {
            var subject = EmailMarkup.ReplaceVariables(draft.Subject, variables).Trim();
            var commercialFooter = EmailLayout.CommercialFooter(ctx.UnsubscribeUrl, _options.LegalMention, _options.ContactEmail);
            var informationFooter = ctx.FooterHtml ?? EmailLayout.InformationFooter(_options.ContactEmail);
            var html = EmailFullHtml.Compose(draft.FullHtml, variables, ctx.Promotion, informationFooter, commercialFooter);

            var text = new StringBuilder(EmailFullHtml.ToPlainText(html));
            if (documents.Count > 0) text.Append("\n\nDocuments joints : ").Append(string.Join(", ", documents.Select(d => d.FileName)));

            var inline = EmailLayout.UsedAssets(html).ToList();
            for (var i = 0; i < images.Count; i++)
            {
                var id = EmailMarkup.ImageContentId(i + 1);
                if (html.Contains($"cid:{id}\"", StringComparison.Ordinal))
                    inline.Add(new EmailInlineImage(id, images[i].FileName, images[i].ContentType, images[i].Data));
            }

            var attachments = documents.Select(d => new MailAttachment(d.FileName, d.ContentType, d.Data)).ToList();
            return (new ComposedEmail(subject, html, text.ToString().Trim(), inline), attachments);
        }

        public string PreviewHtml(ComposedEmail email) =>
            EmailLayout.InlineForPreview(email.Html, email.InlineImages.Where(i => i.ContentId.StartsWith("image-", StringComparison.Ordinal)));

        private static string Preheader(string text)
        {
            var oneLine = string.Join(' ', text.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            return oneLine.Length > 140 ? oneLine[..140].TrimEnd() + "…" : oneLine;
        }
    }

    public sealed record MailLog(string Kind, int? CustomerId, string? SentBy, int? TemplateId = null, bool KeepHtml = true);

    public enum MailOutcome { Sent, Failed, Blocked }

    /// <summary>
    /// L'envoi d'UN e-mail, avec les garde-fous communs : adresse bannie écartée (ni envoyée, ni comptée en échec, ni notée),
    /// boîte de test en développement (voir <see cref="MailTransport"/>), inscription à l'historique.
    /// </summary>
    public interface IMailer
    {
        Task<(MailOutcome Outcome, string? Error)> SendAsync(OutgoingEmail mail, MailLog log, CancellationToken ct = default);
    }

    public class Mailer : IMailer
    {
        private readonly IMailTransport _transport;
        private readonly IEmailRecipientFilter _filter;
        private readonly IEmailRepository _repo;
        private readonly ILogger<Mailer> _logger;

        public Mailer(IMailTransport transport, IEmailRecipientFilter filter, IEmailRepository repo, ILogger<Mailer> logger)
        {
            _transport = transport;
            _filter = filter;
            _repo = repo;
            _logger = logger;
        }

        public async Task<(MailOutcome Outcome, string? Error)> SendAsync(OutgoingEmail mail, MailLog log, CancellationToken ct = default)
        {
            if (await _filter.IsBlockedAsync(mail.To, null, ct))
            {
                // L'adresse n'est pas écrite au journal : il n'a pas à devenir la liste de ceux qu'on a écartés.
                _logger.LogInformation("E-mail « {Subject} » non envoyé : adresse bannie.", mail.Content.Subject);
                return (MailOutcome.Blocked, "Adresse bannie : aucun e-mail ne lui est envoyé.");
            }

            string? error = null;
            try
            {
                await using var session = _transport.Open();
                await session.SendAsync(mail, ct);
            }
            catch (Exception ex)
            {
                error = ex.Message;
                _logger.LogWarning(ex, "E-mail « {Subject} » non envoyé.", mail.Content.Subject);
            }

            await EmailHistory.TryAddAsync(_repo, _logger, mail, log, error, ct);
            return (error == null ? MailOutcome.Sent : MailOutcome.Failed, error);
        }
    }

    /// <summary>L'inscription à l'historique, jamais bloquante : un échec du journal n'empêche pas l'envoi d'être parti.</summary>
    public static class EmailHistory
    {
        public static async Task TryAddAsync(IEmailRepository repo, ILogger logger, OutgoingEmail mail, MailLog log, string? error, CancellationToken ct)
        {
            try
            {
                await repo.AddLogAsync(new EmailLogWrite(
                    mail.To, log.CustomerId, mail.Content.Subject, log.Kind,
                    error == null ? EmailStatuses.Sent : EmailStatuses.Failed,
                    error, log.SentBy, log.KeepHtml ? mail.Content.Html : null, log.TemplateId), ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Historique des e-mails : ligne non enregistrée.");
            }
        }
    }
}
