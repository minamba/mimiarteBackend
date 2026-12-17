using Mimiarte.Domain.Repositories;
using Microsoft.Extensions.Options;
using Mimiarte.Api.Pricing;
using Mimiarte.Api.Request;
using Mimiarte.Api.Services.Fulfillment;
using Mimiarte.Api.Utils;
using Mimiarte.Api.ViewModels;
using Mimiarte.Domain.Fulfillment;
using Mimiarte.Domain.Pricing;
using Mimiarte.Domain.Services;

namespace Mimiarte.Api.Builders.impl
{
    public class PricingViewModelBuilder : IPricingViewModelBuilder
    {
        private readonly IArtworkService _artworks;
        private readonly IPricingService _pricing;
        private readonly IFulfillmentProviderResolver _providers;
        private readonly IEnumerable<IFulfillmentPriceSource> _priceSources;
        private readonly IOptionsSnapshot<FulfillmentOptions> _fulfillment;
        private readonly IOptionsSnapshot<PricingOptions> _settings;
        private readonly PriceImportScheduler _scheduler;
        private readonly IFiscalProfileRepository _fiscal;
        private readonly PricingSettingsProvider _provider;
        private readonly ILogger<PricingViewModelBuilder> _logger;

        public PricingViewModelBuilder(IArtworkService artworks, IPricingService pricing, IFulfillmentProviderResolver providers,
            IEnumerable<IFulfillmentPriceSource> priceSources, IOptionsSnapshot<FulfillmentOptions> fulfillment,
            IOptionsSnapshot<PricingOptions> settings, PriceImportScheduler scheduler, IFiscalProfileRepository fiscal, PricingSettingsProvider provider, ILogger<PricingViewModelBuilder> logger)
        {
            _scheduler = scheduler;
            _artworks = artworks;
            _pricing = pricing;
            _providers = providers;
            _priceSources = priceSources;
            _fulfillment = fulfillment;
            _settings = settings;
            _fiscal = fiscal;
            _provider = provider;
            _logger = logger;
        }

        /// <summary>Fournisseur dont on utilise les coûts : celui configuré (même si sa clé manque encore).</summary>
        private string ProviderName => _fulfillment.Value.Provider;

        /// <summary>
        /// Réglages de prix avec le statut fiscal en vigueur : celui choisi dans l'admin s'il existe,
        /// sinon celui de la configuration (Pricing:VatFranchise, Pricing:SocialContributionRate).
        /// </summary>
        /// <summary>Réglages en vigueur : configuration + statut fiscal et repères de marché choisis dans l'admin.</summary>
        private async Task<(PricingOptions Settings, FiscalProfile? Profile)> SettingsAsync()
        {
            var (o, fiscal, _) = await _provider.GetAsync();
            return (o, fiscal);
        }

        /// <summary>Formats témoins affichés sur la page Tarifs pour visualiser la courbe des prix de marché.</summary>
        private static readonly (string Support, string[] Sizes)[] MarketSamples =
        {
            ("papier", new[] { "30.5x20.3", "40x30", "59.4x42", "70x50", "91.4x61", "100x70" }),
            ("toile", new[] { "30x20", "45x30", "60x40", "90x60", "120x80", "150x100" }),
        };

        public async Task<OperationResult<object>> UpdateMarketAsync(MarketProfileRequest request, string? user)
        {
            await _fiscal.AddMarketAsync(new MarketProfile { PaperAnchor = request.PaperAnchor, CanvasAnchor = request.CanvasAnchor, ChangedBy = user });
            _logger.LogInformation("Repères de marché : papier {Paper} €, toile {Canvas} € (par {User}).", request.PaperAnchor, request.CanvasAnchor, user);
            return OperationResult<object>.Ok(await GetAdminAsync());
        }

        private static string StatusOf(PricingSettings s)
            => s.VatFranchise ? FiscalStatuses.Micro : s.SocialContributionRate > 0 ? FiscalStatuses.MicroVat : FiscalStatuses.Company;

