using Microsoft.EntityFrameworkCore;
using Mimiarte.Dal.Entities;
using Mimiarte.Domain.Repositories;
using OrderAuthors = Mimiarte.Domain.Orders.OrderAuthors;
using OrderNumbers = Mimiarte.Domain.Orders.OrderNumbers;
using OrderPage = Mimiarte.Domain.Orders.OrderPage;
using OrderSearch = Mimiarte.Domain.Orders.OrderSearch;
using OrderStats = Mimiarte.Domain.Orders.OrderStats;
using OrderStatuses = Mimiarte.Domain.Orders.OrderStatuses;
using Npgsql;
using OrderModel = Mimiarte.Domain.Orders.Order;
using OrderItemModel = Mimiarte.Domain.Orders.OrderItem;
using OrderEventModel = Mimiarte.Domain.Orders.OrderEvent;

namespace Mimiarte.Dal.Repositories
{
    public class OrderRepository : IOrderRepository
    {
        private const int NumberAttempts = 8;
        private readonly MimiarteDatabaseContext _context;

        public OrderRepository(MimiarteDatabaseContext context)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
        }

        // ------------------------------------------------------------------ création

        public async Task<OrderModel> CreateAsync(OrderModel order)
        {
            var now = DateTime.UtcNow;
            var entity = ToEntity(order);
            entity.CreatedAt = order.CreatedAt == default ? now : order.CreatedAt;
            entity.Items = order.Items.Select(ToEntity).ToList();
            entity.Events = order.Events.Select(e => ToEntity(e, entity.CreatedAt)).ToList();
            var prefix = OrderNumbers.YearPrefix(entity.CreatedAt.Year);

            // Numéro suivant de l'année ; si une autre commande l'a pris au même instant (index unique), on recommence.
            for (var attempt = 1; ; attempt++)
            {
                var last = await _context.Orders.AsNoTracking()
                    .Where(o => o.Number.StartsWith(prefix))
                    .OrderByDescending(o => o.Number.Length).ThenByDescending(o => o.Number)
                    .Select(o => o.Number)
                    .FirstOrDefaultAsync();
                entity.Number = OrderNumbers.Next(entity.CreatedAt.Year, last == null ? Array.Empty<string>() : new[] { last });

                _context.Orders.Add(entity);
                try
                {
                    await _context.SaveChangesAsync();
                    return ToModel(entity);
                }
                catch (DbUpdateException ex) when (attempt < NumberAttempts
                    && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    _context.Entry(entity).State = EntityState.Detached;
                    foreach (var i in entity.Items) _context.Entry(i).State = EntityState.Detached;
                    foreach (var e in entity.Events) _context.Entry(e).State = EntityState.Detached;
                }
            }
        }

        // ------------------------------------------------------------------ lecture

        private IQueryable<Order> Full() => _context.Orders.AsNoTracking()
            .Include(o => o.Items)
            .Include(o => o.Events)
            .AsSplitQuery();

        public async Task<OrderModel?> GetByIdAsync(int id)
            => Map(await Full().FirstOrDefaultAsync(o => o.Id == id));

        public async Task<OrderModel?> GetByNumberAsync(string number)
        {
            var n = number.Trim().ToUpperInvariant();
            return Map(await Full().FirstOrDefaultAsync(o => o.Number == n));
        }

        public async Task<OrderModel?> GetByTrackingTokenAsync(string token)
            => string.IsNullOrWhiteSpace(token) ? null : Map(await Full().FirstOrDefaultAsync(o => o.TrackingToken == token));

        public async Task<OrderModel?> GetByStripeSessionAsync(string sessionId)
            => Map(await Full().FirstOrDefaultAsync(o => o.StripeSessionId == sessionId));

        public async Task<OrderModel?> GetByProviderOrderAsync(string provider, string providerOrderId)
            => Map(await Full().FirstOrDefaultAsync(o => o.Provider == provider && o.ProviderOrderId == providerOrderId));

