using Microsoft.Extensions.Options;
using Mimiarte.Api.Services.Emails;
using Mimiarte.Domain.Emails;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Api.Services.Mailboxes
{
    /// <summary>
    /// La boîte demandée, prête à servir — ou pourquoi elle ne l'est pas (School IA, BoiteResolue). Codes de
    /// <see cref="Problem"/> : « a_configurer » (première visite de « Ma boîte »), « cle_absente » (la clé de chiffrement
    /// manque sur le serveur), « illisible » (mot de passe chiffré avec une autre clé : à ressaisir),
    /// « support_non_configure » (mot de passe du Support absent des secrets).
    /// </summary>
    public sealed record ResolvedMailbox(string Mailbox, IMailboxClient? Client, string? Problem, string? Address)
    {
        public bool IsSupport => Mailbox == MailboxKinds.Support;
    }

    public class MailboxResolver
    {
        public const string ToConfigure = "a_configurer";
        public const string KeyMissing = "cle_absente";
        public const string Unreadable = "illisible";
        public const string SupportNotConfigured = "support_non_configure";

        private readonly MailboxOptions _options;
        private readonly IConfiguration _config;
        private readonly IMailboxRepository _repo;
        private readonly IMailboxSecretProtector _protector;
        private readonly IMailboxClientFactory _factory;
        private readonly EmailTeamReader _team;

        public MailboxResolver(IOptions<MailboxOptions> options, IConfiguration config, IMailboxRepository repo,
            IMailboxSecretProtector protector, IMailboxClientFactory factory, EmailTeamReader team)
        {
            _options = options.Value;
            _config = config;
            _repo = repo;
            _protector = protector;
            _factory = factory;
            _team = team;
        }

        public MailboxOptions Options => _options;

        public bool EncryptionAvailable => _protector.Available;

        /// <summary>Chiffre un mot de passe de boîte avant de l'enregistrer.</summary>
        public string Protect(string password) => _protector.Protect(password);

        /// <summary>Le serveur d'envoi : Mailboxes:SmtpHost, sinon celui des autres e-mails (EmailSettings:SmtpHost).</summary>
        public string SmtpHost => !string.IsNullOrWhiteSpace(_options.SmtpHost) ? _options.SmtpHost!
            : _config["EmailSettings:SmtpHost"] ?? _options.ImapHost;

        public MailboxConnection Connection(string address, string user, string password, string displayName) =>
            new(address.Trim(), user.Trim(), password, displayName, _options.ImapHost, _options.ImapPort, SmtpHost, _options.SmtpPort, _options.TimeoutMs);

        /// <summary>D'où vient le mot de passe du Support : « ecran » (saisi par le super-admin), « configuration », ou null.</summary>
        public async Task<string?> SupportSourceAsync(CancellationToken ct = default) =>
            await _repo.GetAccountAsync(MailboxKinds.SupportAccountKey, ct) != null ? "ecran"
                : _options.Support.Configured ? "configuration" : null;

        /// <summary>Un client pour la boîte Support avec un mot de passe à essayer (connexion depuis l'écran).</summary>
        public IMailboxClient SupportCandidate(string password)
        {
            var s = _options.Support;
            return _factory.Create(Connection(s.Address, string.IsNullOrWhiteSpace(s.User) ? s.Address : s.User!, password, s.Name));
        }

        /// <summary>Un client pour une boîte personnelle non encore enregistrée (vérification à la connexion).</summary>
        public IMailboxClient Personal(string address, string password, string displayName) =>
            _factory.Create(Connection(address, address, password, displayName));

        public async Task<ResolvedMailbox> ResolveAsync(string userId, string mailbox, CancellationToken ct = default)
        {
            if (MailboxKinds.Normalize(mailbox) == MailboxKinds.Support)
            {
                // LE MOT DE PASSE SAISI À L'ÉCRAN PAR LE SUPER-ADMIN PRIME (chiffré en base, effectif sans redémarrage) ;
                // Mailboxes:Support:Password (secrets) n'est qu'un repli en son absence.
                var s = _options.Support;
                var stored = await _repo.GetAccountAsync(MailboxKinds.SupportAccountKey, ct);
                if (stored != null)
                {
                    var secret = _protector.Unprotect(stored.EncryptedPassword);
                    if (secret == null) return new ResolvedMailbox(MailboxKinds.Support, null, Unreadable, stored.Address);
                    var login = string.IsNullOrWhiteSpace(s.User) ? stored.Address : s.User!;
                    return new ResolvedMailbox(MailboxKinds.Support, _factory.Create(Connection(stored.Address, login, secret, s.Name)), null, stored.Address);
                }
                if (!s.Configured) return new ResolvedMailbox(MailboxKinds.Support, null, SupportNotConfigured, s.Address);
                var user = string.IsNullOrWhiteSpace(s.User) ? s.Address : s.User!;
                return new ResolvedMailbox(MailboxKinds.Support, _factory.Create(Connection(s.Address, user, s.Password!, s.Name)), null, s.Address);
            }

            if (!_protector.Available) return new ResolvedMailbox(MailboxKinds.Personal, null, KeyMissing, null);
            var account = await _repo.GetAccountAsync(userId, ct);
            if (account == null) return new ResolvedMailbox(MailboxKinds.Personal, null, ToConfigure, null);
            var password = _protector.Unprotect(account.EncryptedPassword);
            if (password == null) return new ResolvedMailbox(MailboxKinds.Personal, null, Unreadable, account.Address);

            var member = await _team.GetAsync(userId, ct);
            return new ResolvedMailbox(MailboxKinds.Personal,
                _factory.Create(Connection(account.Address, account.Address, password, DisplayName(member?.FirstName, member?.LastName))),
                null, account.Address);
        }

        /// <summary>Le nom affiché à l'envoi depuis « Ma boîte » : « Prénom Nom — Mimiarte » (School IA : « … — Mimia »).</summary>
        public static string DisplayName(string? firstName, string? lastName) =>
            EmailAudienceRules.DisplayName(firstName, lastName) is { } name ? $"{name} — Mimiarte" : "Mimiarte";
    }
}
