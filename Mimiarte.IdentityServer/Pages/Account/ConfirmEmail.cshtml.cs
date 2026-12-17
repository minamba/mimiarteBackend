using Microsoft.AspNetCore.Identity;
using Mimiarte.IdentityServer.Data;
using Mimiarte.IdentityServer.Services;

namespace Mimiarte.IdentityServer.Pages.Account
{
    /// <summary>Lien reçu par e-mail : confirme l'adresse du compte.</summary>
    public class ConfirmEmailModel : AuthPageModel
    {
        private readonly UserManager<ApplicationUser> _userManager;
        private readonly ILogger<ConfirmEmailModel> _logger;

        public ConfirmEmailModel(UserManager<ApplicationUser> userManager, IConfiguration config,
            LoginBackgroundProvider backgrounds, ILogger<ConfirmEmailModel> logger)
            : base(config, backgrounds)
        {
            _userManager = userManager;
            _logger = logger;
        }

        public bool Confirmed { get; private set; }

        public string? Email { get; private set; }

        public async Task OnGetAsync(string? userId, string? code)
        {
            var token = AccountEmailSender.Decode(code);
            var user = string.IsNullOrEmpty(userId) || token == null ? null : await _userManager.FindByIdAsync(userId);
            if (user == null || token == null) return;

            Email = user.Email;
            if (user.EmailConfirmed)
            {
                Confirmed = true;   // lien déjà utilisé : rien à refaire
                return;
            }

            var result = await _userManager.ConfirmEmailAsync(user, token);
            Confirmed = result.Succeeded;
            if (Confirmed) _logger.LogInformation("Adresse e-mail confirmée pour le compte {UserId}.", user.Id);
        }
    }
}