        public async Task<IReadOnlyList<OrderModel>> ListForCustomerAsync(string userId, int? customerId, string? confirmedEmail)
        {
            var email = confirmedEmail?.Trim().ToLowerInvariant();
            var list = await Full()
                .Where(o => o.Status != OrderStatuses.PendingPayment || o.UserId == userId)
                .Where(o => o.UserId == userId
                    || (customerId != null && o.CustomerId == customerId)
                    || (email != null && o.Email.ToLower() == email))
                .OrderByDescending(o => o.CreatedAt)
                .Take(200)
                .ToListAsync();
            // Une commande abandonnée au paiement n'intéresse pas le client : on ne garde que celles payées ou en cours.
            return list.Where(o => o.Status != OrderStatuses.PendingPayment).Select(ToModel).ToList();
        }

        public async Task<OrderPage> SearchAsync(OrderSearch search)
        {
            var now = DateTime.UtcNow;
            var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            var all = _context.Orders.AsNoTracking();
            var paid = OrderStatuses.Paid;

            var month = all.Where(o => paid.Contains(o.Status) && o.PaidAt >= monthStart);
            var revenue = await month.SumAsync(o => (long?)o.TotalCents) ?? 0;
            var monthCount = await month.CountAsync();
            var paidAll = all.Where(o => paid.Contains(o.Status));
            var paidCount = await paidAll.CountAsync();
            var paidSum = await paidAll.SumAsync(o => (long?)o.TotalCents) ?? 0;
            var stats = new OrderStats(
                revenue,
                monthCount,
                paidCount == 0 ? 0 : paidSum / paidCount,
                await all.CountAsync(o => o.Status == OrderStatuses.Confirmed || (o.Attention != null && o.Status != OrderStatuses.PendingPayment)),
                await all.CountAsync(o => o.Status == OrderStatuses.Incident),
                await all.CountAsync(o => o.Status != OrderStatuses.PendingPayment));

            var query = all;
            if (search.CustomerId is int customerId)
            {
                // Commandes du client, et celles passées sans compte avec son adresse e-mail confirmée.
                var customer = await _context.Customers.AsNoTracking().Where(c => c.Id == customerId)
                    .Select(c => new { c.UserId, c.Email, c.EmailConfirmed }).FirstOrDefaultAsync();
                var email = customer?.EmailConfirmed == true ? customer.Email.ToLower() : null;
                var userId = customer?.UserId;
                query = query.Where(o => o.CustomerId == customerId || (userId != null && o.UserId == userId) || (email != null && o.Email.ToLower() == email));
            }

            query = search.Status switch
            {
                null or "" => query.Where(o => o.Status != OrderStatuses.PendingPayment),
                "tous" => query,
                "a_traiter" => query.Where(o => o.Status == OrderStatuses.Confirmed || (o.Attention != null && o.Status != OrderStatuses.PendingPayment)),
                "en_cours" => query.Where(o => o.Status == OrderStatuses.Preparation || o.Status == OrderStatuses.Printing || o.Status == OrderStatuses.Shipped),
                _ => query.Where(o => o.Status == search.Status),
            };

            var q = search.Query?.Trim();
            if (!string.IsNullOrEmpty(q))
            {
                foreach (var word in q.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(5))
                {
                    var like = "%" + word.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                    query = query.Where(o =>
                        EF.Functions.ILike(o.Number, like) ||
                        EF.Functions.ILike(o.Email, like) ||
                        EF.Functions.ILike(o.FirstName, like) ||
                        EF.Functions.ILike(o.LastName, like) ||
                        EF.Functions.ILike(o.City, like));
                }
            }

            query = search.Sort switch
            {
                "oldest" => query.OrderBy(o => o.CreatedAt),
                "total" => query.OrderByDescending(o => o.TotalCents).ThenByDescending(o => o.CreatedAt),
                "status" => query.OrderBy(o => o.Status).ThenByDescending(o => o.CreatedAt),
                _ => query.OrderByDescending(o => o.CreatedAt),
            };

            var found = await query.CountAsync();
            var size = Math.Clamp(search.PageSize, 1, 200);
            var page = Math.Max(1, search.Page);
            var items = await query.Include(o => o.Items).AsSplitQuery()
                .Skip((page - 1) * size).Take(size).ToListAsync();
            return new OrderPage(items.Select(ToModel).ToList(), found, stats);
        }

