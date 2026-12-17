using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Security;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>
    /// Création d'un compte client : prénom, nom, e-mail, mot de passe, consentement facultatif aux offres.
    /// Le client est connecté tout de suite (rôle Customer) ; un e-mail lui demande de confirmer son adresse.
    /// </summary>
    [EnableRateLimiting("account-emails")]
    public class RegisterModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly AccountEmailSender _emails;
        private readonly ILogger<RegisterModel> _logger;
        private readonly AdminAccessService _access;
        private readonly Mimiarte.Telegram.ITelegramNotifier? _telegram;

        public RegisterModel(
            UserManager<ApplicationUser> userManager,
            SignInManager<ApplicationUser> signInManager,
            AccountEmailSender emails,
            IConfiguration config,
            LoginBackgroundProvider backgrounds,
            ILogger<RegisterModel> logger,
            AdminAccessService access,
            Mimiarte.Telegram.ITelegramNotifier? telegram = null)
            : base(config, backgrounds)
        {
            _telegram = telegram;
            _userManager = userManager;
            _signInManager = signInManager;
            _emails = emails;
            _logger = logger;
            _access = access;
        }

        [BindProperty]
        public InputModel Input { get; set; } = new();

        public string? ErrorMessage { get; set; }

        /// <summary>Un compte existe déjà avec cette adresse : propose la connexion ou la réinitialisation.</summary>
        public bool EmailTaken { get; set; }

        public class InputModel
        {
            public string FirstName { get; set; } = string.Empty;

            public string LastName { get; set; } = string.Empty;

            public string Email { get; set; } = string.Empty;

            public string Country { get; set; } = string.Empty;

            [DataType(DataType.Password)]
            public string Password { get; set; } = string.Empty;

            /// <summary>Case « recevoir les offres » : cochée par défaut (décision du propriétaire, malgré l'avis contraire donné le 2026-12-16).</summary>
            public bool OffersEmail { get; set; } = true;

            /// <summary>Champ piège invisible : un robot le remplit, un humain jamais.</summary>
            public string? Website { get; set; }
        }

        /// <summary>Site en maintenance : inscriptions fermées (formulaire masqué).</summary>
        public bool RegistrationClosed { get; private set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var read = await _access.SiteModeAsync();
            // Adresse tapée à la main pendant la maintenance : renvoi forcé vers le site (page « Bientôt de retour »).
            if (read.Known && read.Mode == Mimiarte.Security.MaintenanceRules.MaintenanceMode) return Redirect(FrontUrl + "/");
            if (Mimiarte.Security.MaintenanceRules.BlocksRegistration(read))
            {
                RegistrationClosed = true;
                ModelState.AddModelError(string.Empty, FormText.RegistrationClosed(Lang));
            }
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var mode = await _access.SiteModeAsync();
            if (mode.Known && mode.Mode == Mimiarte.Security.MaintenanceRules.MaintenanceMode) return Redirect(FrontUrl + "/");
            if (!string.IsNullOrEmpty(Input.Website))
            {
                _logger.LogWarning("Inscription ignorée : champ piège rempli.");
                return RedirectAfterSignIn();
            }
            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (FormText.IsBlank(Input.FirstName)) ModelState.AddModelError("Input.FirstName", T("Le prénom est obligatoire."));
            else if (FormText.TooLong(Input.FirstName, 100)) ModelState.AddModelError("Input.FirstName", T("Le prénom est trop long."));
            if (FormText.IsBlank(Input.LastName)) ModelState.AddModelError("Input.LastName", T("Le nom est obligatoire."));
            else if (FormText.TooLong(Input.LastName, 100)) ModelState.AddModelError("Input.LastName", T("Le nom est trop long."));
            if (FormText.IsBlank(Input.Email)) ModelState.AddModelError("Input.Email", T("L'email est obligatoire."));
            else if (FormText.TooLong(Input.Email, 256)) ModelState.AddModelError("Input.Email", T("L'email est trop long."));
            else if (!FormText.IsEmail(Input.Email)) ModelState.AddModelError("Input.Email", T("L'email n'est pas valide."));
            if (!Countries.IsKnown(Input.Country)) ModelState.AddModelError("Input.Country", T("Choisissez votre pays."));
            if (string.IsNullOrEmpty(Input.Password)) ModelState.AddModelError("Input.Password", T("Choisissez un mot de passe."));
            else if (FormText.TooLong(Input.Password, 128)) ModelState.AddModelError("Input.Password", T("Le mot de passe est trop long."));
            if (!ModelState.IsValid) return Page();

            // Site en maintenance (ou mode illisible) : aucune création de compte.
            if (Mimiarte.Security.MaintenanceRules.BlocksRegistration(await _access.SiteModeAsync()))
            {
                RegistrationClosed = true;
                ModelState.AddModelError(string.Empty, FormText.RegistrationClosed(Lang));
                return Page();
            }

            var email = Input.Email.Trim();

            // Adresse bannie : pas de nouveau compte (message neutre).
            if (await _access.IsBannedAsync(email))
            {
                _logger.LogWarning("Inscription refusée : adresse bannie.");
                ModelState.AddModelError(string.Empty, FormText.Banned(Lang));
                return Page();
            }

            if (await _userManager.FindByEmailAsync(email) != null)
            {
                EmailTaken = true;
                return Page();
            }

            var now = DateTime.UtcNow;
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                FirstName = Input.FirstName.Trim(),
                LastName = Input.LastName.Trim(),
                Country = Input.Country,
                Language = Lang,
                CreatedAt = now,
                LastLoginAt = now,
                LockoutEnabled = true,
                OffersOptInAt = Input.OffersEmail ? now : null,
            };

            var result = await _userManager.CreateAsync(user, Input.Password);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    var key = error.Code.StartsWith("Password", StringComparison.Ordinal) ? "Input.Password" : string.Empty;
                    if (error.Code is "DuplicateEmail" or "DuplicateUserName") EmailTaken = true;
                    else ModelState.AddModelError(key, error.Description);
                }
                return Page();
            }

            await _userManager.AddToRoleAsync(user, Roles.Customer);
            _logger.LogInformation("Compte client {UserId} créé (offres e-mail : {Offers}).", user.Id, Input.OffersEmail);

            // Groupe Telegram « Users » : nouveau client, avec toutes ses informations.
            _telegram?.Notify(Mimiarte.Telegram.TelegramChannels.Users,
                Mimiarte.Telegram.Tg.Title("👤", "Nouveau client inscrit")
                + Mimiarte.Telegram.Tg.Line("Nom", $"{user.FirstName} {user.LastName}")
                + Mimiarte.Telegram.Tg.Line("E-mail", user.Email)
                + Mimiarte.Telegram.Tg.Line("Pays", Countries.Name(user.Country))
                + Mimiarte.Telegram.Tg.Line("Offres par e-mail", Input.OffersEmail ? "oui" : "non")
                + Mimiarte.Telegram.Tg.Line("Date", Mimiarte.Telegram.Tg.Date(now)));

            // L'e-mail de confirmation ne doit jamais empêcher l'inscription : il pourra être renvoyé depuis l'espace client.
            try
            {
                await _emails.SendConfirmationLinkAsync(user, PublicUrl(string.Empty));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "E-mail de confirmation non envoyé au compte {UserId}.", user.Id);
            }

            await _signInManager.SignInAsync(user, isPersistent: false);
            return RedirectAfterSignIn();
        }
    }
}