        public async Task<OperationResult<object>> UpdateFiscalAsync(FiscalProfileRequest request, string? user)
        {
            if (!FiscalStatuses.All.Contains(request.Status)) return OperationResult<object>.Invalid("Statut inconnu.");
            var company = request.Status == FiscalStatuses.Company;
            if (!company && request.SocialRatePercent <= 0)
                return OperationResult<object>.Invalid("Indiquez le taux de cotisations sociales de la micro-entreprise (ex. 12,3 %).");
            await _fiscal.AddAsync(new FiscalProfile
            {
                Status = request.Status,
                VatFranchise = request.Status == FiscalStatuses.Micro,
                SocialContributionRate = company ? 0 : Math.Round(request.SocialRatePercent / 100m, 4),
                ChangedBy = user,
            });
            _logger.LogInformation("Statut fiscal changé : {Status} ({Rate} %) par {User}.", request.Status, company ? 0 : request.SocialRatePercent, user);
            return OperationResult<object>.Ok(await GetAdminAsync());
        }

        public async Task<OfferViewModel?> GetOfferAsync(string slug)
        {
            var artwork = await _artworks.GetArtworkBySlugAsync(slug);
            if (artwork == null || !artwork.IsPublished) return null;

            var costs = await _pricing.GetCostsAsync(ProviderName);
            var provider = _providers.Get(ProviderName);
            var ratio = artwork.ImageWidth is > 0 && artwork.ImageHeight is > 0 ? (double)artwork.ImageWidth.Value / artwork.ImageHeight.Value : 0;
            var (live, _) = await SettingsAsync();
            var offer = PricingEngine.BuildOffer(artwork.Price, ratio, MimiarteCatalog.Supports, costs, live,
                spec => provider?.Supports(spec) ?? true, PrintPixels(artwork));
            if (costs.Count == 0) _logger.LogWarning("Aucun coût pour le fournisseur {Provider} : importez la grille de tarifs.", ProviderName);
            return ToViewModel(offer);
        }

        public async Task<object> GetAdminAsync()
        {
            var costs = await _pricing.GetCostsAsync(ProviderName);
            var imports = await _pricing.GetImportsAsync(ProviderName, 10);
            var (o, profile, market) = await _provider.GetAsync();
            var history = await _fiscal.GetHistoryAsync(5);
            return new
            {
                provider = ProviderName,
                canImport = _priceSources.Any(s => s.Provider == ProviderName),
                settings = new { coefficient = o.Coefficient, vatRate = o.VatRate, vatFranchise = o.VatFranchise, socialRate = o.SocialContributionRate, country = o.Country },
                market = new
                {
                    paperAnchor = o.MarketAnchors.GetValueOrDefault("papier"),
                    canvasAnchor = o.MarketAnchors.GetValueOrDefault("toile"),
                    exponent = o.MarketExponent,
                    source = market == null ? "config" : "admin",
                    changedAt = market?.ChangedAt,
                    levels = o.SuggestedLevels.Select(l => new { l.Label, l.Factor }),
                    samples = MarketSamples.SelectMany(ms => ms.Sizes.Select(z => new
                    {
                        support = ms.Support,
                        size = z.Replace('x', '×').Replace('.', ','),
                        price = PricingEngine.RoundTo9(PricingEngine.MarketPrice(ms.Support, z, o)),
                    })),
                },
                fiscal = new
                {
                    status = profile?.Status ?? StatusOf(o),
                    vatFranchise = o.VatFranchise,
                    socialRate = o.SocialContributionRate,
                    source = profile == null ? "config" : "admin",
                    changedAt = profile?.ChangedAt,
                    history = history.Select(h => new { h.Status, h.VatFranchise, socialRate = h.SocialContributionRate, h.ChangedAt }),
                },
                schedule = new { day = o.ImportDay.ToString(), hour = o.ImportHour, timeZone = o.TimeZone, nextRunUtc = _scheduler.NextRunUtc },
                imports = imports.Select(i => new
                {
                    i.Id, i.Trigger, i.StartedAt, i.FinishedAt, i.Success, i.Added, i.Updated, i.Message,
                }),
                costs = costs.Select(ToViewModel),
            };
        }

        /// <summary>Fichier qui sera imprimé : le fichier HD s'il existe, sinon l'image du site.</summary>
        private static (int, int)? PrintPixels(Domain.Models.Artwork a)
            => a.PrintWidth is > 0 && a.PrintHeight is > 0 ? (a.PrintWidth.Value, a.PrintHeight.Value)
             : a.ImageWidth is > 0 && a.ImageHeight is > 0 ? (a.ImageWidth.Value, a.ImageHeight.Value)
             : null;