        public async Task<IReadOnlyList<OrderModel>> ListToSyncAsync(DateTime syncedBefore, int max)
        {
            var statuses = OrderStatuses.InProduction;
            var shippedCutoff = DateTime.UtcNow.AddDays(-30);
            var list = await Full()
                // Commandes chez un fabricant automatique, ou colis expédiés avec un numéro de suivi (relus chez le transporteur) ;
                // jamais celles que l'équipe gère à la main.
                .Where(o => statuses.Contains(o.Status) && !o.AutoUpdateLocked
                            && ((o.Provider != null && o.ProviderOrderId != null) || (o.Status == OrderStatuses.Shipped && o.TrackingNumber != null)))
                .Where(o => o.LastSyncAt == null || o.LastSyncAt < syncedBefore)
                // Expédiée depuis plus de 30 jours : on arrête de relire (certains transporteurs ne signalent jamais la livraison ;
                // le lien de suivi du transporteur fait foi). L'admin peut toujours relire ou marquer « Livrée » à la main.
                .Where(o => o.ShippedAt == null || o.ShippedAt > shippedCutoff)
                .OrderBy(o => o.LastSyncAt ?? o.CreatedAt)
                .Take(max)
                .ToListAsync();
            return list.Select(ToModel).ToList();
        }

        // ------------------------------------------------------------------ écriture

        public async Task<bool> DeleteAsync(int id)
        {
            // Lignes, journal et avis : suppression en cascade dans la base.
            return await _context.Orders.Where(o => o.Id == id).ExecuteDeleteAsync() == 1;
        }

        public async Task UpdateAsync(OrderModel order)
        {
            var entity = await _context.Orders.FirstOrDefaultAsync(o => o.Id == order.Id)
                ?? throw new InvalidOperationException($"Commande {order.Id} introuvable.");
            Copy(order, entity);
            entity.UpdatedAt = DateTime.UtcNow;
            var added = new List<(OrderEventModel Model, OrderEvent Entity)>();
            foreach (var e in order.Events.Where(e => e.Id == 0))
            {
                var row = ToEntity(e, entity.UpdatedAt.Value);
                row.OrderId = entity.Id;
                _context.OrderEvents.Add(row);
                added.Add((e, row));
            }
            await _context.SaveChangesAsync();
            // Les nouvelles lignes du journal sont enregistrées : elles ne seront plus ajoutées une seconde fois.
            foreach (var (model, row) in added)
            {
                model.Id = row.Id;
                model.OrderId = entity.Id;
                model.CreatedAt = row.CreatedAt;
            }
        }

