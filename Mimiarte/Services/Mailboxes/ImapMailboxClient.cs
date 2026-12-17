using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Domain.Emails;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Mailboxes
{
    /// <summary>Une boîte ouverte : ses identifiants (le mot de passe déchiffré le temps d'une requête) et ses serveurs.</summary>
    public sealed record MailboxConnection(
        string Address,
        string User,
        string Password,
        string DisplayName,
        string ImapHost,
        int ImapPort,
        string SmtpHost,
        int SmtpPort,
        int TimeoutMs = 20000)
    {
        /// <summary>Le mot de passe n'apparaît jamais dans un journal ni une trace.</summary>
        public override string ToString() => $"{Address} ({ImapHost}:{ImapPort} / {SmtpHost}:{SmtpPort})";
    }

    /// <summary>Un nouveau message (« Écrire un nouveau message ») : déjà mis en page, avec ses documents joints.</summary>
    public sealed record NewMailboxMessage(
        string To,
        IReadOnlyList<string> Cc,
        IReadOnlyList<string> Bcc,
        ComposedEmail Content,
        IReadOnlyList<MailAttachment> Attachments);

    /// <summary>La composition d'une réponse refusée (adresse bannie…) : l'envoi s'arrête avant de partir.</summary>
    public sealed class MailboxRefusedException : Exception
    {
        public MailboxRefusedException(string message) : base(message) { }
    }

    /// <summary>Une boîte, lue en IMAP et répondue en SMTP (School IA, IMessagerieService).</summary>
    public interface IMailboxClient
    {
        string Address { get; }

        /// <summary>Ouvre puis referme la boîte : null si l'adresse et le mot de passe sont bons, sinon la raison.</summary>
        Task<string?> VerifyAsync(CancellationToken ct = default);

        Task<MailListResult> ListAsync(string folder, int page, int size, CancellationToken ct = default);

        /// <summary>Un message avec son corps nettoyé ; null s'il n'existe plus. Images distantes bloquées sauf demande.</summary>
        Task<MailDetail?> ReadAsync(uint id, string folder, bool showImages, CancellationToken ct = default);

        Task<(byte[] Data, string ContentType, string FileName)?> AttachmentAsync(uint id, string folder, string fileName, CancellationToken ct = default);

        /// <summary>
        /// Répond à un message de la réception, DANS LE FIL. La composition reçoit le message d'origine (une seule
        /// connexion IMAP pour lire et déposer la copie : les hébergeurs bornent les connexions par compte).
        /// </summary>
        Task<MailSendResult> ReplyAsync(uint id, Func<MailDetail, Task<ComposedEmail>> compose,
            IReadOnlyList<string> cc, IReadOnlyList<string> bcc, CancellationToken ct = default);

        /// <summary>Un nouveau message, depuis cette boîte ; copie déposée dans « Envoyés ».</summary>
        Task<MailSendResult> SendAsync(NewMailboxMessage message, CancellationToken ct = default);

        Task MarkReadAsync(uint id, string folder, bool read, CancellationToken ct = default);

        Task<int> MarkAllReadAsync(string folder, CancellationToken ct = default);

        Task<MailCounters> CountAsync(CancellationToken ct = default);

        /// <summary>À la corbeille de la boîte (rattrapable depuis le webmail) ; effacé seulement sans corbeille.</summary>
        Task<int> DeleteAsync(IReadOnlyCollection<uint> ids, string folder, CancellationToken ct = default);
    }

    public interface IMailboxClientFactory
    {
        IMailboxClient Create(MailboxConnection connection);
    }

    /// <summary>Fabrique les clients IMAP avec le garde-fou du développement (boîte de test).</summary>
    public class ImapMailboxClientFactory : IMailboxClientFactory
    {
        private readonly IWebHostEnvironment _env;
        private readonly Mimiarte.Api.Services.Emails.IMailTransport _transport;
        private readonly ILoggerFactory _loggers;

        public ImapMailboxClientFactory(IWebHostEnvironment env, Mimiarte.Api.Services.Emails.IMailTransport transport, ILoggerFactory loggers)
        {
            _env = env;
            _transport = transport;
            _loggers = loggers;
        }

        public IMailboxClient Create(MailboxConnection connection) =>
            new ImapMailboxClient(connection, _env.IsDevelopment(), _transport.DevRedirect, _loggers.CreateLogger<ImapMailboxClient>());
    }

    /// <summary>
    /// UNE CONNEXION PAR OPÉRATION, ET C'EST ASSUMÉ (School IA) : garder une connexion IMAP ouverte entre deux requêtes
    /// obligerait à gérer sa mort et à sérialiser les accès. Pour un écran consulté quelques fois par jour, reconnecter
    /// coûte une seconde et supprime toute cette mécanique.
    /// </summary>
    public class ImapMailboxClient : IMailboxClient
    {
        private static readonly string[] SentNames = { "Sent", "INBOX.Sent", "Sent Items", "Sent Messages", "Envoyés", "INBOX.Envoyés" };
        private static readonly string[] TrashNames = { "Trash", "INBOX.Trash", "Corbeille", "Deleted Items", "Deleted Messages" };

        private readonly MailboxConnection _c;
        private readonly bool _isDevelopment;
        private readonly string? _devRedirect;
        private readonly ILogger _logger;

        public ImapMailboxClient(MailboxConnection connection, bool isDevelopment, string? devRedirect, ILogger logger)
        {
            _c = connection;
            _isDevelopment = isDevelopment;
            _devRedirect = devRedirect;
            _logger = logger;
        }

        public string Address => _c.Address;

        public async Task<string?> VerifyAsync(CancellationToken ct = default)
        {
            try
            {
                using var client = await ConnectAsync(ct);
                await client.DisconnectAsync(true, CancellationToken.None);
                return null;
            }
            catch (AuthenticationException)
            {
                return "Adresse ou mot de passe refusé par la boîte mail.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Messagerie : vérification de la boîte {Address} impossible.", _c.Address);
                return $"La boîte mail ne répond pas : {ex.Message}";
            }
        }

        public async Task<MailListResult> ListAsync(string folder, int page, int size, CancellationToken ct = default)
        {
            try
            {
                using var client = await ConnectAsync(ct);
                var box = await FolderAsync(client, folder, ct);
                if (box == null) return new MailListResult(Array.Empty<MailSummary>(), "Le dossier des messages envoyés est introuvable dans la boîte.");

                // Les non lus de TOUT le dossier (STATUS, avant l'ouverture : il ne se pose pas sur le dossier ouvert).
                var unread = 0;
                if (box == client.Inbox)
                {
                    await box.StatusAsync(StatusItems.Unread, ct);
                    unread = box.Unread;
                }

                await box.OpenAsync(FolderAccess.ReadOnly, ct);
                var total = box.Count;
                if (total == 0) return new MailListResult(Array.Empty<MailSummary>(), Total: 0, Unread: unread);

                // UNE PAGE, LES PLUS RÉCENTS D'ABORD : les numéros IMAP suivent l'ordre d'arrivée.
                size = Math.Clamp(size, 1, 100);
                var end = total - 1 - (Math.Max(1, page) - 1) * size;
                if (end < 0) return new MailListResult(Array.Empty<MailSummary>(), Total: total, Unread: unread);
                var start = Math.Max(0, end - size + 1);

                var summaries = await box.FetchAsync(start, end,
                    MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags
                    | MessageSummaryItems.BodyStructure | MessageSummaryItems.PreviewText, ct);

                var messages = summaries.Select(r =>
                {
                    var from = r.Envelope?.From?.Mailboxes?.FirstOrDefault();
                    var to = r.Envelope?.To?.Mailboxes?.FirstOrDefault();
                    return new MailSummary
                    {
                        Id = r.UniqueId.Id,
                        FromName = from?.Name,
                        FromAddress = from?.Address,
                        ReplyTo = OtherAddress(r.Envelope?.ReplyTo?.Mailboxes?.FirstOrDefault(), from),
                        ToName = to?.Name,
                        ToAddress = to?.Address,
                        Subject = r.Envelope?.Subject,
                        Date = (r.Envelope?.Date ?? DateTimeOffset.UtcNow).UtcDateTime,
                        Read = r.Flags?.HasFlag(MessageFlags.Seen) ?? false,
                        Answered = r.Flags?.HasFlag(MessageFlags.Answered) ?? false,
                        Excerpt = Shorten(r.PreviewText, 160),
                        HasAttachments = r.Attachments?.Any() ?? false,
                    };
                }).OrderByDescending(m => m.Date).ToList();

                await client.DisconnectAsync(true, CancellationToken.None);
                return new MailListResult(messages, Total: total, Unread: unread);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Messagerie : lecture de la boîte {Address} impossible.", _c.Address);
                // LE MESSAGE TECHNIQUE REMONTE À L'ÉCRAN : seule l'équipe le voit, et il dit où chercher.
                return new MailListResult(Array.Empty<MailSummary>(), ex.Message);
            }
        }

        public async Task<MailDetail?> ReadAsync(uint id, string folder, bool showImages, CancellationToken ct = default)
        {
            try
            {
                using var client = await ConnectAsync(ct);
                var box = await FolderAsync(client, folder, ct);
                if (box == null) return null;
                // Lecture-écriture : ouvrir un message le marque lu.
                await box.OpenAsync(FolderAccess.ReadWrite, ct);
                var uid = new UniqueId(id);
                var message = await box.GetMessageAsync(uid, ct);
                if (message == null) return null;

                var detail = ToDetail(id, message, showImages);
                await box.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
                await client.DisconnectAsync(true, CancellationToken.None);
                return detail;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Messagerie : lecture du message {Id} impossible.", id);
                return null;
            }
        }

        /// <summary>Le message reçu, tel que l'écran l'affiche (public pour les tests : aucune connexion).</summary>
        public static MailDetail ToDetail(uint id, MimeMessage message, bool showImages)
        {
            var html = message.HtmlBody;
            var blocked = false;
            if (!string.IsNullOrWhiteSpace(html))
            {
                html = MailHtmlSanitizer.InlineLinkedImages(html, message);
                html = MailHtmlSanitizer.Clean(html);
                if (!showImages) (html, blocked) = MailHtmlSanitizer.BlockRemoteImages(html);
            }

            var from = message.From.Mailboxes.FirstOrDefault();
            var attachments = message.Attachments.OfType<MimePart>()
                .Select(p => new MailAttachmentInfo(p.FileName ?? "document", p.ContentType?.MimeType ?? "application/octet-stream", SizeOf(p)))
                .ToList();
            return new MailDetail
            {
                Id = id,
                FromName = from?.Name,
                FromAddress = from?.Address,
                ReplyTo = OtherAddress(message.ReplyTo.Mailboxes.FirstOrDefault(), from),
                ToName = message.To.Mailboxes.FirstOrDefault()?.Name,
                ToAddress = message.To.Mailboxes.FirstOrDefault()?.Address,
                Recipients = message.To.Mailboxes.Select(m => new MailAddressInfo(m.Name, m.Address)).ToList(),
                Copies = message.Cc.Mailboxes.Select(m => new MailAddressInfo(m.Name, m.Address)).ToList(),
                Subject = message.Subject,
                Date = message.Date.UtcDateTime,
                Read = true,
                Html = html,
                Text = message.TextBody,
                ImagesBlocked = blocked,
                Attachments = attachments,
                HasAttachments = attachments.Count > 0,
            };
        }

        public async Task<(byte[] Data, string ContentType, string FileName)?> AttachmentAsync(uint id, string folder, string fileName, CancellationToken ct = default)
        {
            try
            {
                using var client = await ConnectAsync(ct);
                var box = await FolderAsync(client, folder, ct);
                if (box == null) return null;
                await box.OpenAsync(FolderAccess.ReadOnly, ct);
                var message = await box.GetMessageAsync(new UniqueId(id), ct);
                var part = message?.Attachments.OfType<MimePart>()
                    .FirstOrDefault(p => string.Equals(p.FileName, fileName, StringComparison.OrdinalIgnoreCase));
                if (part == null) return null;
                using var memory = new MemoryStream();
                await part.Content.DecodeToAsync(memory, ct);
                await client.DisconnectAsync(true, CancellationToken.None);
                return (memory.ToArray(), part.ContentType?.MimeType ?? "application/octet-stream", part.FileName ?? "document");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Messagerie : pièce jointe du message {Id} illisible.", id);
                return null;
            }
        }

        public async Task<MailSendResult> ReplyAsync(uint id, Func<MailDetail, Task<ComposedEmail>> compose,
            IReadOnlyList<string> cc, IReadOnlyList<string> bcc, CancellationToken ct = default)
        {
            ImapClient? imap = null;
            IMailFolder? box = null;
            var uid = new UniqueId(id);
            var flagged = false;
            try
            {
                // UNE SEULE CONNEXION IMAP POUR TOUTE LA RÉPONSE (lecture de l'origine, drapeau, copie dans « Envoyés »).
                imap = await ConnectAsync(ct);
                box = imap.Inbox;
                await box.OpenAsync(FolderAccess.ReadWrite, ct);
                var origin = await box.GetMessageAsync(uid, ct);
                if (origin == null) return new MailSendResult(false, Detail: "Message d’origine introuvable.");

                // À QUI RÉPONDRE : « Répondre à » d'abord, comme tout client de messagerie (formulaire de contact).
                var to = origin.ReplyTo.Mailboxes.FirstOrDefault() ?? origin.From.Mailboxes.FirstOrDefault();
                if (to == null) return new MailSendResult(false, Detail: "Le message d’origine n’a pas d’expéditeur lisible.");
                if (MailboxRules.CannotReceive(to.Address, _c.Address))
                    return new MailSendResult(false, Detail:
                        $"Ce message vient de {to.Address}, une adresse qui ne reçoit pas de réponse. S’il vient du formulaire de contact, "
                        + "l’adresse de la personne est écrite dans le message : écrivez-lui avec « Écrire un nouveau message ».");

                var originDetail = ToDetail(id, origin, showImages: false);
                originDetail.FromName = to.Name;
                originDetail.FromAddress = to.Address;
                var content = await compose(originDetail);

                var reply = new MimeMessage();
                reply.From.Add(new MailboxAddress(_c.DisplayName, _c.Address));
                reply.To.Add(new MailboxAddress(to.Name ?? string.Empty, to.Address));
                // LES COPIES : jamais le destinataire principal, ni la boîte elle-même, ni une adresse qui ne reçoit pas.
                bool Keep(string a) => !string.Equals(a, to.Address, StringComparison.OrdinalIgnoreCase) && !MailboxRules.CannotReceive(a, _c.Address);
                foreach (var a in cc.Where(Keep)) reply.Cc.Add(MailboxAddress.Parse(a));
                foreach (var a in bcc.Where(Keep)) reply.Bcc.Add(MailboxAddress.Parse(a));
                MailThreading.Apply(reply, origin);
                reply.Body = Body(content, Array.Empty<MailAttachment>());

                var refused = MailboxSendGuard.Apply(reply, _isDevelopment, _devRedirect);
                if (refused != null) return new MailSendResult(false, Detail: refused);

                // Le drapeau « répondu » est posé AVANT l'envoi (pas de double réponse si le marquage échouait après),
                // et RETIRÉ si l'envoi échoue (sinon on ne rappellerait jamais ce client).
                await box.AddFlagsAsync(uid, MessageFlags.Answered | MessageFlags.Seen, true, ct);
                flagged = true;
                var serverReply = await SmtpSendAsync(reply, ct);
                flagged = false;

                var recipient = reply.To.Mailboxes.First().Address;
                _logger.LogInformation("Messagerie : réponse envoyée depuis {From}. Serveur : {Reply}", _c.Address, serverReply);
                var copy = await AppendToSentAsync(imap, reply, ct);
                return new MailSendResult(true, recipient, serverReply, copy);
            }
            catch (MailboxRefusedException ex)
            {
                return new MailSendResult(false, Detail: ex.Message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Messagerie : réponse au message {Id} impossible.", id);
                return new MailSendResult(false, Detail: $"{ex.GetType().Name} : {ex.Message}");
            }
            finally
            {
                if (flagged && box != null)
                {
                    try { await box.RemoveFlagsAsync(uid, MessageFlags.Answered, true, CancellationToken.None); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Messagerie : drapeau « répondu » non retiré après un envoi échoué."); }
                }
                if (imap != null)
                {
                    try { if (imap.IsConnected) await imap.DisconnectAsync(true, CancellationToken.None); } catch { /* fermeture */ }
                    imap.Dispose();
                }
            }
        }

        public async Task<MailSendResult> SendAsync(NewMailboxMessage m, CancellationToken ct = default)
        {
            try
            {
                if (MailboxRules.CannotReceive(m.To, _c.Address))
                    return new MailSendResult(false, Detail: $"{m.To} ne reçoit pas de message.");
                var message = new MimeMessage();
                message.From.Add(new MailboxAddress(_c.DisplayName, _c.Address));
                message.To.Add(MailboxAddress.Parse(m.To));
                bool Keep(string a) => !string.Equals(a, m.To, StringComparison.OrdinalIgnoreCase) && !MailboxRules.CannotReceive(a, _c.Address);
                foreach (var a in m.Cc.Where(Keep)) message.Cc.Add(MailboxAddress.Parse(a));
                foreach (var a in m.Bcc.Where(Keep)) message.Bcc.Add(MailboxAddress.Parse(a));
                message.Subject = m.Content.Subject;
                message.Body = Body(m.Content, m.Attachments);

                var refused = MailboxSendGuard.Apply(message, _isDevelopment, _devRedirect);
                if (refused != null) return new MailSendResult(false, Detail: refused);

                var serverReply = await SmtpSendAsync(message, ct);
                var recipient = message.To.Mailboxes.First().Address;
                var copy = false;
                try
                {
                    using var imap = await ConnectAsync(ct);
                    copy = await AppendToSentAsync(imap, message, ct);
                    await imap.DisconnectAsync(true, CancellationToken.None);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(ex, "Messagerie : copie non déposée dans « Envoyés ». Le message est bien parti.");
                }
                return new MailSendResult(true, recipient, serverReply, copy);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Messagerie : envoi depuis {Address} impossible.", _c.Address);
                return new MailSendResult(false, Detail: $"{ex.GetType().Name} : {ex.Message}");
            }
        }

        public async Task MarkReadAsync(uint id, string folder, bool read, CancellationToken ct = default)
        {
            using var client = await ConnectAsync(ct);
            var box = await FolderAsync(client, folder, ct);
            if (box == null) return;
            await box.OpenAsync(FolderAccess.ReadWrite, ct);
            var uid = new UniqueId(id);
            if (read) await box.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
            else await box.RemoveFlagsAsync(uid, MessageFlags.Seen, true, ct);
            await client.DisconnectAsync(true, CancellationToken.None);
        }

        public async Task<int> MarkAllReadAsync(string folder, CancellationToken ct = default)
        {
            using var client = await ConnectAsync(ct);
            var box = await FolderAsync(client, folder, ct);
            if (box == null) return 0;
            await box.OpenAsync(FolderAccess.ReadWrite, ct);
            var unread = await box.SearchAsync(SearchQuery.NotSeen, ct);
            if (unread.Count > 0) await box.AddFlagsAsync(unread, MessageFlags.Seen, true, ct);
            await client.DisconnectAsync(true, CancellationToken.None);
            return unread.Count;
        }

        public async Task<MailCounters> CountAsync(CancellationToken ct = default)
        {
            try
            {
                using var client = await ConnectAsync(ct);
                await client.Inbox.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
                var sent = await SpecialFolderAsync(client, SpecialFolder.Sent, SentNames, ct);
                if (sent != null) await sent.StatusAsync(StatusItems.Count, ct);
                var counters = new MailCounters(client.Inbox.Count, client.Inbox.Unread, sent?.Count ?? 0);
                await client.DisconnectAsync(true, CancellationToken.None);
                return counters;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Messagerie : compteurs de la boîte {Address} illisibles.", _c.Address);
                return new MailCounters(0, 0, 0, ex.Message);
            }
        }

        public async Task<int> DeleteAsync(IReadOnlyCollection<uint> ids, string folder, CancellationToken ct = default)
        {
            if (ids.Count == 0) return 0;
            using var client = await ConnectAsync(ct);
            var box = await FolderAsync(client, folder, ct);
            if (box == null) return 0;
            await box.OpenAsync(FolderAccess.ReadWrite, ct);
            var uids = ids.Distinct().Select(i => new UniqueId(i)).ToList();
            var trash = await SpecialFolderAsync(client, SpecialFolder.Trash, TrashNames, ct);
            if (trash != null && trash.FullName != box.FullName) await box.MoveToAsync(uids, trash, ct);
            else
            {
                await box.AddFlagsAsync(uids, MessageFlags.Deleted, true, ct);
                await box.ExpungeAsync(uids, ct);
            }
            await client.DisconnectAsync(true, CancellationToken.None);
            _logger.LogInformation("Messagerie : {Count} message(s) retiré(s) de {Folder} ({Address}).", uids.Count, box.FullName, _c.Address);
            return uids.Count;
        }

        // ---------- Outils ----------

        /// <summary>Le corps MIME : HTML, texte, images liées (logo cid:), documents joints.</summary>
        private static MimeEntity Body(ComposedEmail content, IReadOnlyList<MailAttachment> attachments)
        {
            var body = new BodyBuilder { HtmlBody = content.Html, TextBody = content.Text };
            foreach (var img in content.InlineImages)
                body.LinkedResources.Add(img.FileName, img.Data, ContentType.Parse(img.ContentType)).ContentId = img.ContentId;
            foreach (var a in attachments)
                body.Attachments.Add(a.FileName, a.Data, ContentType.Parse(a.ContentType));
            return body.ToMessageBody();
        }

        private async Task<string> SmtpSendAsync(MimeMessage message, CancellationToken ct)
        {
            using var smtp = new SmtpClient { Timeout = _c.TimeoutMs };
            var security = _c.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await smtp.ConnectAsync(_c.SmtpHost, _c.SmtpPort, security, ct);
            await smtp.AuthenticateAsync(_c.User, _c.Password, ct);
            var reply = await smtp.SendAsync(message, ct);
            await smtp.DisconnectAsync(true, CancellationToken.None);
            return reply;
        }

        private async Task<ImapClient> ConnectAsync(CancellationToken ct)
        {
            var client = new ImapClient { Timeout = _c.TimeoutMs };
            try
            {
                await client.ConnectAsync(_c.ImapHost, _c.ImapPort, SecureSocketOptions.SslOnConnect, ct);
                await client.AuthenticateAsync(_c.User, _c.Password, ct);
                return client;
            }
            catch
            {
                client.Dispose();
                throw;
            }
        }

        private static async Task<IMailFolder?> FolderAsync(ImapClient client, string folder, CancellationToken ct) =>
            MailFolders.Normalize(folder) == MailFolders.Sent
                ? await SpecialFolderAsync(client, SpecialFolder.Sent, SentNames, ct)
                : client.Inbox;

        /// <summary>Le dossier spécial que le serveur déclare (son NOM varie selon la langue), sinon les noms courants.</summary>
        private static async Task<IMailFolder?> SpecialFolderAsync(ImapClient client, SpecialFolder special, string[] names, CancellationToken ct)
        {
            IMailFolder? found = null;
            try { found = client.GetFolder(special); }
            catch (NotSupportedException) { }
            if (found != null) return found;
            foreach (var name in names)
            {
                try
                {
                    found = await client.GetFolderAsync(name, ct);
                    if (found != null) return found;
                }
                catch (FolderNotFoundException) { }
            }
            return null;
        }

        /// <summary>
        /// UNE COPIE DANS « ENVOYÉS », comme n'importe quel client : sans elle, une réponse partie de l'administration
        /// n'existerait nulle part. TOLÉRANTE À L'ÉCHEC : le message est déjà parti, on perd une trace, pas une réponse.
        /// </summary>
        private async Task<bool> AppendToSentAsync(ImapClient client, MimeMessage message, CancellationToken ct)
        {
            try
            {
                var sent = await SpecialFolderAsync(client, SpecialFolder.Sent, SentNames, ct);
                if (sent == null)
                {
                    _logger.LogWarning("Messagerie : aucun dossier « Envoyés » trouvé, copie non déposée.");
                    return false;
                }
                await sent.AppendAsync(message, MessageFlags.Seen, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Messagerie : copie dans « Envoyés » impossible. Le message est bien parti.");
                return false;
            }
        }

        private static long SizeOf(MimePart part)
        {
            try
            {
                using var memory = new MemoryStream();
                part.Content?.DecodeTo(memory);
                return memory.Length;
            }
            catch
            {
                return 0;
            }
        }

        private static string? OtherAddress(MailboxAddress? replyTo, MailboxAddress? from) =>
            replyTo == null || string.Equals(replyTo.Address, from?.Address, StringComparison.OrdinalIgnoreCase) ? null : replyTo.Address;

        private static string? Shorten(string? text, int size)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var clean = Regex.Replace(text, @"\s+", " ").Trim();
            return clean.Length <= size ? clean : clean[..size] + "…";
        }
    }
}
