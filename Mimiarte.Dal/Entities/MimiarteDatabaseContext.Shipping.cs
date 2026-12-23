using Microsoft.EntityFrameworkCore;
using Mimiarte.Domain.Orders;

namespace Mimiarte.Dal.Entities
{
    // Livraison par pays (migration AddShippingRates) : trois tables NEUVES, rien sur les tables existantes.
    // shipping_rates (pays × palier), shipping_rate_changes (historique), shipping_rate_imports (chargements Printumo).
    public partial class MimiarteDatabaseContext
    {
        public virtual DbSet<ShippingRate> ShippingRates { get; set; }
        public virtual DbSet<ShippingRateChange> ShippingRateChanges { get; set; }
        public virtual DbSet<ShippingImportRun> ShippingImportRuns { get; set; }

        private static void OnShippingCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<ShippingRate>(entity =>
            {
                entity.ToTable("shipping_rates", t =>
                {
                    t.HasCheckConstraint("ck_shipping_rates_montants", "cost_cents >= 0 AND cost_additional_cents >= 0 AND price_cents >= 0 AND additional_price_cents >= 0");
                    t.HasCheckConstraint("ck_shipping_rates_regle", "rule_kind IN ('offerte', 'marge-euros', 'marge-pourcent')");
                });
                entity.HasKey(e => new { e.Country, e.Tier });
                entity.Ignore(e => e.Free);
                entity.Property(e => e.Country).HasMaxLength(2).HasColumnName("country");
                entity.Property(e => e.Tier).HasMaxLength(20).HasColumnName("tier");
                entity.Property(e => e.CostCents).HasColumnName("cost_cents");
                entity.Property(e => e.CostAdditionalCents).HasColumnName("cost_additional_cents");
                entity.Property(e => e.RuleKind).HasMaxLength(20).IsRequired().HasColumnName("rule_kind");
                entity.Property(e => e.RuleValue).HasPrecision(10, 2).HasColumnName("rule_value");
                entity.Property(e => e.RoundCents).HasColumnName("round_cents");
                entity.Property(e => e.PriceCents).HasColumnName("price_cents");
                entity.Property(e => e.AdditionalPriceCents).HasColumnName("additional_price_cents");
                entity.Property(e => e.MinDays).HasColumnName("min_days");
                entity.Property(e => e.MaxDays).HasColumnName("max_days");
                entity.Property(e => e.DutiesNotice).HasColumnName("duties_notice");
                entity.Property(e => e.Enabled).HasColumnName("enabled");
                entity.Property(e => e.PendingCostCents).HasColumnName("pending_cost_cents");
                entity.Property(e => e.PendingCostAdditionalCents).HasColumnName("pending_cost_additional_cents");
                entity.Property(e => e.PendingReason).HasMaxLength(200).HasColumnName("pending_reason");
                entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
                entity.Property(e => e.UpdatedBy).HasMaxLength(200).HasColumnName("updated_by");
            });

            modelBuilder.Entity<ShippingRateChange>(entity =>
            {
                entity.ToTable("shipping_rate_changes");
                entity.HasKey(e => e.Id);
                entity.HasIndex(e => e.At).HasDatabaseName("ix_shipping_rate_changes_at");
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.At).HasColumnName("at");
                entity.Property(e => e.Actor).HasMaxLength(200).IsRequired().HasColumnName("actor");
                entity.Property(e => e.Source).HasMaxLength(20).IsRequired().HasColumnName("source");
                entity.Property(e => e.Country).HasMaxLength(2).IsRequired().HasColumnName("country");
                entity.Property(e => e.Tier).HasMaxLength(20).IsRequired().HasColumnName("tier");
                entity.Property(e => e.Field).HasMaxLength(40).IsRequired().HasColumnName("field");
                entity.Property(e => e.OldValue).HasMaxLength(300).HasColumnName("old_value");
                entity.Property(e => e.NewValue).HasMaxLength(300).HasColumnName("new_value");
            });

            modelBuilder.Entity<ShippingImportRun>(entity =>
            {
                entity.ToTable("shipping_rate_imports");
                entity.HasKey(e => e.Id);
                entity.Property(e => e.Id).HasColumnName("id");
                entity.Property(e => e.CreatedAt).HasColumnName("created_at");
                entity.Property(e => e.Trigger).HasMaxLength(20).IsRequired().HasColumnName("trigger");
                entity.Property(e => e.Status).HasMaxLength(20).IsRequired().HasColumnName("status");
                entity.Property(e => e.Actor).HasMaxLength(200).HasColumnName("actor");
                entity.Property(e => e.Applied).HasColumnName("applied");
                entity.Property(e => e.Held).HasColumnName("held");
                entity.Property(e => e.Unchanged).HasColumnName("unchanged");
                entity.Property(e => e.Message).HasMaxLength(1000).HasColumnName("message");
                entity.Property(e => e.CostsJson).HasColumnType("text").HasColumnName("costs_json");
                entity.Property(e => e.PlanJson).HasColumnType("text").HasColumnName("plan_json");
            });
        }
    }
}
