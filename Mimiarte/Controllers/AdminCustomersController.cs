using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Customers;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;
using Mimiarte.Api.Security;
using Mimiarte.Security;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Clients du site, pour l'équipe : recherche, chiffres d'ensemble, fiche détaillée (journal des consentements,
    /// carnet d'adresses) et modification de chaque carte de la fiche À LA DEMANDE DU CLIENT : contact (prénom, nom,
    /// téléphone), adresse de facturation, adresses de livraison, e-mails d'offres.
    /// L'e-mail, le mot de passe et le rôle se changent sur le compte (serveur d'identité), pas ici.
    /// Chaque modification est tracée dans le journal d'audit des comptes (et le journal applicatif).
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin)]
    [RequirePermission(AdminPermissions.Clients)]
    [SwaggerResponse(401, "Non connecté")]
    [SwaggerResponse(403, "Rôle Admin requis")]
    [Route("api/admin/customers")]
    public class AdminCustomersController : Controller
    {
        private readonly ICustomerService _customers;
        private readonly CustomerAddressService _addresses;
        private readonly ICustomerAuditLog _audit;
        private readonly ILogger<AdminCustomersController> _logger;

        public AdminCustomersController(ICustomerService customers, CustomerAddressService addresses, ICustomerAuditLog audit,
            ILogger<AdminCustomersController> logger)
        {
            _customers = customers;
            _addresses = addresses;
            _audit = audit;
            _logger = logger;
        }

        /// <param name="q">Mots cherchés dans le nom, l'e-mail, la ville, le code postal ou le téléphone.</param>
        /// <param name="offers">true : inscrits aux e-mails d'offres ; false : non inscrits ; absent : tous.</param>
        /// <param name="sort">recent (défaut), oldest, name, seen (dernière visite).</param>
        [HttpGet]
        [SwaggerResponse(200, "Une page de clients, le nombre trouvé et les chiffres d'ensemble")]
        public async Task<IActionResult> Search([FromQuery] string? q, [FromQuery] bool? offers, [FromQuery] string? sort,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            var result = await _customers.SearchAsync(new CustomerSearch(q, offers, sort ?? "recent", page, pageSize));
            return Ok(new
            {
                items = result.Items.Select(Row),
                found = result.Found,
                page = Math.Max(1, page),
                pageSize = Math.Clamp(pageSize, 1, 200),
                stats = result.Stats,
            });
        }

        [HttpGet("{id:int}")]
        [SwaggerResponse(200, "Fiche complète du client (avec son carnet d'adresses)")]
        [SwaggerResponse(404, "Client introuvable")]
        public async Task<IActionResult> Get(int id)
        {
            var detail = await _customers.GetDetailAsync(id);
            if (detail == null) return NotFound(new { message = "Client introuvable." });
            var c = detail.Customer;
            var favorite = detail.Addresses.DefaultShipping;
            return Ok(new
            {
                customer = Row(c),
                phone = c.Phone,
                // Livraison favorite (compatibilité de lecture) ; le carnet complet est dans « addresses ».
                address = favorite == null ? null : new { line1 = favorite.Line1, line2 = favorite.Line2, postalCode = favorite.PostalCode, city = favorite.City, country = favorite.Country },
                addresses = AddressViews.Book(detail.Addresses, _addresses.ShippingCountries),
                offersEmailUpdatedAt = c.OffersEmailUpdatedAt,
                updatedAt = c.UpdatedAt,
                consents = detail.Consents,
            });
        }

        // ------------------------------------------------------------------ modifications (à la demande du client)

        [HttpPut("{id:int}/contact")]
        [SwaggerResponse(200, "Contact enregistré")]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Client introuvable")]
        public async Task<IActionResult> UpdateContact(int id, [FromBody] CustomerContactRequest request)
        {
            var before = (await _customers.GetDetailAsync(id))?.Customer;
            if (before == null) return NotFound(new { message = "Client introuvable." });

            var first = request.FirstName?.Trim();
            var last = request.LastName?.Trim();
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(last)) return BadRequest(new { message = "Le prénom et le nom sont obligatoires." });
            if (first.Length > 100 || last.Length > 100) return BadRequest(new { message = "Le prénom ou le nom est trop long." });
            if (AddressRules.CheckPhone(request.Phone) is { } phoneError) return BadRequest(new { message = phoneError });

            var updated = await _customers.UpdateContactAsync(id, first, last, request.Phone);
            if (updated == null) return NotFound(new { message = "Client introuvable." });

            var changes = new List<string>();
            if (before.FirstName != updated.FirstName || before.LastName != updated.LastName)
                changes.Add($"Nom : « {Name(before)} » → « {Name(updated)} »");
            if (before.Phone != updated.Phone) changes.Add($"Téléphone : {before.Phone ?? "—"} → {updated.Phone ?? "—"}");
            if (changes.Count > 0) await _audit.RecordAsync(User, updated, "Contact · " + string.Join(" · ", changes), HttpContext.RequestAborted);
            return Ok(new { customer = Row(updated), phone = updated.Phone, updatedAt = updated.UpdatedAt });
        }

        [HttpPut("{id:int}/offers-email")]
        [SwaggerResponse(200, "Consentement changé (journal RGPD, source « admin »)")]
        [SwaggerResponse(400, "Données invalides")]
        [SwaggerResponse(404, "Client introuvable")]
        public async Task<IActionResult> SetOffersEmail(int id, [FromBody] CustomerOffersRequest request)
        {
            if (request.OffersEmail is not bool offers) return BadRequest(new { message = "Indiquez s’il faut inscrire ou désinscrire le client." });
            var before = (await _customers.GetDetailAsync(id))?.Customer;
            if (before == null) return NotFound(new { message = "Client introuvable." });

            var updated = await _customers.SetOffersEmailByIdAsync(id, offers, ConsentSources.Admin);
            if (updated == null) return NotFound(new { message = "Client introuvable." });
            if (before.OffersEmail != offers)
                HttpContext.RequestServices.GetService<Mimiarte.Api.Services.Notifications.TeamNotifications>()?
                    .OffersChanged(updated.FirstName, updated.LastName, updated.Email, offers, $"par l’équipe dans l’admin ({User.Identity?.Name ?? "admin"})", updated.Id);
            if (before.OffersEmail != offers)
                await _audit.RecordAsync(User, updated, offers
                    ? "E-mails d’offres : inscrit à la demande du client"
                    : "E-mails d’offres : désinscrit à la demande du client", HttpContext.RequestAborted);
            return Ok(new { offersEmail = updated.OffersEmail, offersEmailUpdatedAt = updated.OffersEmailUpdatedAt });
        }

        [HttpPut("{id:int}/billing-address")]
        [SwaggerResponse(200, "Adresse de facturation enregistrée : carnet à jour")]
        [SwaggerResponse(400, "Adresse invalide")]
        [SwaggerResponse(404, "Client introuvable")]
        public Task<IActionResult> SetBillingAddress(int id, [FromBody] BillingAddressRequest request)
            => Write(id, () => _addresses.SetBillingAsync(id, request), book => request.SameAsShipping
                ? "Facturation : identique à la livraison favorite"
                : "Facturation : " + (book.Billing == null ? "—" : AddressRules.OneLine(book.Billing)));

        [HttpPost("{id:int}/addresses")]
        [SwaggerResponse(200, "Adresse de livraison ajoutée : carnet à jour")]
        [SwaggerResponse(400, "Adresse invalide ou carnet complet")]
        [SwaggerResponse(404, "Client introuvable")]
        public Task<IActionResult> AddAddress(int id, [FromBody] AddressRequest request)
            => Write(id, () => _addresses.AddShippingAsync(id, request), book =>
            {
                var added = book.Shipping.OrderByDescending(a => a.Id).FirstOrDefault();
                return "Livraison ajoutée : " + (added == null ? "—" : AddressRules.OneLine(added)) + (added?.IsDefault == true ? " (favorite)" : "");
            });

        [HttpPut("{id:int}/addresses/{addressId:int}")]
        [SwaggerResponse(200, "Adresse modifiée : carnet à jour")]
        [SwaggerResponse(404, "Client ou adresse introuvable")]
        public Task<IActionResult> UpdateAddress(int id, int addressId, [FromBody] AddressRequest request)
            => Write(id, () => _addresses.UpdateShippingAsync(id, addressId, request), book =>
            {
                var a = book.Shipping.FirstOrDefault(x => x.Id == addressId);
                return $"Livraison n° {addressId} modifiée : " + (a == null ? "—" : AddressRules.OneLine(a));
            });

        [HttpDelete("{id:int}/addresses/{addressId:int}")]
        [SwaggerResponse(200, "Adresse supprimée : carnet à jour")]
        [SwaggerResponse(404, "Client ou adresse introuvable")]
        public Task<IActionResult> DeleteAddress(int id, int addressId)
            => Write(id, () => _addresses.DeleteShippingAsync(id, addressId), book =>
                $"Livraison n° {addressId} supprimée" + (book.DefaultShipping is { } f ? $" · favorite : n° {f.Id}" : ""));

        [HttpPut("{id:int}/addresses/{addressId:int}/favorite")]
        [SwaggerResponse(200, "Adresse de livraison favorite choisie : carnet à jour")]
        [SwaggerResponse(404, "Client ou adresse introuvable")]
        public Task<IActionResult> SetFavoriteAddress(int id, int addressId)
            => Write(id, () => _addresses.SetFavoriteAsync(id, addressId), _ => $"Livraison favorite : n° {addressId}");

        /// <summary>Écrit dans le carnet, trace la modification et renvoie le carnet à jour.</summary>
        private async Task<IActionResult> Write(int id, Func<Task<OperationResult<CustomerAddressBook>>> action, Func<CustomerAddressBook, string> details)
        {
            try
            {
                var result = await action();
                if (result.Status != OperationStatus.Success)
                    return result.Status == OperationStatus.NotFound ? NotFound(new { message = result.Message }) : BadRequest(new { message = result.Message });

                var customer = (await _customers.GetDetailAsync(id))?.Customer;
                if (customer != null) await _audit.RecordAsync(User, customer, details(result.Value!), HttpContext.RequestAborted);
                return Ok(AddressViews.Book(result.Value!, _addresses.ShippingCountries));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur pendant la modification du carnet du client {CustomerId}.", id);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        private static string Name(Customer c) => $"{c.FirstName} {c.LastName}".Trim();

        private static object Row(Customer c) => new
        {
            id = c.Id,
            userId = c.UserId,   // compte du serveur d'identité (gestes de l'admin : /identity-api/admin/users/{userId})
            email = c.Email,
            emailConfirmed = c.EmailConfirmed,
            firstName = c.FirstName,
            lastName = c.LastName,
            city = c.City,
            country = c.Country,
            offersEmail = c.OffersEmail,
            createdAt = c.CreatedAt,
            lastSeenAt = c.LastSeenAt,
        };
    }
}
