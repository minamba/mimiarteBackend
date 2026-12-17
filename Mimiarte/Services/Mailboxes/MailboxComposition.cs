using System.Text;
using Mimiarte.Domain.Emails;
using Mimiarte.Emails;

namespace Mimiarte.Api.Services.Mailboxes
{
    /// <summary>
    /// LA RÉPONSE EST MISE EN PAGE COMME LES AUTRES E-MAILS (School IA, gabarit « reponse-support ») : un client qui a
    /// reçu des e-mails aux couleurs de Mimiarte recevrait sinon un texte nu, et douterait de qui lui écrit.
    /// La formule de salutation, avec le nom de la personne, est ajoutée ICI : inutile de l'écrire.
    /// Tout ce qui vient d'une saisie ou du message d'origine est échappé.
    /// </summary>
    public static class MailboxComposition
    {
        /// <summary>Le corps d'une réponse : salutation, texte, signature, invitation à répondre, message d'origine cité.</summary>
        public static string ReplyBody(string greetingHtml, string text, string? signatureHtml, DateTime originDate, string? originText)
        {
            var sb = new StringBuilder();
            sb.Append(Greeting(greetingHtml));
            sb.Append(EmailMarkup.ToHtml(text, 0, null));
            if (!string.IsNullOrEmpty(signatureHtml)) sb.Append(signatureHtml);

            // « RÉPONDEZ DIRECTEMENT » N'EST PAS UNE FORMULE : cette adresse est lue, contrairement à no-reply@.
            sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:26px 0 0 0;background-color:{EmailLayout.Ivory};border-left:2px solid {EmailLayout.Gold};\"><tr>"
                + $"<td style=\"padding:14px 20px;font-family:{EmailLayout.BodyFont};font-size:13.5px;line-height:1.6;color:{EmailLayout.Muted};\">"
                + $"Une question de plus&nbsp;? <strong style=\"color:{EmailLayout.Ink};\">Répondez directement à ce message</strong> — il arrive dans notre boîte, et nous vous répondrons."
                + "</td></tr></table>");

            // LE MESSAGE D'ORIGINE, REPRIS EN DESSOUS (tronqué : le client a déjà sa propre copie).
            var quoted = MailboxRules.Cut((originText ?? string.Empty).Trim(), 600);
            if (quoted.Length > 0)
            {
                sb.Append($"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"margin:28px 0 0 0;border-top:1px solid {EmailLayout.Line};\"><tr><td style=\"padding:18px 0 0 0;\">"
                    + $"<div style=\"font-family:{EmailLayout.BodyFont};font-size:12.5px;color:{EmailLayout.Muted};\">Le {originDate.ToLocalTime():dd/MM/yyyy}, vous nous écriviez&nbsp;:</div>"
                    + $"<div style=\"margin-top:8px;padding-left:14px;border-left:3px solid {EmailLayout.Line};font-family:{EmailLayout.BodyFont};font-size:14px;line-height:1.6;color:{EmailLayout.Muted};\">"
                    + EmailLayout.Enc(quoted).Replace("\r\n", "\n").Replace("\n", "<br />")
                    + "</div></td></tr></table>");
            }
            return sb.ToString();
        }

        /// <summary>Le corps d'un nouveau message : salutation, texte, signature.</summary>
        public static string NewMessageBody(string greetingHtml, string text, string? signatureHtml) =>
            Greeting(greetingHtml) + EmailMarkup.ToHtml(text, 0, null) + (signatureHtml ?? string.Empty);

        /// <summary>
        /// Un nouveau message écrit À PARTIR D'UN MODÈLE (School IA : les templates dans « Écrire à un parent ») : ses
        /// variables remplacées pour CE destinataire ({{prenom}}, {{nom}}) et ses images placées par [image:N].
        /// </summary>
        public static string NewMessageBody(string greetingHtml, string text, string? signatureHtml,
            IReadOnlyDictionary<string, EmailVariable> variables, int imageCount) =>
            Greeting(greetingHtml) + EmailMarkup.ToHtml(text, imageCount, variables) + (signatureHtml ?? string.Empty);

        /// <summary>
        /// Les variables d'un modèle dans la Messagerie : le prénom et le nom du client trouvé à cette adresse (vides sinon).
        /// {{lien_desinscription}} n'a pas sa place dans un message personnel : il disparaît (l'envoi est refusé avant).
        /// </summary>
        public static Dictionary<string, EmailVariable> TemplateVariables(string? firstName, string? lastName) => new()
        {
            [EmailMarkup.FirstNameVariable] = new(firstName?.Trim() ?? string.Empty),
            [EmailMarkup.LastNameVariable] = new(lastName?.Trim() ?? string.Empty),
            [EmailMarkup.UnsubscribeVariable] = new(string.Empty),
        };

        /// <summary>La mention de bas de page d'une réponse.</summary>
        public static string Footer(bool support) => EmailLayout.TransactionalFooter(support
            ? "Vous recevez ce message en réponse à votre demande adressée au support de Mimiarte."
            : "Vous recevez ce message de la part de l’équipe Mimiarte.");

        /// <summary><paramref name="greetingHtml"/> est déjà échappé (<see cref="MailboxRules.Greeting"/>).</summary>
        private static string Greeting(string greetingHtml) =>
            $"<p style=\"margin:0 0 20px 0;font-family:{EmailLayout.BodyFont};font-size:15px;line-height:1.7;color:{EmailLayout.Ink};\">{greetingHtml}</p>";
    }
}