        public async Task<bool> TryMarkPaidAsync(int orderId, string? paymentIntentId, DateTime paidAt)
        {
            var rows = await _context.Orders
                .Where(o => o.Id == orderId && o.Status == OrderStatuses.PendingPayment)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(o => o.Status, OrderStatuses.Confirmed)
                    .SetProperty(o => o.PaidAt, paidAt)
                    .SetProperty(o => o.UpdatedAt, paidAt)
                    .SetProperty(o => o.StripePaymentIntentId, o => paymentIntentId ?? o.StripePaymentIntentId));
            return rows == 1;
        }

        public Task<bool> WebhookEventExistsAsync(string source, string eventId)
            => _context.OrderWebhookEvents.AnyAsync(e => e.Source == source && e.EventId == eventId);

        public async Task RecordWebhookEventAsync(string source, string eventId, string? type)
        {
            _context.OrderWebhookEvents.Add(new OrderWebhookEvent
            {
                Source = source,
                EventId = eventId.Length > 255 ? eventId[..255] : eventId,
                Type = type?.Length > 100 ? type[..100] : type,
                ReceivedAt = DateTime.UtcNow,
            });
            try { await _context.SaveChangesAsync(); }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                _context.ChangeTracker.Clear();   // déjà noté par un traitement simultané
            }
        }

        // ------------------------------------------------------------------ conversions

        private static OrderModel? Map(Order? e) => e == null ? null : ToModel(e);

        private static void Copy(OrderModel m, Order e)
        {
            e.CustomerId = m.CustomerId;
            e.UserId = m.UserId;
            e.Email = m.Email;
            e.FirstName = m.FirstName;
            e.LastName = m.LastName;
            e.Phone = m.Phone;
            e.AddressLine1 = m.AddressLine1;
            e.AddressLine2 = m.AddressLine2;
            e.PostalCode = m.PostalCode;
            e.City = m.City;
            e.Country = m.Country;
            e.ShippingFirstName = Cut(m.ShippingFirstName, 100);
            e.ShippingLastName = Cut(m.ShippingLastName, 100);
            e.ShippingCompany = Cut(m.ShippingCompany, 100);
            e.BillingFirstName = Cut(m.BillingFirstName, 100);
            e.BillingLastName = Cut(m.BillingLastName, 100);
            e.BillingCompany = Cut(m.BillingCompany, 100);
            e.BillingAddressLine1 = Cut(m.BillingAddressLine1, 200);
            e.BillingAddressLine2 = Cut(m.BillingAddressLine2, 200);
            e.BillingPostalCode = Cut(m.BillingPostalCode, 20);
            e.BillingCity = Cut(m.BillingCity, 100);
            e.BillingCountry = Cut(m.BillingCountry, 2);
            e.SubtotalCents = m.SubtotalCents;
            e.ShippingCents = m.ShippingCents;
            e.TotalCents = m.TotalCents;
            e.Currency = m.Currency;
            e.VatFranchise = m.VatFranchise;
            e.OffersOptOut = m.OffersOptOut;
            e.Status = m.Status;
            e.TrackingToken = m.TrackingToken;
            e.PaymentMode = m.PaymentMode;
            e.StripeSessionId = m.StripeSessionId;
            e.StripePaymentIntentId = m.StripePaymentIntentId;
            e.Provider = m.Provider;
            e.ProviderOrderId = m.ProviderOrderId;
            e.ProviderStatus = Cut(m.ProviderStatus, 60);
            e.Carrier = Cut(m.Carrier, 100);
            e.TrackingNumber = Cut(m.TrackingNumber, 100);
            e.TrackingUrl = Cut(m.TrackingUrl, 500);
            e.Language = string.IsNullOrWhiteSpace(m.Language) ? "fr" : m.Language;
            e.CarrierStatus = Cut(m.CarrierStatus, 200);
            e.CarrierCheckedAt = m.CarrierCheckedAt;
            e.AutoUpdateLocked = m.AutoUpdateLocked;
            e.PaidAt = m.PaidAt;
            e.SubmittedAt = m.SubmittedAt;
            e.ShippedAt = m.ShippedAt;
            e.DeliveredAt = m.DeliveredAt;
            e.CancelledAt = m.CancelledAt;
            e.RefundedAt = m.RefundedAt;
            e.LastSyncAt = m.LastSyncAt;
            e.InternalNote = Cut(m.InternalNote, 2000);
            e.Attention = Cut(m.Attention, 1000);
            e.PromoCodeId = m.PromoCodeId;
            e.PromoCode = Cut(m.PromoCode, 30);
            e.PromoCodeDiscountCents = m.PromoCodeDiscountCents;
            e.EmailKey = Cut(m.EmailKey, 256);
        }

        private static Order ToEntity(OrderModel m)
        {
            var e = new Order { Number = m.Number };
            Copy(m, e);
            return e;
        }

        private static OrderItem ToEntity(OrderItemModel i) => new()
        {
            ArtworkId = i.ArtworkId,
            ArtworkSlug = i.ArtworkSlug,
            ArtworkTitle = i.ArtworkTitle,
            ArtworkImage = i.ArtworkImage,
            CollectionName = i.CollectionName,
            Support = i.Support,
            Size = i.Size,
            Frame = i.Frame,
            Mat = i.Mat,
            SizeLabel = i.SizeLabel,
            FinishLabel = i.FinishLabel,
            Quantity = i.Quantity,
            UnitPriceCents = i.UnitPriceCents,
            EstimatedCostCents = i.EstimatedCostCents,
            PromoOfferId = i.PromoOfferId,
            PromoName = i.PromoName,
            PromoMention = i.PromoMention,
            PromoDiscountCents = i.PromoDiscountCents,
            CodeDiscountCents = i.CodeDiscountCents,
        };

        private static OrderEvent ToEntity(OrderEventModel e, DateTime fallback) => new()
        {
            CreatedAt = e.CreatedAt == default ? fallback : e.CreatedAt,
            Status = e.Status,
            Message = Cut(e.Message, 2000) ?? string.Empty,
            Author = Cut(e.Author, 256) ?? OrderAuthors.System,
        };

        private static OrderModel ToModel(Order e) => new()
        {
            Id = e.Id,
            Number = e.Number,
            CustomerId = e.CustomerId,
            UserId = e.UserId,
            Email = e.Email,
            FirstName = e.FirstName,
            LastName = e.LastName,
            Phone = e.Phone,
            AddressLine1 = e.AddressLine1,
            AddressLine2 = e.AddressLine2,
            PostalCode = e.PostalCode,
            City = e.City,
            Country = e.Country,
            ShippingFirstName = e.ShippingFirstName,
            ShippingLastName = e.ShippingLastName,
            ShippingCompany = e.ShippingCompany,
            BillingFirstName = e.BillingFirstName,
            BillingLastName = e.BillingLastName,
            BillingCompany = e.BillingCompany,
            BillingAddressLine1 = e.BillingAddressLine1,
            BillingAddressLine2 = e.BillingAddressLine2,
            BillingPostalCode = e.BillingPostalCode,
            BillingCity = e.BillingCity,
            BillingCountry = e.BillingCountry,
            SubtotalCents = e.SubtotalCents,
            ShippingCents = e.ShippingCents,
            TotalCents = e.TotalCents,
            Currency = e.Currency,
            VatFranchise = e.VatFranchise,
            OffersOptOut = e.OffersOptOut,
            Status = e.Status,
            TrackingToken = e.TrackingToken,
            PaymentMode = e.PaymentMode,
            StripeSessionId = e.StripeSessionId,
            StripePaymentIntentId = e.StripePaymentIntentId,
            Provider = e.Provider,
            ProviderOrderId = e.ProviderOrderId,
            ProviderStatus = e.ProviderStatus,
            Carrier = e.Carrier,
            TrackingNumber = e.TrackingNumber,
            TrackingUrl = e.TrackingUrl,
            Language = e.Language,
            CarrierStatus = e.CarrierStatus,
            CarrierCheckedAt = e.CarrierCheckedAt,
            AutoUpdateLocked = e.AutoUpdateLocked,
            CreatedAt = e.CreatedAt,
            PaidAt = e.PaidAt,
            SubmittedAt = e.SubmittedAt,
            ShippedAt = e.ShippedAt,
            DeliveredAt = e.DeliveredAt,
            CancelledAt = e.CancelledAt,
            RefundedAt = e.RefundedAt,
            UpdatedAt = e.UpdatedAt,
            LastSyncAt = e.LastSyncAt,
            InternalNote = e.InternalNote,
            Attention = e.Attention,
            PromoCodeId = e.PromoCodeId,
            PromoCode = e.PromoCode,
            PromoCodeDiscountCents = e.PromoCodeDiscountCents,
            EmailKey = e.EmailKey,
            Items = e.Items.OrderBy(i => i.Id).Select(i => new OrderItemModel
            {
                Id = i.Id,
                OrderId = i.OrderId,
                ArtworkId = i.ArtworkId,
                ArtworkSlug = i.ArtworkSlug,
                ArtworkTitle = i.ArtworkTitle,
                ArtworkImage = i.ArtworkImage,
                CollectionName = i.CollectionName,
                Support = i.Support,
                Size = i.Size,
                Frame = i.Frame,
                Mat = i.Mat,
                SizeLabel = i.SizeLabel,
                FinishLabel = i.FinishLabel,
                Quantity = i.Quantity,
                UnitPriceCents = i.UnitPriceCents,
                EstimatedCostCents = i.EstimatedCostCents,
                PromoOfferId = i.PromoOfferId,
                PromoName = i.PromoName,
                PromoMention = i.PromoMention,
                PromoDiscountCents = i.PromoDiscountCents,
                CodeDiscountCents = i.CodeDiscountCents,
            }).ToList(),
            Events = e.Events.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(x => new OrderEventModel
            {
                Id = x.Id,
                OrderId = x.OrderId,
                CreatedAt = x.CreatedAt,
                Status = x.Status,
                Message = x.Message,
                Author = x.Author,
            }).ToList(),
        };

        private static string? Cut(string? value, int max)
            => value == null ? null : value.Length > max ? value[..max] : value;
    }
}
