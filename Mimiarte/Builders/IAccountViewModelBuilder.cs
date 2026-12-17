using Mimiarte.Api.Request;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Models;

namespace Mimiarte.Api.Builders
{
    public interface IAccountViewModelBuilder
    {
        Task<AccountViewModel> GetAccountAsync(CustomerIdentity identity);
        Task<OperationResult<AccountViewModel>> UpdateProfileAsync(CustomerIdentity identity, AccountProfileRequest request);
        Task<OperationResult<AccountViewModel>> UpdatePreferencesAsync(CustomerIdentity identity, AccountPreferencesRequest request);
    }
}
