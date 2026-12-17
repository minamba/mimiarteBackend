using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using ConsentSources = Mimiarte.Domain.Models.ConsentSources;
using ConsentTypes = Mimiarte.Domain.Models.ConsentTypes;
using CustomerIdentity = Mimiarte.Domain.Models.CustomerIdentity;
using Mimiarte.Domain.Repositories;
using Npgsql;
using CustomerModel = Mimiarte.Domain.Models.Customer;
using AddressModel = Mimiarte.Domain.Models.CustomerAddress;
using AddressBook = Mimiarte.Domain.Models.CustomerAddressBook;
using AddressBookResult = Mimiarte.Domain.Models.AddressBookResult;
using AddressKinds = Mimiarte.Domain.Models.AddressKinds;
using AddressRules = Mimiarte.Domain.Models.AddressRules;

namespace Mimiarte.Dal.Repositories
{
    public class CustomerRepository : ICustomerRepository
    {
        /// <summary>« Dernière visite » réécrite au plus une fois par période (évite une écriture à chaque appel).</summary>
        private static readonly TimeSpan LastSeenResolution = TimeSpan.FromMinutes(10);

        private readonly MimiarteDatabaseContext _context;

        public CustomerRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        public async Task<CustomerModel> SyncAsync(CustomerIdentity identity)
        {
            var now = DateTime.UtcNow;
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == identity.UserId);

            if (entity == null)
            {
                entity = new Customer
                {
                    UserId = identity.UserId,
                    Email = identity.Email,
                    EmailConfirmed = identity.EmailVerified,
                    FirstName = Clean(identity.FirstName, 100),
                    LastName = Clean(identity.LastName, 100),
                    ResidenceCountry = Clean(identity.Country, 2),
                    CreatedAt = now,
                    LastSeenAt = now,
                };

                // Case « recevoir les offres » cochée à l'inscription : premier enregistrement du journal.
                if (identity.OffersOptInAt is { } optIn)
                {
                    entity.OffersEmail = true;
                    entity.OffersEmailUpdatedAt = optIn;
                    entity.Consents.Add(new CustomerConsent
                    {
                        Type = ConsentTypes.OffersEmail,
                        Granted = true,
                        Source = ConsentSources.Signup,
                        CreatedAt = optIn,
                    });
                }

                _context.Customers.Add(entity);
                try
                {
                    await _context.SaveChangesAsync();
                    return ToModel(entity);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    // Deux premiers appels simultanés : l'autre a créé la fiche, on la relit.
                    _context.ChangeTracker.Clear();
                    entity = await _context.Customers.FirstAsync(c => c.UserId == identity.UserId);
                }
            }

            var changed = false;
            if (!string.IsNullOrWhiteSpace(identity.Email) && entity.Email != identity.Email)
            {
                entity.Email = identity.Email;
                changed = true;
            }
            if (entity.EmailConfirmed != identity.EmailVerified)
            {
                entity.EmailConfirmed = identity.EmailVerified;
                changed = true;
            }
            // Pays choisi à l'inscription : repris une fois, si la fiche n'en a pas (ensuite, c'est « Mes informations » qui fait foi).
            if (string.IsNullOrWhiteSpace(entity.ResidenceCountry) && !string.IsNullOrWhiteSpace(identity.Country))
            {
                entity.ResidenceCountry = Clean(identity.Country, 2);
                changed = true;
            }
            if (entity.LastSeenAt == null || now - entity.LastSeenAt.Value > LastSeenResolution)
            {
                entity.LastSeenAt = now;
                changed = true;
            }
            if (changed) await _context.SaveChangesAsync();

            return ToModel(entity);
        }

