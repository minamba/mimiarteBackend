using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>
    /// Changement du mot de passe depuis l'espace client (onglet « Sécurité »).
    /// Exige la session de ce serveur : sinon, passage par la connexion puis retour ici.
    /// </summary>
    [Authorize]
    [EnableRateLimiting("login")]
    public class ChangePasswordModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly SignInManager<ApplicationUser> _signInManager;
        private readonly ILogger<ChangePasswordModel> _logger;

        public ChangePasswordModel(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager,
            IConfiguration config, LoginBackgroundProvider backgrounds, ILogger<ChangePasswordModel> logger)
            : base(config, backgrounds)
        {
            _userManager = userManager;
            _signInManager = signInManager;
            _logger = logger;
        }

        [BindProperty]
        public string CurrentPassword { get; set; } = string.Empty;

        [BindProperty]
        public string NewPassword { get; set; } = string.Empty;

        public string? Email { get; private set; }

        public bool Done { get; private set; }

        public async Task<IActionResult> OnGetAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return await SignOutAndRetryAsync();
            Email = user.Email;
            return Page();
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var user = await _userManager.GetUserAsync(User);
            if (user == null) return await SignOutAndRetryAsync();
            Email = user.Email;
            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (string.IsNullOrEmpty(CurrentPassword)) ModelState.AddModelError(nameof(CurrentPassword), T("Saisissez votre mot de passe actuel."));
            if (string.IsNullOrEmpty(NewPassword)) ModelState.AddModelError(nameof(NewPassword), T("Choisissez un nouveau mot de passe."));
            else if (FormText.TooLong(NewPassword, 128)) ModelState.AddModelError(nameof(NewPassword), T("Le mot de passe est trop long."));
            if (!ModelState.IsValid) return Page();

            var result = await _userManager.ChangePasswordAsync(user, CurrentPassword, NewPassword);
            if (!result.Succeeded)
            {
                foreach (var error in result.Errors)
                {
                    var key = error.Code == nameof(IdentityErrorDescriber.PasswordMismatch) ? nameof(CurrentPassword) : nameof(NewPassword);
                    ModelState.AddModelError(key, error.Description);
                }
                return Page();
            }

            // Garde la session de cet appareil ouverte avec le nouveau tampon de sécurité.
            await _signInManager.RefreshSignInAsync(user);
            _logger.LogInformation("Mot de passe modifié par le compte {UserId}.", user.Id);
            Done = true;
            return Page();
        }

        // Compte supprimé entre-temps : on ferme la session et on repasse par la connexion.
        private async Task<IActionResult> SignOutAndRetryAsync()
        {
            await _signInManager.SignOutAsync();
            return RedirectToPage("/Account/Login", new { returnUrl = Url.Page("/Account/ChangePassword") });
        }
    }
}
