using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Builders;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Customers;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;
using Swashbuckle.AspNetCore.Annotations;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Espace client : la fiche du client CONNECTÉ uniquement (identifié par le jeton, jamais par un paramètre).
    /// Le mot de passe et l'e-mail se gèrent sur le serveur d'identité.
    /// </summary>
    [ApiController]
    [Authorize]
    [SwaggerResponse(401, "Non connecté")]
    [Route("api/account")]
    public class AccountController : Controller
    {
        private readonly IAccountViewModelBuilder _accountBuilder;
        private readonly ICustomerService _customers;
        private readonly CustomerAddressService _addresses;
        private readonly ILogger<AccountController> _logger;

        public AccountController(IAccountViewModelBuilder accountBuilder, ICustomerService customers, CustomerAddressService addresses,
            ILogger<AccountController> logger)
        {
            _accountBuilder = accountBuilder ?? throw new ArgumentNullException(nameof(accountBuilder));
            _customers = customers ?? throw new ArgumentNullException(nameof(customers));
            _addresses = addresses ?? throw new ArgumentNullException(nameof(addresses));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        [HttpGet]
        [SwaggerResponse(200, "Fiche du client (créée au premier appel)", typeof(AccountViewModel))]
        public async Task<IActionResult> GetAccount()
        {
            var identity = CurrentIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });

            try
            {
                return Ok(await _accountBuilder.GetAccountAsync(identity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de la lecture de la fiche client.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut]
        [SwaggerResponse(200, "Informations enregistrées", typeof(AccountViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        public async Task<IActionResult> UpdateProfile([FromBody] AccountProfileRequest request)
        {
            var identity = CurrentIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });

            try
            {
                return ToActionResult(await _accountBuilder.UpdateProfileAsync(identity, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de l'enregistrement de la fiche client.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        [HttpPut("preferences")]
        [SwaggerResponse(200, "Préférences enregistrées (changement inscrit au journal des consentements)", typeof(AccountViewModel))]
        [SwaggerResponse(400, "Données invalides")]
        public async Task<IActionResult> UpdatePreferences([FromBody] AccountPreferencesRequest request)
        {
            var identity = CurrentIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });

            try
            {
                return ToActionResult(await _accountBuilder.UpdatePreferencesAsync(identity, request));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur lors de l'enregistrement des préférences.");
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        // ------------------------------------------------------------------ carnet d'adresses (ses adresses seulement)

        [HttpGet("addresses")]
        [SwaggerResponse(200, "Carnet : adresses de livraison (favorite en premier) et adresse de facturation")]
        public Task<IActionResult> GetAddresses() => WithCustomer(id => _addresses.GetAsync(id), "lecture du carnet d'adresses");

        [HttpPost("addresses")]
        [SwaggerResponse(200, "Adresse de livraison ajoutée : carnet à jour")]
        [SwaggerResponse(400, "Adresse invalide ou carnet complet")]
        public Task<IActionResult> AddAddress([FromBody] AddressRequest request)
            => WithCustomer(id => _addresses.AddShippingAsync(id, request), "ajout d'une adresse");

        [HttpPut("addresses/{addressId:int}")]
        [SwaggerResponse(200, "Adresse modifiée : carnet à jour")]
        [SwaggerResponse(404, "Adresse introuvable dans votre carnet")]
        public Task<IActionResult> UpdateAddress(int addressId, [FromBody] AddressRequest request)
            => WithCustomer(id => _addresses.UpdateShippingAsync(id, addressId, request), "modification d'une adresse");

        [HttpDelete("addresses/{addressId:int}")]
        [SwaggerResponse(200, "Adresse supprimée (si c'était la favorite, la plus récente des autres le devient)")]
        [SwaggerResponse(404, "Adresse introuvable dans votre carnet")]
        public Task<IActionResult> DeleteAddress(int addressId)
            => WithCustomer(id => _addresses.DeleteShippingAsync(id, addressId), "suppression d'une adresse");

        [HttpPut("addresses/{addressId:int}/favorite")]
        [SwaggerResponse(200, "Adresse de livraison favorite choisie")]
        [SwaggerResponse(404, "Adresse introuvable dans votre carnet")]
        public Task<IActionResult> SetFavoriteAddress(int addressId)
            => WithCustomer(id => _addresses.SetFavoriteAsync(id, addressId), "choix de l'adresse favorite");

        [HttpPut("billing-address")]
        [SwaggerResponse(200, "Adresse de facturation enregistrée (ou « identique à la livraison favorite »)")]
        [SwaggerResponse(400, "Adresse invalide")]
        public Task<IActionResult> SetBillingAddress([FromBody] BillingAddressRequest request)
            => WithCustomer(id => _addresses.SetBillingAsync(id, request), "enregistrement de l'adresse de facturation");

        /// <summary>Exécute une opération sur le carnet du client connecté (fiche créée au besoin) et renvoie le carnet.</summary>
        private async Task<IActionResult> WithCustomer(Func<int, Task<OperationResult<CustomerAddressBook>>> action, string what)
        {
            var identity = CurrentIdentity();
            if (identity == null) return Unauthorized(new { message = "Session invalide, reconnectez-vous." });
            try
            {
                var customer = await _customers.SyncAsync(identity);
                var result = await action(customer.Id);
                return result.Status == OperationStatus.Success
                    ? Ok(AddressViews.Book(result.Value!, _addresses.ShippingCountries))
                    : ToActionResult(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Erreur pendant : {What}.", what);
                return StatusCode(500, new { message = "Une erreur est survenue, veuillez réessayer." });
            }
        }

        /// <summary>Le client connecté, d'après les claims du jeton d'accès émis par le serveur d'identité.</summary>
        private CustomerIdentity? CurrentIdentity()
        {
            var userId = User.FindFirstValue("sub");
            var email = User.FindFirstValue("email");
            if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(email)) return null;

            var optIn = DateTime.TryParse(User.FindFirstValue("offers_optin"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : (DateTime?)null;

            return new CustomerIdentity(
                userId,
                email,
                string.Equals(User.FindFirstValue("email_verified"), "true", StringComparison.OrdinalIgnoreCase),
                User.FindFirstValue("given_name"),
                User.FindFirstValue("family_name"),
                optIn,
                // Pays choisi à l'inscription (formulaire ou Google) : oublié ici, la fiche était créée sans pays (23/12/2026).
                User.FindFirstValue("country"));
        }

        private IActionResult ToActionResult<T>(OperationResult<T> result) => result.Status switch
        {
            OperationStatus.Success => Ok(result.Value),
            OperationStatus.NotFound => NotFound(new { message = result.Message }),
            OperationStatus.Conflict => Conflict(new { message = result.Message }),
            _ => BadRequest(new { message = result.Message }),
        };
    }
}
