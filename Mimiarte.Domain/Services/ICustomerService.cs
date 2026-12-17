using Mimiarte.Domain.Models;

namespace Mimiarte.Domain.Services
{
    public interface ICustomerService
    {
        Task<Customer> SyncAsync(CustomerIdentity identity);
        Task<Customer?> UpdateProfileAsync(string userId, Customer profile);
        Task<Customer?> SetOffersEmailAsync(string userId, bool offersEmail, string source);
        Task<bool> ApplyPurchaseConsentAsync(string userId, bool refused);
        Task<CustomerPage> SearchAsync(CustomerSearch search);
        Task<CustomerDetail?> GetDetailAsync(int id);
        Task<Customer?> UpdateContactAsync(int customerId, string? firstName, string? lastName, string? phone);
        Task<Customer?> SetOffersEmailByIdAsync(int customerId, bool offersEmail, string source);
    }
}
