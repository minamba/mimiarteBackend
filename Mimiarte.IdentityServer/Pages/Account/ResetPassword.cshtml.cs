using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>Lien reçu par e-mail : choix d'un nouveau mot de passe.</summary>
    [EnableRateLimiting("login")]
    public class ResetPasswordModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<ResetPasswordModel> _logger;

        public ResetPasswordModel(UserManager<ApplicationUser> userManager, IConfiguration config,
            LoginBackgroundProvider backgrounds, ILogger<ResetPasswordModel> logger)
            : base(config, backgrounds)
        {
            _userManager = userManager;
            _logger = logger;
        }

        [BindProperty(SupportsGet = true)]
        public string? UserId { get; set; }

        [BindProperty(SupportsGet = true)]
        public string? Code { get; set; }

        [BindProperty]
        public string Password { get; set; } = string.Empty;

        /// <summary>Lien incomplet ou expiré : la page propose d'en demander un nouveau.</summary>
        public bool InvalidLink { get; private set; }

        public string? Email { get; private set; }

        public async Task OnGetAsync()
        {
            var user = await FindUserAsync();
            InvalidLink = user == null || AccountEmailSender.Decode(Code) == null;
            Email = user?.Email;
        }

        public async Task<IActionResult> OnPostAsync()
        {
            var user = await FindUserAsync();
            var token = AccountEmailSender.Decode(Code);
            if (user == null || token == null)
            {
                InvalidLink = true;
                return Page();
            }
            Email = user.Email;
            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (string.IsNullOrEmpty(Password)) ModelState.AddModelError(nameof(Password), T("Choisissez un mot de passe."));
            else if (FormText.TooLong(Password, 128)) ModelState.AddModelError(nameof(Password), T("Le mot de passe est trop long."));
            if (!ModelState.IsValid) return Page();

            var result = await _userManager.ResetPasswordAsync(user, token, Password);
            if (!result.Succeeded)
            {
                if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
                {
                    InvalidLink = true;
                    return Page();
                }
                foreach (var error in result.Errors)
                    ModelState.AddModelError(nameof(Password), error.Description);
                return Page();
            }

            // Le lien a été reçu dans la boîte : l'adresse est prouvée. Le compte est débloqué.
            if (!user.EmailConfirmed)
            {
                user.EmailConfirmed = true;
                await _userManager.UpdateAsync(user);
            }
            await _userManager.ResetAccessFailedCountAsync(user);
            await _userManager.SetLockoutEndDateAsync(user, null);
            _logger.LogInformation("Mot de passe réinitialisé pour le compte {UserId}.", user.Id);

            return RedirectToPage("/Account/Login", new { email = user.Email, info = "reset", returnUrl = SafeReturnUrl });
        }

        private async Task<ApplicationUser?> FindUserAsync()
            => string.IsNullOrEmpty(UserId) ? null : await _userManager.FindByIdAsync(UserId);
    }
}
