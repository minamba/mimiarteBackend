namespace Mimiarte.Api.Services
{
    public interface IEmailService
    {
        /// <summary>
        /// Envoie un email HTML. Si <paramref name="to"/> est null, l'email part vers
        /// EmailSettings:RecipientEmail (notification interne).
        /// </summary>
        Task SendEmailAsync(string subject, string htmlBody, string? to = null);
    }
}