        public async Task<object> GetAdviceAsync(double ratio, decimal? price, int? width = null, int? height = null, bool hd = false)
        {
            (int, int)? pixels = width is > 0 && height is > 0 ? (width.Value, height.Value) : null;
            var (settings, _) = await SettingsAsync();
            var costs = await _pricing.GetCostsAsync(ProviderName);
            var provider = _providers.Get(ProviderName);
            bool Supports(PrintSpec spec) => provider?.Supports(spec) ?? true;

            // La version de base ne dépend pas du prix : on la cherche avec un prix fictif.
            var probe = PricingEngine.BuildOffer(100m, ratio, MimiarteCatalog.Supports, costs, settings, Supports, pixels);
            if (probe.Reference == null)
                return new { available = false, message = costs.Count == 0
                    ? "La grille de coûts est vide : lancez « Mettre à jour maintenant » dans Tarifs."
                    : pixels != null && PricingEngine.BuildOffer(100m, ratio, MimiarteCatalog.Supports, costs, settings, Supports).Reference != null
                        ? "La résolution de l'image est trop faible pour le plus petit format : ajoutez le fichier d'impression HD."
                        : "Aucun format du fournisseur n'est à 3 % ou moins des proportions de cette image : aucun format ne sera proposé à la vente." };

            // Plus grand format imprimable avec ce fichier (tous supports confondus).
            var biggest = probe.Supports.SelectMany(s => s.Sizes).OrderByDescending(z => z.WidthMm * z.HeightMm).FirstOrDefault();
            var resolution = pixels == null ? null : new
            {
                source = hd ? "hd" : "web",
                width = pixels.Value.Item1,
                height = pixels.Value.Item2,
                minPpi = settings.MinPpi,
                maxSize = biggest == null ? null : $"{biggest.WidthMm / 10m:0.#} × {biggest.HeightMm / 10m:0.#} cm",
            };

            var reference = probe.Reference;
            var refSupport = probe.Supports.First(s => s.Code == reference.Support);
            var refSize = refSupport.Sizes.First(z => z.Code == reference.Size);
            var refFrame = refSupport.Frames.First(f => f.Code == reference.Frame);
            // Même ligne de coût que le moteur : papier toujours encadré, toile « aucun » = toile nue (sans cadre).
            var refFramed = MimiarteCatalog.Supports.First(c => c.Code == reference.Support).AlwaysFramed || reference.Frame != "aucun";
            var refRow = costs.FirstOrDefault(c => c.Key == PrintCost.PrintCostKey(reference.Support, reference.Size, refFramed))
                ?? costs.First(c => c.Support == reference.Support && c.Size == reference.Size);
            var refCost = reference.CostCents;

            object Margin(decimal p, int cost)
            {
                return new
                {
                    price = p,
                    cost = Math.Round(PricingEngine.CostPaid(cost, settings), 2),
                    margin = PricingEngine.Margin(p, cost, settings),
                    rate = PricingEngine.MarginRate(p, cost, settings),
                };
            }

            var suggestions = settings.SuggestedLevels.Select(sl =>
            {
                var p = PricingEngine.SuggestBasePrice(reference, sl.Factor, settings);
                return new { label = sl.Label, factor = sl.Factor, details = Margin(p, refCost) };
            }).ToList();

            object? current = null;
            if (price is > 0)
            {
                var offer = PricingEngine.BuildOffer(price, ratio, MimiarteCatalog.Supports, costs, settings, Supports, pixels);
                // Une ligne par support et par format, avec le premier cadre (le prix ne dépend pas de la couleur).
                var rows = offer.Supports.SelectMany(s => s.Sizes.Select(z =>
                {
                    var bare = offer.Prices.FirstOrDefault(p => p.Support == s.Code && p.Size == z.Code && p.Frame == s.Frames[0].Code && p.Mat == null);
                    var framed = s.Code == "toile"
                        ? offer.Prices.FirstOrDefault(p => p.Support == s.Code && p.Size == z.Code && p.Frame != "aucun" && p.Mat == null)
                        : null;
                    return new { support = s.Label, size = $"{z.WidthMm / 10m:0.#} × {z.HeightMm / 10m:0.#} cm", bare, framed };
                })).Where(r => r.bare != null || r.framed != null).ToList();

                var all = offer.Prices.Where(p => p.Mat == null).ToList();
                var margins = all.Select(p => (m: PricingEngine.Margin(p.Price, p.CostCents, settings), r: PricingEngine.MarginRate(p.Price, p.CostCents, settings))).ToList();
                current = new
                {
                    reference = Margin(price.Value, refCost),
                    minRate = margins.Count == 0 ? 0 : margins.Min(x => x.r),
                    maxRate = margins.Count == 0 ? 0 : margins.Max(x => x.r),
                    maxMargin = margins.Count == 0 ? 0 : margins.Max(x => x.m),
                    rows = rows.Select(r => new
                    {
                        r.support, r.size,
                        bare = r.bare == null ? null : Margin(r.bare.Price, r.bare.CostCents),
                        framed = r.framed == null ? null : Margin(r.framed.Price, r.framed.CostCents),
                    }),
                };
            }

            return new
            {
                available = true,
                reference = new
                {
                    support = refSupport.Label,
                    size = $"{refSize.WidthMm / 10m:0.#} × {refSize.HeightMm / 10m:0.#} cm",
                    frame = refFrame.Label,
                    production = refRow.CostCents / 100m,
                    shipping = refRow.ShippingCents / 100m,
                    cost = refCost / 100m,                                             // HT
                    costPaid = Math.Round(PricingEngine.CostPaid(refCost, settings), 2),   // réellement payé (TTC en franchise)
                },
                suggestions,
                current,
                resolution,
                assumptions = new
            {
                vatRate = settings.VatRate, vatFranchise = settings.VatFranchise, socialRate = settings.SocialContributionRate,
                feePercent = settings.PaymentFeePercent, feeFixed = settings.PaymentFeeFixed,
            },
            };
        }

