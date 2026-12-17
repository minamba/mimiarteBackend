using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Security;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>
    /// Connexion et inscription avec Google (2026-12-16). Mêmes contrôles que la connexion par mot de passe : adresse bannie,
    /// site en maintenance (équipe seulement), compte verrouillé. Premier passage : l'adresse Google est rattachée au compte
    /// existant de même e-mail (adresse vérifiée par Google), sinon le client finalise son inscription en choisissant
    /// son PAYS (obligatoire) et les offres par e-mail.
    /// </summary>
    [EnableRateLimiting("login")]
    public class ExternalLoginModel : AuthPageModel
    {
        private const string Provider = "Google";
        private readonly SignInManager<ApplicationUser> _signIn;
        private readonly UserManager<ApplicationUser> _users;
        private readonly AdminAccessService _access;
        private readonly ILogger<ExternalLoginModel> _logger;
        private readonly Mimiarte.Telegram.ITelegramNotifier? _telegram;

        public ExternalLoginModel(SignInManager<ApplicationUser> signIn, UserManager<ApplicationUser> users, IConfiguration config,
            LoginBackgroundProvider backgrounds, AdminAccessService access, ILogger<ExternalLoginModel> logger,
            Mimiarte.Telegram.ITelegramNotifier? telegram = null)
            : base(config, backgrounds)
        {
            _signIn = signIn;
            _users = users;
            _access = access;
            _logger = logger;
            _telegram = telegram;
        }

        [BindProperty]
        public CompleteInput Input { get; set; } = new();

        /// <summary>Adresse donnée par Google (affichée, non modifiable).</summary>
        public string? Email { get; private set; }
        public string? ErrorMessage { get; private set; }

        public class CompleteInput
        {
            public string FirstName { get; set; } = string.Empty;

            public string LastName { get; set; } = string.Empty;

            public string Country { get; set; } = string.Empty;

            /// <summary>Cochée par défaut, comme le formulaire d'inscription (décision du propriétaire).</summary>
            public bool OffersEmail { get; set; } = true;
        }

        private IActionResult BackToLogin(string message)
            => RedirectToPage("./Login", new { returnUrl = SafeReturnUrl, error = message });

        /// <summary>Clic sur « Continuer avec Google » : départ vers Google.</summary>
        public async Task<IActionResult> OnPostAsync()
        {
            if (!GoogleEnabled) return BackToLogin(T("La connexion avec Google n’est pas encore disponible."));
            var mode = await _access.SiteModeAsync();
            if (mode.Known && mode.Mode == Mimiarte.Security.MaintenanceRules.MaintenanceMode)
                return BackToLogin(FormText.Maintenance(Lang));

            var callback = Url.Page("./ExternalLogin", "Callback", new { returnUrl = SafeReturnUrl });
            var props = _signIn.ConfigureExternalAuthenticationProperties(Provider, callback);
            return new ChallengeResult(Provider, props);
        }

        /// <summary>Retour de Google.</summary>
        public async Task<IActionResult> OnGetCallbackAsync(string? remoteError)
        {
            if (remoteError != null) return BackToLogin(T("Connexion avec Google annulée ou refusée."));
            var info = await _signIn.GetExternalLoginInfoAsync();
            if (info == null) return BackToLogin(T("La connexion avec Google a expiré : recommencez."));

            // 1. Compte déjà relié à ce compte Google
            var user = await _users.FindByLoginAsync(info.LoginProvider, info.ProviderKey);

            // 2. Compte existant avec la même adresse (vérifiée par Google) : on le relie
            var email = info.Principal.FindFirstValue(ClaimTypes.Email)?.Trim();
            if (user == null && !string.IsNullOrWhiteSpace(email))
            {
                user = await _users.FindByEmailAsync(email);
                if (user != null)
                {
                    var link = await _users.AddLoginAsync(user, info);
                    if (!link.Succeeded) return BackToLogin(T("Ce compte Google n’a pas pu être relié à votre compte."));
                    if (!user.EmailConfirmed) { user.EmailConfirmed = true; await _users.UpdateAsync(user); }
                    _logger.LogInformation("Compte {UserId} relié à Google.", user.Id);
                }
            }

            if (user != null) return await SignInAsync(user);

            // 3. Nouveau client : finaliser l'inscription (pays obligatoire)
            if (string.IsNullOrWhiteSpace(email)) return BackToLogin(T("Google n’a pas transmis d’adresse e-mail : inscrivez-vous avec le formulaire."));
            var refusal = await RegistrationRefusalAsync(email);
            if (refusal != null) return BackToLogin(refusal);

            Email = email;
            Input.FirstName = info.Principal.FindFirstValue(ClaimTypes.GivenName) ?? string.Empty;
            Input.LastName = info.Principal.FindFirstValue(ClaimTypes.Surname) ?? string.Empty;
            return Page();
        }

        /// <summary>Fin de l'inscription avec Google : création du compte (adresse déjà vérifiée par Google).</summary>
        public async Task<IActionResult> OnPostCompleteAsync()
        {
            var info = await _signIn.GetExternalLoginInfoAsync();
            if (info == null) return BackToLogin(T("La connexion avec Google a expiré : recommencez."));
            var email = info.Principal.FindFirstValue(ClaimTypes.Email)?.Trim();
            if (string.IsNullOrWhiteSpace(email)) return BackToLogin(T("Google n’a pas transmis d’adresse e-mail."));
            Email = email;

            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (FormText.IsBlank(Input.FirstName)) ModelState.AddModelError("Input.FirstName", T("Le prénom est obligatoire."));
            else if (FormText.TooLong(Input.FirstName, 100)) ModelState.AddModelError("Input.FirstName", T("Le prénom est trop long."));
            if (FormText.IsBlank(Input.LastName)) ModelState.AddModelError("Input.LastName", T("Le nom est obligatoire."));
            else if (FormText.TooLong(Input.LastName, 100)) ModelState.AddModelError("Input.LastName", T("Le nom est trop long."));
            if (!Countries.IsKnown(Input.Country)) ModelState.AddModelError("Input.Country", T("Choisissez votre pays."));
            if (!ModelState.IsValid) return Page();

            var refusal = await RegistrationRefusalAsync(email);
            if (refusal != null) return BackToLogin(refusal);
            if (await _users.FindByEmailAsync(email) is { } existing)
            {
                // Compte créé entre-temps (autre onglet) : on le relie simplement.
                await _users.AddLoginAsync(existing, info);
                return await SignInAsync(existing);
            }

            var now = DateTime.UtcNow;
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,   // adresse vérifiée par Google
                FirstName = Input.FirstName.Trim(),
                LastName = Input.LastName.Trim(),
                Country = Input.Country,
                Language = Lang,
                CreatedAt = now,
                LastLoginAt = now,
                LockoutEnabled = true,
                OffersOptInAt = Input.OffersEmail ? now : null,
            };
            var created = await _users.CreateAsync(user);
            if (!created.Succeeded)
            {
                ErrorMessage = string.Join(" ", created.Errors.Select(e => e.Description));
                return Page();
            }
            await _users.AddLoginAsync(user, info);
            await _users.AddToRoleAsync(user, Roles.Customer);
            _logger.LogInformation("Compte client {UserId} créé avec Google (offres e-mail : {Offers}).", user.Id, Input.OffersEmail);

            _telegram?.Notify(Mimiarte.Telegram.TelegramChannels.Users,
                Mimiarte.Telegram.Tg.Title("👤", "Nouveau client inscrit (Google)")
                + Mimiarte.Telegram.Tg.Line("Nom", $"{user.FirstName} {user.LastName}")
                + Mimiarte.Telegram.Tg.Line("E-mail", user.Email)
                + Mimiarte.Telegram.Tg.Line("Pays", Countries.Name(user.Country))
                + Mimiarte.Telegram.Tg.Line("Offres par e-mail", Input.OffersEmail ? "oui" : "non")
                + Mimiarte.Telegram.Tg.Line("Date", Mimiarte.Telegram.Tg.Date(now)));

            await _signIn.SignInAsync(user, isPersistent: false);
            return RedirectAfterSignIn();
        }

        private async Task<string?> RegistrationRefusalAsync(string email)
        {
            if (Mimiarte.Security.MaintenanceRules.BlocksRegistration(await _access.SiteModeAsync())) return FormText.RegistrationClosed(Lang);
            if (await _access.IsBannedAsync(email)) return FormText.Banned(Lang);
            return null;
        }

        private async Task<IActionResult> SignInAsync(ApplicationUser user)
        {
            if (await _access.IsBannedAsync(user.Email, user.Id)) return BackToLogin(FormText.Banned(Lang));
            if (await _access.BlockedByMaintenanceAsync(user)) return BackToLogin(FormText.Maintenance(Lang));
            if (await _users.IsLockedOutAsync(user)) return BackToLogin(T("Compte bloqué temporairement : réessayez dans 15 minutes."));

            await _signIn.SignInAsync(user, isPersistent: false);
            await HttpContext.SignOutAsync(IdentityConstants.ExternalScheme);
            user.LastLoginAt = DateTime.UtcNow;
            await _users.UpdateAsync(user);
            _logger.LogInformation("Connexion avec Google de l'utilisateur {UserId}.", user.Id);
            return RedirectAfterSignIn();
        }
    }
}
