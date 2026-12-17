using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Mimiarte.Dal.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerAddresses : Migration
    {
        /// <summary>
        /// Reprise : chaque fiche qui avait une adresse (address_line1 renseignée) reçoit une adresse de livraison
        /// FAVORITE identique (nom et téléphone de la fiche). Rejouable sans doublon. Public pour les tests.
        /// </summary>
        public const string MoveAddressesSql = """
            INSERT INTO customer_addresses (customer_id, kind, first_name, last_name, line1, line2, postal_code, city, country, phone, is_default, created_at)
            SELECT c.id, 'livraison', c.first_name, c.last_name,
                   left(trim(c.address_line1), 200),
                   nullif(trim(coalesce(c.address_line2, '')), ''),
                   upper(trim(coalesce(c.postal_code, ''))),
                   trim(coalesce(c.city, '')),
                   upper(coalesce(nullif(trim(c.country), ''), 'FR')),
                   c.phone, true, coalesce(c.updated_at, c.created_at, now())
            FROM customers c
            WHERE nullif(trim(coalesce(c.address_line1, '')), '') IS NOT NULL
              AND NOT EXISTS (SELECT 1 FROM customer_addresses a WHERE a.customer_id = c.id AND a.kind = 'livraison');
            UPDATE customers SET billing_same_as_shipping = true;
            """;

        /// <summary>Commandes passées avant le carnet : leur adresse de facturation est leur adresse de livraison.</summary>
        public const string BackfillOrderBillingSql = """
            UPDATE orders SET billing_first_name = first_name, billing_last_name = last_name,
                              billing_address_line1 = address_line1, billing_address_line2 = address_line2,
                              billing_postal_code = postal_code, billing_city = city, billing_country = country
            WHERE billing_address_line1 IS NULL;
            """;

        /// <summary>Retour arrière : la livraison favorite redevient l'adresse unique de la fiche.</summary>
        public const string RestoreAddressesSql = """
            UPDATE customers c SET address_line1 = a.line1, address_line2 = a.line2, postal_code = a.postal_code,
                                   city = a.city, country = a.country
            FROM customer_addresses a
            WHERE a.customer_id = c.id AND a.kind = 'livraison' AND a.is_default;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Nouvelles colonnes (commandes, fiche) et carnet d'adresses.
            migrationBuilder.AddColumn<string>(
                name: "billing_address_line1",
                table: "orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_address_line2",
                table: "orders",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_city",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_company",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_country",
                table: "orders",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_first_name",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_last_name",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "billing_postal_code",
                table: "orders",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_company",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_first_name",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "shipping_last_name",
                table: "orders",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "billing_same_as_shipping",
                table: "customers",
                type: "boolean",
                nullable: false,
                defaultValue: true);   // facturation « identique à la livraison favorite » par défaut

            migrationBuilder.CreateTable(
                name: "customer_addresses",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    customer_id = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    label = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    first_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    last_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    company = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    postal_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    city = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    is_default = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_customer_addresses", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_addresses_customer",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_addresses_customer_id_kind",
                table: "customer_addresses",
                columns: new[] { "customer_id", "kind" });

            migrationBuilder.CreateIndex(
                name: "ux_customer_addresses_billing",
                table: "customer_addresses",
                column: "customer_id",
                unique: true,
                filter: "kind = 'facturation'");

            migrationBuilder.CreateIndex(
                name: "ux_customer_addresses_default_shipping",
                table: "customer_addresses",
                column: "customer_id",
                unique: true,
                filter: "kind = 'livraison' AND is_default");

            // 2. Reprise SANS PERTE : l'adresse unique de chaque fiche devient sa livraison favorite ;
            //    facturation « identique » ; commandes existantes : facturation = livraison.
            migrationBuilder.Sql(MoveAddressesSql);
            migrationBuilder.Sql(BackfillOrderBillingSql);

            // 3. Anciennes colonnes d'adresse de la fiche, retirées une fois reprises (plus aucun code ne les lit).
            migrationBuilder.DropColumn(
                name: "address_line1",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "address_line2",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "city",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "country",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "postal_code",
                table: "customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Retour arrière : anciennes colonnes recréées et remplies avec la livraison favorite, puis carnet supprimé.
            migrationBuilder.AddColumn<string>(
                name: "address_line1",
                table: "customers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "address_line2",
                table: "customers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "city",
                table: "customers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "country",
                table: "customers",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "postal_code",
                table: "customers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(RestoreAddressesSql);

            migrationBuilder.DropTable(
                name: "customer_addresses");

            migrationBuilder.DropColumn(
                name: "billing_address_line1",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_address_line2",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_city",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_company",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_country",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_first_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_last_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_postal_code",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "shipping_company",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "shipping_first_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "shipping_last_name",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "billing_same_as_shipping",
                table: "customers");
        }
    }
}
