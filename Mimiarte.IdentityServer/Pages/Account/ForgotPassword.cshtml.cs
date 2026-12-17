using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>« Mot de passe oublié » : envoie un lien de réinitialisation. Même réponse que le compte existe ou non.</summary>
    [EnableRateLimiting("account-emails")]
    public class ForgotPasswordModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly AccountEmailSender _emails;
        private readonly ILogger<ForgotPasswordModel> _logger;

        public ForgotPasswordModel(UserManager<ApplicationUser> userManager, AccountEmailSender emails,
            IConfiguration config, LoginBackgroundProvider backgrounds, ILogger<ForgotPasswordModel> logger)
            : base(config, backgrounds)
        {
            _userManager = userManager;
            _emails = emails;
            _logger = logger;
        }

        [BindProperty]
        public string Email { get; set; } = string.Empty;

        public bool Sent { get; private set; }

        public void OnGet(string? email) => Email = email?.Trim() ?? string.Empty;

        public async Task<IActionResult> OnPostAsync()
        {
            // Validation dans la langue de la page (voir FormText).
            ModelState.Clear();
            if (FormText.IsBlank(Email)) ModelState.AddModelError(nameof(Email), T("L'email est obligatoire."));
            else if (!FormText.IsEmail(Email)) ModelState.AddModelError(nameof(Email), T("L'email n'est pas valide."));
            if (!ModelState.IsValid) return Page();

            var user = await _userManager.FindByEmailAsync(Email.Trim());
            if (user != null)
            {
                try
                {
                    await _emails.SendPasswordResetLinkAsync(user, PublicUrl(string.Empty));
                    _logger.LogInformation("Lien de réinitialisation envoyé au compte {UserId}.", user.Id);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Envoi du lien de réinitialisation impossible pour le compte {UserId}.", user.Id);
                }
            }
            Sent = true;
            return Page();
        }
    }
}
