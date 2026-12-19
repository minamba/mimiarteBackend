using Mimiarte.Api.Services;

namespace Mimiarte.Api.Tests.Emails
{
    /// <summary>Gabarit des e-mails simples (contact, commandes, avis) : version texte et message du client encodé une seule fois.</summary>
    public class EmailServiceTextTests
    {
        [Fact]
        public void Message_du_client_encode_une_seule_fois_et_retours_a_la_ligne_gardes()
        {
            var row = EmailService.RowMultiline("Message", "Bonjour,\r\nle cadre <b>noir</b> & la toile ?");
            Assert.Contains("Bonjour,<br>le cadre &lt;b&gt;noir&lt;/b&gt; &amp; la toile ?", row);
            Assert.DoesNotContain("&lt;br&gt;", row);   // plus de « <br> » affiché en clair
            Assert.DoesNotContain("&amp;lt;", row);     // plus de double encodage
        }

        [Fact]
        public void Version_texte_du_gabarit_libelles_valeurs_et_liens_lisibles()
        {
            var html = EmailService.BuildHtml("Message reçu",
                EmailService.Row("Nom", "Léa")
                + EmailService.RowMultiline("Message", "Ligne 1\nLigne 2 <ok>")
                + EmailService.RowLink("Suivi", "https://mimiarte.com/suivi/abc", "Suivre ma commande"));

            var text = EmailService.HtmlToText(html);

            Assert.Contains("MIMIARTE", text);
            Assert.Contains("Message reçu", text);
            Assert.Contains("Nom : Léa", text);
            Assert.Contains("Message : Ligne 1\nLigne 2 <ok>", text);
            Assert.Contains("Suivi : Suivre ma commande (https://mimiarte.com/suivi/abc)", text);
            Assert.DoesNotContain("<", text.Replace("<ok>", ""));   // aucune balise
            Assert.DoesNotContain("padding", text);                // aucun style
            Assert.DoesNotContain("\n\n\n", text);
        }

        [Fact]
        public void Version_texte_vide_pour_un_html_vide()
        {
            Assert.Equal(string.Empty, EmailService.HtmlToText(null));
            Assert.Equal(string.Empty, EmailService.HtmlToText("   "));
        }
    }
}
