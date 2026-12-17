using Microsoft.EntityFrameworkCore;

namespace Mimiarte.Dal.Entities
{
    // Admin · E-mails : modèles, pièces, signatures et historique (tables email_*).
    // Partie séparée du contexte pour ne pas toucher aux autres sections : appelée depuis OnModelCreating.
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<EmailTemplate> EmailTemplates { get; set; }
        public virtual DbSet<EmailTemplatePiece> EmailTemplatePieces { get; set; }
        public virtual DbSet<EmailSignature> EmailSignatures { get; set; }
        public virtual DbSet<EmailSignatureAssignment> EmailSignatureAssignments { get; set; }
        public virtual DbSet<EmailLog> EmailLogs { get; set; }
        public virtual DbSet<MailboxAccount> MailboxAccounts { get; set; }
        public virtual DbSet<MailboxDraft> MailboxDrafts { get; set; }
        public virtual DbSet<EmailAutomationSend> EmailAutomationSends { get; set; }

        private static void OnEmailsCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<EmailTemplate>(entity =>
            {
                entity.ToTable("email_templates");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Name).HasMaxLength(120).IsRequired().HasColumnName("name");
                entity.Property(e => e.Description).HasMaxLength(500).HasColumnName("description");
                entity.Property(e => e.Subject).HasMaxLength(150).IsRequired().HasColumnName("subject");
                entity.Property(e => e.Title).HasMaxLength(150).HasColumnName("title");
                entity.Property(e => e.Body).IsRequired().HasColumnName("body");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.LastSentAt).HasColumnName("last_sent_at");
                entity.Property(e => e.LastSentSummary).HasMaxLength(200).HasColumnName("last_sent_summary");

                // Courriels automatiques (migration AddEmailAutomations).
                entity.Property(e => e.Nature).HasMaxLength(20).IsRequired().HasDefaultValue("diffusion").HasColumnName("nature");
                entity.Property(e => e.Code).HasMaxLength(60).HasColumnName("code");
                entity.Property(e => e.Theme).HasMaxLength(60).HasColumnName("theme");
                entity.Property(e => e.Purpose).HasMaxLength(20).HasColumnName("purpose");
                entity.Property(e => e.Trigger).HasMaxLength(40).HasColumnName("trigger");
                entity.Property(e => e.DelayValue).HasDefaultValue(0).HasColumnName("delay_value");
                entity.Property(e => e.DelayUnit).HasMaxLength(10).HasColumnName("delay_unit");
                entity.Property(e => e.SendHour).HasColumnName("send_hour");
                entity.Property(e => e.Frequency).HasMaxLength(10).HasColumnName("frequency");
                entity.Property(e => e.WeekDay).HasColumnName("week_day");
                entity.Property(e => e.MonthDay).HasColumnName("month_day");
                entity.Property(e => e.Segments).HasMaxLength(200).HasColumnName("segments");
                entity.Property(e => e.Active).HasDefaultValue(false).HasColumnName("active");
                entity.Property(e => e.ActivatedAt).HasColumnName("activated_at");
                entity.Property(e => e.LastOccurrence).HasColumnName("last_occurrence");
                entity.Property(e => e.LastRunAt).HasColumnName("last_run_at");
                entity.Property(e => e.LastResult).HasMaxLength(400).HasColumnName("last_result");

                // Mode « HTML complet » (migration AddEmailFullHtml).
                entity.Property(e => e.FullHtml).HasColumnName("full_html");
                entity.Property(e => e.IsFullHtml).HasDefaultValue(false).HasColumnName("is_full_html");

