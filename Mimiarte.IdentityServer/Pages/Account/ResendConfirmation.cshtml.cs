using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>Renvoie le lien de confirmation. Même réponse que le compte existe ou non (pas de fuite d'information).</summary>
    [EnableRateLimiting("account-emails")]
    public class ResendConfirmationModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly AccountEmailSender _emails;
        private readonly ILogger<ResendConfirmationModel> _logger;

        public ResendConfirmationModel(UserManager<ApplicationUser> userManager, AccountEmailSender emails,
            IConfiguration config, LoginBackgroundProvider backgrounds, ILogger<ResendConfirmationModel> logger)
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
            if (user != null && !user.EmailConfirmed)
            {
                try
                {
                    await _emails.SendConfirmationLinkAsync(user, PublicUrl(string.Empty));
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Renvoi du lien de confirmation impossible pour le compte {UserId}.", user.Id);
                }
            }
            Sent = true;
            return Page();
        }
    }
}
