using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    [EnableRateLimiting("login")]
    public class LoginModel : AuthPageModel
    {
        private string InvalidCredentials => T("Email ou mot de passe incorrect.");

        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<LoginModel> _logger;
        private readonly AdminAccessService _access;

        public LoginModel(
            SignInManager<ApplicationUser> signInManager,
            UserManager<ApplicationUser> userManager,
            IConfiguration config,
            ILogger<LoginModel> logger,
            LoginBackgroundProvider backgrounds,
            AdminAccessService access)
            : base(config, backgrounds)
        {
            _signInManager = signInManager;
            _userManager = userManager;
            _logger = logger;
            _access = access;
        }

        [BindProperty]
        public InputModel Input { get; set; } = new();

        public string? ErrorMessage { get; set; }

        /// <summary>Site en maintenance : formulaire réservé à l'équipe (badge rouge, sans Google ni création de compte).</summary>
        public bool AdminOnly { get; private set; }

        private async Task ReadSiteModeAsync()
        {
            var read = await _access.SiteModeAsync();
            AdminOnly = read.Known && read.Mode == Mimiarte.Security.MaintenanceRules.MaintenanceMode;
        }

        /// <summary>Message de confirmation (ex. après la réinitialisation du mot de passe).</summary>
        public string? Notice { get; set; }

        public class InputModel
        {
            public string Email { get; set; } = string.Empty;

            [DataType(DataType.Password)]
            public string Password { get; set; } = string.Empty;

            /// <summary>« Se souvenir de moi » : la session reste ouverte après fermeture du navigateur.</summary>
            public bool RememberMe { get; set; }
        }

        public async Task OnGetAsync(string? email, string? info, string? error)
        {
            await ReadSiteModeAsync();
            // Retour de la connexion avec Google (annulée, compte banni, maintenance…) : message court, jamais de HTML.
            if (!string.IsNullOrWhiteSpace(error)) ErrorMessage = error.Length > 300 ? error[..300] : error;
            if (!string.IsNullOrWhiteSpace(email)) Input.Email = email.Trim();
            Notice = info switch
            {
                "reset" => T("Votre mot de passe a été modifié. Vous pouvez vous connecter."),
                _ => null,
            };
        }

        public async Task<IActionResult> OnPostAsync()
        {
            await ReadSiteModeAsync();
            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (FormText.IsBlank(Input.Email)) ModelState.AddModelError("Input.Email", T("L'email est obligatoire."));
            else if (!FormText.IsEmail(Input.Email)) ModelState.AddModelError("Input.Email", T("L'email n'est pas valide."));
            if (string.IsNullOrEmpty(Input.Password)) ModelState.AddModelError("Input.Password", T("Le mot de passe est obligatoire."));
            if (!ModelState.IsValid) return Page();

            var user = await _userManager.FindByEmailAsync(Input.Email.Trim());
            if (user == null)
            {
                ErrorMessage = InvalidCredentials;   // même message : ne révèle pas si le compte existe
                return Page();
            }

            // Adresse bannie : aucune session n'est ouverte. Le mot de passe est tout de même vérifié (échecs comptés),
            // et le message neutre n'est montré qu'avec le bon mot de passe.
            if (await _access.IsBannedAsync(user.Email, user.Id))
            {
                var check = await _signInManager.CheckPasswordSignInAsync(user, Input.Password, lockoutOnFailure: true);
                if (check.Succeeded) _logger.LogWarning("Connexion refusée : compte {UserId} banni.", user.Id);
                ErrorMessage = check.Succeeded ? FormText.Banned(Lang)
                    : check.IsLockedOut ? T("Trop de tentatives. Compte bloqué 15 minutes.") : InvalidCredentials;
                return Page();
            }

            // Site en maintenance : seule l'équipe se connecte. Même principe que le bannissement : pas de session,
            // mot de passe vérifié, message seulement avec le bon mot de passe (ne révèle pas si le compte existe).
            if (await _access.BlockedByMaintenanceAsync(user))
            {
                var check = await _signInManager.CheckPasswordSignInAsync(user, Input.Password, lockoutOnFailure: true);
                if (check.Succeeded) _logger.LogInformation("Connexion refusée au compte {UserId} : site en maintenance.", user.Id);
                ErrorMessage = check.Succeeded ? FormText.Maintenance(Lang)
                    : check.IsLockedOut ? T("Trop de tentatives. Compte bloqué 15 minutes.") : InvalidCredentials;
                return Page();
            }

            // Compte créé avec Google, sans mot de passe : on l'explique au lieu d'un « mot de passe incorrect »
            // incompréhensible. « Mot de passe oublié » lui permet d'en créer un et d'utiliser les deux connexions.
            if (!await _userManager.HasPasswordAsync(user))
            {
                ErrorMessage = T("Ce compte a été créé avec Google. Connectez-vous avec Google, ou cliquez sur « Mot de passe oublié » pour créer un mot de passe.");
                return Page();
            }

            var result = await _signInManager.PasswordSignInAsync(user, Input.Password, isPersistent: Input.RememberMe, lockoutOnFailure: true);

            if (result.IsLockedOut)
            {
                _logger.LogWarning("Compte {UserId} verrouillé après trop d'échecs.", user.Id);
                ErrorMessage = T("Trop de tentatives. Compte bloqué 15 minutes.");
                return Page();
            }
            if (!result.Succeeded)
            {
                ErrorMessage = InvalidCredentials;
                return Page();
            }

            user.LastLoginAt = DateTime.UtcNow;
            await _userManager.UpdateAsync(user);
            _logger.LogInformation("Connexion réussie de l'utilisateur {UserId}.", user.Id);

            // Retour vers /connect/authorize (flux OIDC). Uniquement des URL locales : pas de redirection ouverte.
            // Sans flux en cours (ex. après « mot de passe oublié ») : l'espace client du site, qui ouvre la session
            // OIDC sans redemander le mot de passe (cookie de ce serveur).
            return RedirectAfterSignIn();
        }
    }
}
