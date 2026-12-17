using AutoMapper;
using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class AccountViewModelBuilder : IAccountViewModelBuilder
    {
        private readonly IMapper _mapper;
        private readonly ICustomerService _customerService;
        private readonly ILogger<AccountViewModelBuilder> _logger;

        private readonly Mimiarte.Api.Services.Notifications.TeamNotifications? _team;

        public AccountViewModelBuilder(IMapper mapper, ICustomerService customerService, ILogger<AccountViewModelBuilder> logger,
            Mimiarte.Api.Services.Notifications.TeamNotifications? team = null)
        {
            _team = team;   // groupe Telegram « Users » (facultatif pour les tests)
            _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
            _customerService = customerService ?? throw new ArgumentNullException(nameof(customerService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public async Task<AccountViewModel> GetAccountAsync(CustomerIdentity identity)
            => _mapper.Map<AccountViewModel>(await _customerService.SyncAsync(identity));

        public async Task<OperationResult<AccountViewModel>> UpdateProfileAsync(CustomerIdentity identity, AccountProfileRequest request)
        {
            if (!Mimiarte.Security.ResidenceCountries.IsKnown(request.Country))
                return OperationResult<AccountViewModel>.Invalid("Choisissez votre pays dans la liste.");
            await _customerService.SyncAsync(identity);
            var updated = await _customerService.UpdateProfileAsync(identity.UserId, _mapper.Map<Customer>(request));
            return updated == null
                ? OperationResult<AccountViewModel>.NotFound("Compte introuvable.")
                : OperationResult<AccountViewModel>.Ok(_mapper.Map<AccountViewModel>(updated));
        }

        public async Task<OperationResult<AccountViewModel>> UpdatePreferencesAsync(CustomerIdentity identity, AccountPreferencesRequest request)
        {
            var before = await _customerService.SyncAsync(identity);
            var wasSubscribed = before.OffersEmail;
            var updated = await _customerService.SetOffersEmailAsync(identity.UserId, request.OffersEmail!.Value, ConsentSources.Account);
            if (updated == null) return OperationResult<AccountViewModel>.NotFound("Compte introuvable.");
            if (wasSubscribed != updated.OffersEmail)
                _team?.OffersChanged(updated.FirstName, updated.LastName, updated.Email, updated.OffersEmail, "depuis son espace client (Préférences)", updated.Id);

            _logger.LogInformation("Client {CustomerId} : offres par e-mail {State}.", updated.Id, updated.OffersEmail ? "acceptées" : "refusées");
            return OperationResult<AccountViewModel>.Ok(_mapper.Map<AccountViewModel>(updated));
        }
    }
}
