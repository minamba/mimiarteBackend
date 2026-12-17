using Npgsql;

namespace Mimiarte.IdentityServer.Services
{
    /// <summary>
    /// LES E-MAILS DU COMPTE À L'HISTORIQUE DE L'ADMIN (School IA, ServiceEmailJournalIdentite) : confirmation d'adresse,
    /// mot de passe oublié, compte créé par l'équipe apparaissent dans Admin · Historique des e-mails (nature « compte »).
    ///
    /// SANS LE CONTENU : ces e-mails portent un lien secret encore valable ; le recopier rendrait le lien lisible à qui
    /// ouvre l'aperçu. Une ligne SQL dans la table email_logs de la même base (schéma public), fiche client retrouvée par
    /// l'adresse. JAMAIS BLOQUANT : table absente (migration AddEmails pas encore appliquée) ou erreur → simple avertissement.
    /// </summary>
    public static class AccountEmailJournal
    {
        public static async Task TryLogAsync(IConfiguration config, ILogger logger, string recipient, string subject, string? error)
        {
            try
            {
                var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection") ?? string.Empty);
                var dbPassword = config["DB_PASSWORD"];
                if (!string.IsNullOrEmpty(dbPassword)) cs.Password = dbPassword;

                await using var connection = new NpgsqlConnection(cs.ConnectionString);
                await connection.OpenAsync();
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO public.email_logs (sent_at, recipient, customer_id, subject, kind, status, error, sent_by, template_id, html)
                    VALUES (now(), @recipient,
                            (SELECT id FROM public.customers WHERE lower(email) = lower(@recipient) ORDER BY id LIMIT 1),
                            @subject, 'compte', @status, @error, NULL, NULL, NULL)
                    """;
                cmd.Parameters.AddWithValue("recipient", recipient.Length > 256 ? recipient[..256] : recipient);
                cmd.Parameters.AddWithValue("subject", subject.Length > 300 ? subject[..300] : subject);
                cmd.Parameters.AddWithValue("status", error == null ? "envoye" : "echec");
                cmd.Parameters.AddWithValue("error", (object?)(error is { Length: > 500 } ? error[..500] : error) ?? DBNull.Value);
                await cmd.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                logger.LogWarning("Historique des e-mails : ligne « {Subject} » non enregistrée ({Message}).", subject, ex.Message);
            }
        }
    }
}