                entity.HasIndex(e => e.Code).IsUnique();
                entity.HasIndex(e => new { e.Nature, e.Active });
            });

            modelBuilder.Entity<EmailAutomationSend>(entity =>
            {
                entity.ToTable("email_automation_sends");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TemplateId).HasColumnName("template_id");
                entity.Property(e => e.Key).HasMaxLength(200).IsRequired().HasColumnName("key");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.Recipient).HasMaxLength(256).IsRequired().HasColumnName("recipient");
                entity.Property(e => e.Occurrence).HasColumnName("occurrence");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.Error).HasMaxLength(500).HasColumnName("error");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.SentAt).HasColumnName("sent_at");

                // LA GARDE CONTRE LE DOUBLON.
                entity.HasIndex(e => new { e.TemplateId, e.Key }).IsUnique();
                entity.HasIndex(e => new { e.TemplateId, e.CreatedAt });

                entity.HasOne(e => e.Template)
                    .WithMany()
                    .HasForeignKey(e => e.TemplateId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_email_automation_sends_template");
            });

            modelBuilder.Entity<EmailTemplatePiece>(entity =>
            {
                entity.ToTable("email_template_pieces");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.TemplateId).HasColumnName("template_id");
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
                entity.Property(e => e.FileName).HasMaxLength(200).IsRequired().HasColumnName("file_name");
                entity.Property(e => e.ContentType).HasMaxLength(100).IsRequired().HasColumnName("content_type");
                entity.Property(e => e.Size).HasColumnName("size");
                entity.Property(e => e.Position).HasColumnName("position");
                entity.Property(e => e.Data).IsRequired().HasColumnName("data");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");

                entity.HasIndex(e => new { e.TemplateId, e.Kind, e.Position });

                entity.HasOne(e => e.Template)
                    .WithMany(t => t.Pieces)
                    .HasForeignKey(e => e.TemplateId)
                    .OnDelete(DeleteBehavior.Cascade)
                    .HasConstraintName("fk_email_template_pieces_template");
            });

            modelBuilder.Entity<EmailSignature>(entity =>
            {
                entity.ToTable("email_signatures");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.Name).HasMaxLength(60).IsRequired().HasColumnName("name");
                entity.Property(e => e.Closing).HasMaxLength(80).HasColumnName("closing");
                entity.Property(e => e.FreeLine).HasMaxLength(160).HasColumnName("free_line");
                entity.Property(e => e.Phone).HasMaxLength(30).HasColumnName("phone");
                entity.Property(e => e.ShowRole).HasDefaultValue(true).HasColumnName("show_role");
                entity.Property(e => e.ShowEmail).HasDefaultValue(true).HasColumnName("show_email");
                entity.Property(e => e.ShowSite).HasDefaultValue(true).HasColumnName("show_site");
                entity.Property(e => e.Color).HasMaxLength(7).IsRequired().HasColumnName("color");
                entity.Property(e => e.IsDefault).HasDefaultValue(false).HasColumnName("is_default");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");

                entity.HasIndex(e => e.Name).IsUnique();
            });

            modelBuilder.Entity<EmailSignatureAssignment>(entity =>
            {
                entity.ToTable("email_signature_assignments");
                entity.HasKey(e => e.UserId);

                entity.Property(e => e.UserId).HasMaxLength(450).HasColumnName("user_id");
                entity.Property(e => e.SignatureId).HasColumnName("signature_id");
                entity.Property(e => e.Title).HasMaxLength(80).HasColumnName("title");
                entity.Property(e => e.DisplayEmail).HasMaxLength(256).HasColumnName("display_email");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");

                // Supprimer un modèle rend ses comptes au modèle par défaut, en gardant la fonction saisie.
                entity.HasOne(e => e.Signature)
                    .WithMany()
                    .HasForeignKey(e => e.SignatureId)
                    .OnDelete(DeleteBehavior.SetNull)
                    .HasConstraintName("fk_email_signature_assignments_signature");
            });

            modelBuilder.Entity<MailboxAccount>(entity =>
            {
                entity.ToTable("mailbox_accounts");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).HasMaxLength(450).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Address).HasMaxLength(256).IsRequired().HasColumnName("address");
                entity.Property(e => e.EncryptedPassword).IsRequired().HasColumnName("encrypted_password");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");

                entity.HasIndex(e => e.UserId).IsUnique();
            });

            modelBuilder.Entity<MailboxDraft>(entity =>
            {
                entity.ToTable("mailbox_drafts");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.UserId).HasMaxLength(450).IsRequired().HasColumnName("user_id");
                entity.Property(e => e.Mailbox).HasMaxLength(20).IsRequired().HasColumnName("mailbox");
                entity.Property(e => e.OriginId).HasColumnName("origin_id");
                entity.Property(e => e.To).HasMaxLength(256).HasColumnName("to_address");
                entity.Property(e => e.Cc).HasMaxLength(2000).HasColumnName("cc");
                entity.Property(e => e.Bcc).HasMaxLength(2000).HasColumnName("bcc");
                entity.Property(e => e.Subject).HasMaxLength(300).HasColumnName("subject");
                entity.Property(e => e.Body).IsRequired().HasColumnName("body");
                // Mode « HTML complet » d'un nouveau message (migration AddEmailFullHtml).
                entity.Property(e => e.Html).HasColumnName("html");
                entity.Property(e => e.FullHtml).HasDefaultValue(false).HasColumnName("full_html");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at").HasDefaultValueSql("now()");

                entity.HasIndex(e => new { e.UserId, e.Mailbox, e.UpdatedAt });
                entity.HasIndex(e => new { e.UserId, e.Mailbox, e.OriginId });
            });

            modelBuilder.Entity<EmailLog>(entity =>
            {
                entity.ToTable("email_logs");
                entity.HasKey(e => e.Id);

                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.SentAt).HasColumnName("sent_at").HasDefaultValueSql("now()");
                entity.Property(e => e.Recipient).HasMaxLength(256).IsRequired().HasColumnName("recipient");
                entity.Property(e => e.CustomerId).HasColumnName("customer_id");
                entity.Property(e => e.Subject).HasMaxLength(300).IsRequired().HasColumnName("subject");
                entity.Property(e => e.Kind).HasMaxLength(20).IsRequired().HasColumnName("kind");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.Error).HasMaxLength(500).HasColumnName("error");
                entity.Property(e => e.SentBy).HasMaxLength(256).HasColumnName("sent_by");
                entity.Property(e => e.TemplateId).HasColumnName("template_id");
                entity.Property(e => e.Html).HasColumnName("html");

                entity.HasIndex(e => e.SentAt);
                entity.HasIndex(e => new { e.Recipient, e.SentAt });
            });
        }
    }
}