        public async Task<CustomerModel?> UpdateProfileAsync(string userId, CustomerModel profile)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
            if (entity == null) return null;
            return await SaveContactAsync(entity, profile.FirstName, profile.LastName, profile.Phone, profile.ResidenceCountry);
        }

        public async Task<CustomerModel?> UpdateContactAsync(int customerId, string? firstName, string? lastName, string? phone)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (entity == null) return null;
            return await SaveContactAsync(entity, firstName, lastName, phone);
        }

        /// <param name="country">Pays du client ; null = inchangé (fiche modifiée par l'admin sans pays).</param>
        private async Task<CustomerModel> SaveContactAsync(Customer entity, string? firstName, string? lastName, string? phone, string? country = null)
        {
            if (!string.IsNullOrWhiteSpace(country)) entity.ResidenceCountry = Clean(country, 2);
            entity.FirstName = Clean(firstName, 100);
            entity.LastName = Clean(lastName, 100);
            entity.Phone = Clean(phone, 30);
            entity.UpdatedAt = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return ToModel(entity);
        }

        public async Task<CustomerModel?> SetOffersEmailAsync(string userId, bool offersEmail, string source)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
            return entity == null ? null : await SaveOffersEmailAsync(entity, offersEmail, source);
        }

        public async Task<CustomerModel?> SetOffersEmailByIdAsync(int customerId, bool offersEmail, string source)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            return entity == null ? null : await SaveOffersEmailAsync(entity, offersEmail, source);
        }

        private async Task<CustomerModel> SaveOffersEmailAsync(Customer entity, bool offersEmail, string source)
        {
            if (entity.OffersEmail == offersEmail) return ToModel(entity);

            var now = DateTime.UtcNow;
            entity.OffersEmail = offersEmail;
            entity.OffersEmailUpdatedAt = now;
            entity.UpdatedAt = now;
            _context.CustomerConsents.Add(new CustomerConsent
            {
                CustomerId = entity.Id,
                Type = ConsentTypes.OffersEmail,
                Granted = offersEmail,
                Source = source,
                CreatedAt = now,
            });

            await _context.SaveChangesAsync();
            return ToModel(entity);
        }

        public async Task<Mimiarte.Domain.Models.CustomerPage> SearchAsync(Mimiarte.Domain.Models.CustomerSearch search)
        {
            var now = DateTime.UtcNow;
            var since = now.AddDays(-30);
            var all = _context.Customers.AsNoTracking();
            var stats = new Mimiarte.Domain.Models.CustomerStats(
                await all.CountAsync(),
                await all.CountAsync(c => c.OffersEmail),
                await all.CountAsync(c => c.EmailConfirmed),
                await all.CountAsync(c => c.CreatedAt >= since),
                await all.CountAsync(c => c.LastSeenAt >= since));

            var query = all;
            var q = search.Query?.Trim();
            if (!string.IsNullOrEmpty(q))
            {
                // Chaque mot doit se retrouver quelque part (prénom, nom, e-mail, ville, code postal, téléphone).
                foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
                {
                    var like = "%" + word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                    query = query.Where(c =>
                        EF.Functions.ILike(c.Email, like) ||
                        EF.Functions.ILike(c.FirstName ?? "", like) ||
                        EF.Functions.ILike(c.LastName ?? "", like) ||
                        EF.Functions.ILike(c.Phone ?? "", like) ||
                        c.Addresses.Any(a => EF.Functions.ILike(a.City, like) || EF.Functions.ILike(a.PostalCode, like)));
                }
            }
            if (search.OffersEmail is bool offers) query = query.Where(c => c.OffersEmail == offers);

            query = search.Sort switch
            {
                "name" => query.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).ThenBy(c => c.Email),
                "seen" => query.OrderByDescending(c => c.LastSeenAt ?? c.CreatedAt),
                "oldest" => query.OrderBy(c => c.CreatedAt),
                _ => query.OrderByDescending(c => c.CreatedAt),
            };

            var found = await query.CountAsync();
            var size = Math.Clamp(search.PageSize, 1, 200);
            var page = Math.Max(1, search.Page);
            var items = await query.Skip((page - 1) * size).Take(size)
                .Include(c => c.Addresses.Where(a => a.Kind == AddressKinds.Shipping && a.IsDefault))
                .ToListAsync();
            return new Mimiarte.Domain.Models.CustomerPage(items.Select(ToModel).ToList(), found, stats);
        }

        public async Task<Mimiarte.Domain.Models.CustomerDetail?> GetDetailAsync(int id)
        {
            var entity = await _context.Customers.AsNoTracking()
                .Include(c => c.Consents)
                .Include(c => c.Addresses)
                .AsSplitQuery()
                .FirstOrDefaultAsync(c => c.Id == id);
            if (entity == null) return null;
            var consents = entity.Consents
                .OrderByDescending(c => c.CreatedAt)
                .Select(c => new Mimiarte.Domain.Models.CustomerConsentEntry(c.Type, c.Granted, c.Source, c.CreatedAt))
                .ToList();
            return new Mimiarte.Domain.Models.CustomerDetail(ToModel(entity), consents, ToBook(entity, entity.Addresses));
        }

        // ================================================================== carnet d'adresses

        public async Task<AddressBook?> GetAddressBookAsync(int customerId)
        {
            var customer = await _context.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId);
            return customer == null ? null : await LoadBookAsync(customer);
        }

        public async Task<AddressModel?> GetShippingAddressAsync(int customerId, int addressId)
        {
            var entity = await _context.CustomerAddresses.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == addressId && a.CustomerId == customerId && a.Kind == AddressKinds.Shipping);
            return entity == null ? null : ToModel(entity);
        }

        public async Task<AddressBookResult> AddShippingAddressAsync(int customerId, AddressModel address, bool makeDefault)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer == null) return AddressBookResult.Missing("Client introuvable.");

            var shipping = await ShippingQuery(customerId).ToListAsync();
            if (shipping.Count >= AddressRules.MaxShippingAddresses)
                return AddressBookResult.Invalid($"Le carnet compte déjà {AddressRules.MaxShippingAddresses} adresses de livraison : supprimez-en une pour en ajouter une autre.");

            var now = DateTime.UtcNow;
            var entity = new CustomerAddress { CustomerId = customerId, Kind = AddressKinds.Shipping, CreatedAt = now };
            Copy(address, entity);
            // La première adresse du carnet devient la favorite ; sinon seulement si c'est demandé.
            var isDefault = makeDefault || !shipping.Any(a => a.IsDefault);

            return await SaveBookAsync(customer, async () =>
            {
                if (isDefault) await ClearDefaultAsync(shipping, null);
                entity.IsDefault = isDefault;
                _context.CustomerAddresses.Add(entity);
                await _context.SaveChangesAsync();
            });
        }

        public async Task<AddressBookResult> UpdateShippingAddressAsync(int customerId, int addressId, AddressModel address, bool makeDefault)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer == null) return AddressBookResult.Missing("Client introuvable.");
            var shipping = await ShippingQuery(customerId).ToListAsync();
            var entity = shipping.FirstOrDefault(a => a.Id == addressId);
            if (entity == null) return AddressBookResult.Missing("Adresse introuvable dans ce carnet.");

            return await SaveBookAsync(customer, async () =>
            {
                if (makeDefault && !entity.IsDefault)
                {
                    await ClearDefaultAsync(shipping, entity.Id);
                    entity.IsDefault = true;
                }
                Copy(address, entity);
                entity.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            });
        }

        public async Task<AddressBookResult> DeleteShippingAddressAsync(int customerId, int addressId)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer == null) return AddressBookResult.Missing("Client introuvable.");
            var shipping = await ShippingQuery(customerId).ToListAsync();
            var entity = shipping.FirstOrDefault(a => a.Id == addressId);
            if (entity == null) return AddressBookResult.Missing("Adresse introuvable dans ce carnet.");

            return await SaveBookAsync(customer, async () =>
            {
                _context.CustomerAddresses.Remove(entity);
                await _context.SaveChangesAsync();

                // La favorite est supprimée : la plus récente des autres prend sa place.
                if (entity.IsDefault)
                {
                    var remaining = shipping.Where(a => a.Id != entity.Id).ToList();
                    var nextId = AddressRules.NextDefault(remaining.Select(ToModel))?.Id;
                    var next = remaining.FirstOrDefault(a => a.Id == nextId);
                    if (next != null)
                    {
                        next.IsDefault = true;
                        next.UpdatedAt = DateTime.UtcNow;
                        await _context.SaveChangesAsync();
                    }
                }
            });
        }

        public async Task<AddressBookResult> SetDefaultShippingAddressAsync(int customerId, int addressId)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer == null) return AddressBookResult.Missing("Client introuvable.");
            var shipping = await ShippingQuery(customerId).ToListAsync();
            var entity = shipping.FirstOrDefault(a => a.Id == addressId);
            if (entity == null) return AddressBookResult.Missing("Adresse introuvable dans ce carnet.");
            if (entity.IsDefault) return AddressBookResult.Ok(await LoadBookAsync(customer));

            return await SaveBookAsync(customer, async () =>
            {
                await ClearDefaultAsync(shipping, entity.Id);
                entity.IsDefault = true;
                entity.UpdatedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync();
            });
        }

        public async Task<AddressBookResult> SetBillingAddressAsync(int customerId, AddressModel? billing, bool sameAsShipping)
        {
            var customer = await _context.Customers.FirstOrDefaultAsync(c => c.Id == customerId);
            if (customer == null) return AddressBookResult.Missing("Client introuvable.");
            var entity = await _context.CustomerAddresses
                .FirstOrDefaultAsync(a => a.CustomerId == customerId && a.Kind == AddressKinds.Billing);
            if (!sameAsShipping && billing == null && entity == null)
                return AddressBookResult.Invalid("Indiquez l’adresse de facturation.");

            return await SaveBookAsync(customer, async () =>
            {
                if (billing != null)
                {
                    if (entity == null)
                    {
                        entity = new CustomerAddress { CustomerId = customerId, Kind = AddressKinds.Billing, CreatedAt = DateTime.UtcNow };
                        _context.CustomerAddresses.Add(entity);
                    }
                    else entity.UpdatedAt = DateTime.UtcNow;
                    Copy(billing, entity);
                    entity.IsDefault = false;
                }
                customer.BillingSameAsShipping = sameAsShipping;
                await _context.SaveChangesAsync();
            });
        }

        private IQueryable<CustomerAddress> ShippingQuery(int customerId)
            => _context.CustomerAddresses.Where(a => a.CustomerId == customerId && a.Kind == AddressKinds.Shipping);

        /// <summary>
        /// Retire la favorite actuelle AVANT d'en désigner une autre (enregistré tout de suite) : l'index unique partiel
        /// refuserait deux favorites, même un instant, au sein d'un même enregistrement.
        /// </summary>
        private async Task ClearDefaultAsync(IEnumerable<CustomerAddress> shipping, int? keepId)
        {
            var changed = false;
            foreach (var a in shipping.Where(a => a.IsDefault && a.Id != keepId))
            {
                a.IsDefault = false;
                a.UpdatedAt = DateTime.UtcNow;
                changed = true;
            }
            if (changed) await _context.SaveChangesAsync();
        }

        /// <summary>Écrit dans une transaction (la favorite ne change jamais à moitié), date la fiche, relit le carnet.</summary>
        private async Task<AddressBookResult> SaveBookAsync(Customer customer, Func<Task> write)
        {
            await using var tx = await _context.Database.BeginTransactionAsync();
            try
            {
                customer.UpdatedAt = DateTime.UtcNow;
                await write();
                await _context.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Deux modifications simultanées du même carnet : l'index unique a protégé la règle « une seule favorite ».
                await tx.RollbackAsync();
                _context.ChangeTracker.Clear();
                return AddressBookResult.Invalid("Le carnet d’adresses vient d’être modifié ailleurs : rechargez la page et réessayez.");
            }
            return AddressBookResult.Ok(await LoadBookAsync(customer));
        }

        private async Task<AddressBook> LoadBookAsync(Customer customer)
        {
            var addresses = await _context.CustomerAddresses.AsNoTracking()
                .Where(a => a.CustomerId == customer.Id).ToListAsync();
            return ToBook(customer, addresses);
        }

        private static AddressBook ToBook(Customer customer, IEnumerable<CustomerAddress> addresses)
        {
            var list = addresses.Select(ToModel).ToList();
            return new AddressBook(
                AddressRules.DisplayOrder(list.Where(a => a.Kind == AddressKinds.Shipping)),
                list.FirstOrDefault(a => a.Kind == AddressKinds.Billing),
                customer.BillingSameAsShipping);
        }

        private static void Copy(AddressModel m, CustomerAddress e)
        {
            e.Label = Clean(m.Label, 40);
            e.FirstName = Clean(m.FirstName, 100);
            e.LastName = Clean(m.LastName, 100);
            e.Company = Clean(m.Company, 100);
            e.Line1 = Clean(m.Line1, 200) ?? string.Empty;
            e.Line2 = Clean(m.Line2, 200);
            e.PostalCode = Clean(m.PostalCode, 20)?.ToUpperInvariant() ?? string.Empty;
            e.City = Clean(m.City, 100) ?? string.Empty;
            e.Country = Clean(m.Country, 2)?.ToUpperInvariant() ?? "FR";
            e.Phone = Clean(m.Phone, 30);
        }

        private static AddressModel ToModel(CustomerAddress e) => new()
        {
            Id = e.Id,
            CustomerId = e.CustomerId,
            Kind = e.Kind,
            Label = e.Label,
            FirstName = e.FirstName,
            LastName = e.LastName,
            Company = e.Company,
            Line1 = e.Line1,
            Line2 = e.Line2,
            PostalCode = e.PostalCode,
            City = e.City,
            Country = e.Country,
            Phone = e.Phone,
            IsDefault = e.IsDefault,
            CreatedAt = e.CreatedAt,
            UpdatedAt = e.UpdatedAt,
        };

        public async Task<bool> ApplyPurchaseConsentAsync(string userId, bool refused)
        {
            var entity = await _context.Customers.FirstOrDefaultAsync(c => c.UserId == userId);
            if (entity == null) return false;
            if (refused)
            {
                if (!entity.OffersEmail) return false;
            }
            else
            {
                if (entity.OffersEmail) return false;
                // Déjà désinscrit une fois (espace client, lien d'un e-mail, équipe ou refus à un achat) : on ne réinscrit pas.
                var withdrewBefore = await _context.CustomerConsents.AnyAsync(c =>
                    c.CustomerId == entity.Id && c.Type == ConsentTypes.OffersEmail && !c.Granted);
                if (withdrewBefore) return false;
            }

            var now = DateTime.UtcNow;
            entity.OffersEmail = !refused;
            entity.OffersEmailUpdatedAt = now;
            entity.UpdatedAt = now;
            _context.CustomerConsents.Add(new CustomerConsent
            {
                CustomerId = entity.Id,
                Type = ConsentTypes.OffersEmail,
                Granted = !refused,
                Source = ConsentSources.Purchase,
                CreatedAt = now,
            });
            await _context.SaveChangesAsync();
            return true;
        }

        private static string? Clean(string? value, int max)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var trimmed = value.Trim();
            return trimmed.Length > max ? trimmed[..max] : trimmed;
        }

        private static CustomerModel ToModel(Customer c)
        {
            // Ville et pays affichés : ceux de la livraison favorite, si le carnet a été chargé.
            var favorite = c.Addresses.FirstOrDefault(a => a.Kind == AddressKinds.Shipping && a.IsDefault);
            return new CustomerModel
            {
                Id = c.Id,
                UserId = c.UserId,
                Email = c.Email,
                EmailConfirmed = c.EmailConfirmed,
                FirstName = c.FirstName,
                LastName = c.LastName,
                Phone = c.Phone,
                ResidenceCountry = c.ResidenceCountry,
                City = favorite?.City,
                Country = favorite?.Country,
                BillingSameAsShipping = c.BillingSameAsShipping,
                OffersEmail = c.OffersEmail,
                OffersEmailUpdatedAt = c.OffersEmailUpdatedAt,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
                LastSeenAt = c.LastSeenAt,
            };
        }
    }
}