        public async Task<OperationResult<object>> ImportAsync(CancellationToken ct = default)
        {
            var source = _priceSources.FirstOrDefault(s => s.Provider == ProviderName);
            if (source == null)
                return OperationResult<object>.Invalid($"Le fournisseur « {ProviderName} » ne publie pas de grille : saisissez les coûts à la main.");

            var result = await _pricing.ImportAsync(source, _settings.Value.Country, PriceImportTriggers.Manual, ct);
            _logger.LogInformation("Import manuel des tarifs {Provider} : {Success} ({Added} ajoutés, {Updated} modifiés).",
                ProviderName, result.Success ? "réussi" : "échoué", result.Added, result.Updated);
            return result.Success
                ? OperationResult<object>.Ok(new { result.Added, result.Updated, result.Message })
                : OperationResult<object>.Invalid($"Mise à jour impossible : {result.Message}");
        }

        public async Task<OperationResult<PrintCostViewModel>> UpdateCostAsync(int id, PrintCostRequest request)
        {
            static int Cents(decimal euros) => (int)Math.Round(euros * 100);
            var updated = await _pricing.UpdateCostAsync(id, Cents(request.Cost), Cents(request.Shipping), Cents(request.Mat));
            return updated == null
                ? OperationResult<PrintCostViewModel>.NotFound("Ligne de tarif introuvable.")
                : OperationResult<PrintCostViewModel>.Ok(ToViewModel(updated));
        }

        private static OfferViewModel ToViewModel(ArtworkOffer offer) => new()
        {
            FreeShipping = offer.FreeShipping,
            Supports = offer.Supports.Select(s => new OfferSupportViewModel
            {
                Code = s.Code,
                Label = s.Label,
                Description = s.Description,
                Sizes = s.Sizes.Select(z => new OfferSizeViewModel
                {
                    Code = z.Code, WidthCm = z.WidthMm / 10m, HeightCm = z.HeightMm / 10m, Exact = z.Exact, MatAllowed = z.MatAllowed,
                }).ToList(),
                Frames = s.Frames.Select(f => new OfferChoiceViewModel { Code = f.Code, Label = f.Label }).ToList(),
                Mats = s.Mats.Select(m => new OfferChoiceViewModel { Code = m.Code, Label = m.Label }).ToList(),
            }).ToList(),
            Prices = offer.Prices.Select(ToViewModel).ToList(),
            Reference = offer.Reference == null ? null : ToViewModel(offer.Reference),
        };

        private static OfferPriceViewModel ToViewModel(OfferPrice p)
            => new() { Support = p.Support, Size = p.Size, Frame = p.Frame, Mat = p.Mat, Price = p.Price };

        private static PrintCostViewModel ToViewModel(PrintCost c) => new()
        {
            Id = c.Id, Support = c.Support, Size = c.Size, Framed = c.Framed,
            Cost = c.CostCents / 100m, Shipping = c.ShippingCents / 100m, Mat = c.MatCents / 100m,
            Source = c.Source, UpdatedAt = c.UpdatedAt,
        };
    }
}
