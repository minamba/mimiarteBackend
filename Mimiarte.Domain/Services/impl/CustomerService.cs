using Mimiarte.Domain.Models;
using Mimiarte.Domain.Repositories;

namespace Mimiarte.Domain.Services.impl
{
    public class CustomerService : ICustomerService
    {
        private readonly ICustomerRepository _customerRepository;

        public CustomerService(ICustomerRepository customerRepository)
        {
            _customerRepository = customerRepository ?? throw new ArgumentNullException(nameof(customerRepository));
        }

        public Task<Customer> SyncAsync(CustomerIdentity identity) => _customerRepository.SyncAsync(identity);

        public Task<Customer?> UpdateProfileAsync(string userId, Customer profile) => _customerRepository.UpdateProfileAsync(userId, profile);

        public Task<Customer?> SetOffersEmailAsync(string userId, bool offersEmail, string source)
            => _customerRepository.SetOffersEmailAsync(userId, offersEmail, source);

        public Task<bool> ApplyPurchaseConsentAsync(string userId, bool refused) => _customerRepository.ApplyPurchaseConsentAsync(userId, refused);

        public Task<CustomerPage> SearchAsync(CustomerSearch search) => _customerRepository.SearchAsync(search);

        public Task<CustomerDetail?> GetDetailAsync(int id) => _customerRepository.GetDetailAsync(id);

        public Task<Customer?> UpdateContactAsync(int customerId, string? firstName, string? lastName, string? phone)
            => _customerRepository.UpdateContactAsync(customerId, firstName, lastName, phone);

        public Task<Customer?> SetOffersEmailByIdAsync(int customerId, bool offersEmail, string source)
            => _customerRepository.SetOffersEmailByIdAsync(customerId, offersEmail, source);
    }
}
