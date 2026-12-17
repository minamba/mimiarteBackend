using Microsoft.AspNetCore.Identity;

namespace Mimiarte.IdentityServer.Security
{
    /// <summary>
    /// Messages d'erreur d'ASP.NET Core Identity, affichés tels quels sur les pages du compte, DANS LA LANGUE DE LA PAGE :
    /// cookie « mimiarte.lang » (posé par AuthPageModel), sinon l'en-tête Accept-Language, sinon le français.
    /// Le texte français est la clé des traductions (Shared/Locales).
    /// </summary>
    public class FrenchIdentityErrorDescriber : IdentityErrorDescriber
    {
        private const string LangCookie = "mimiarte.lang";
        private readonly IHttpContextAccessor? _http;

        public FrenchIdentityErrorDescriber(IHttpContextAccessor? http = null) => _http = http;

        private string Lang
        {
            get
            {
                var request = _http?.HttpContext?.Request;
                if (request == null) return Mimiarte.I18n.Texts.Default;
                if (request.Cookies.TryGetValue(LangCookie, out var saved) && Mimiarte.I18n.Texts.Languages.Contains(saved)) return saved!;
                return Mimiarte.I18n.Texts.FirstKnown(request.Headers.AcceptLanguage.ToString()) ?? Mimiarte.I18n.Texts.Default;
            }
        }

        private string T(string key, params (string Name, object? Value)[] vars) => Mimiarte.I18n.Texts.T(Lang, key, vars);

        private static IdentityError E(string code, string description) => new() { Code = code, Description = description };

        public override IdentityError DefaultError() => E(nameof(DefaultError), T("Une erreur est survenue, veuillez réessayer."));
        public override IdentityError ConcurrencyFailure() => E(nameof(ConcurrencyFailure), T("Le compte a été modifié entre-temps, veuillez réessayer."));
        public override IdentityError PasswordMismatch() => E(nameof(PasswordMismatch), T("Le mot de passe actuel est incorrect."));
        public override IdentityError InvalidToken() => E(nameof(InvalidToken), T("Ce lien n'est plus valide. Demandez-en un nouveau."));
        public override IdentityError RecoveryCodeRedemptionFailed() => E(nameof(RecoveryCodeRedemptionFailed), T("Code de récupération invalide."));
        public override IdentityError LoginAlreadyAssociated() => E(nameof(LoginAlreadyAssociated), T("Ce compte externe est déjà associé à un autre compte."));
        public override IdentityError InvalidUserName(string? userName) => E(nameof(InvalidUserName), T("Cette adresse e-mail ne peut pas être utilisée."));
        public override IdentityError InvalidEmail(string? email) => E(nameof(InvalidEmail), T("L'adresse e-mail n'est pas valide."));
        public override IdentityError DuplicateUserName(string userName) => E(nameof(DuplicateUserName), T("Un compte existe déjà avec cette adresse e-mail."));
        public override IdentityError DuplicateEmail(string email) => E(nameof(DuplicateEmail), T("Un compte existe déjà avec cette adresse e-mail."));
        public override IdentityError InvalidRoleName(string? role) => E(nameof(InvalidRoleName), T("Rôle invalide."));
        public override IdentityError DuplicateRoleName(string role) => E(nameof(DuplicateRoleName), T("Ce rôle existe déjà."));
        public override IdentityError UserAlreadyHasPassword() => E(nameof(UserAlreadyHasPassword), T("Ce compte a déjà un mot de passe."));
        public override IdentityError UserLockoutNotEnabled() => E(nameof(UserLockoutNotEnabled), T("Le verrouillage n'est pas activé pour ce compte."));
        public override IdentityError UserAlreadyInRole(string role) => E(nameof(UserAlreadyInRole), T("Ce compte a déjà ce rôle."));
        public override IdentityError UserNotInRole(string role) => E(nameof(UserNotInRole), T("Ce compte n'a pas ce rôle."));
        public override IdentityError PasswordTooShort(int length) => E(nameof(PasswordTooShort), T("Le mot de passe doit contenir au moins {length} caractères.", ("length", length)));
        public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => E(nameof(PasswordRequiresUniqueChars), T("Le mot de passe doit contenir au moins {uniqueChars} caractères différents.", ("uniqueChars", uniqueChars)));
        public override IdentityError PasswordRequiresNonAlphanumeric() => E(nameof(PasswordRequiresNonAlphanumeric), T("Le mot de passe doit contenir au moins un caractère spécial (ex. ! ? @ #)."));
        public override IdentityError PasswordRequiresDigit() => E(nameof(PasswordRequiresDigit), T("Le mot de passe doit contenir au moins un chiffre."));
        public override IdentityError PasswordRequiresLower() => E(nameof(PasswordRequiresLower), T("Le mot de passe doit contenir au moins une lettre minuscule."));
        public override IdentityError PasswordRequiresUpper() => E(nameof(PasswordRequiresUpper), T("Le mot de passe doit contenir au moins une lettre majuscule."));
    }
}
