using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mimiarte.Api.Security;
using Mimiarte.Api.Utils;
using Mimiarte.Domain.Promotions;
using Mimiarte.Security;

namespace Mimiarte.Api.Controllers
{
    /// <summary>
    /// Code saisi dans l'admin (dates en UTC). Les dates sont acceptées sous les deux noms (startsAt / startsAtUtc) ;
    /// la liste les rend sous startsAt / endsAt.
    /// </summary>
    public sealed record PromoCodeBody(
        string? Code, string? Description, string? Kind, decimal Value, string? Scope, List<string>? TargetKeys,
        bool Stackable, bool FirstOrderOnly, int? MaxUses, DateTime? StartsAt, DateTime? EndsAt, bool Enabled,
        DateTime? StartsAtUtc = null, DateTime? EndsAtUtc = null, bool ShowInBanner = false, List<string>? BannerLangs = null, bool UnlimitedPerPerson = false);

    /// <summary>
    /// Admin · Codes promo : création, modification, suppression (refusée si le code a servi), utilisations.
    /// Mêmes droits que l'onglet Promotions (rôle Admin + droit « promotions »). Le calcul est dans PromoCodeRules,
    /// appliqué au panier et à la commande par PromoCodeService.
    /// </summary>
    [ApiController]
    [Authorize(Roles = Roles.Admin), RequirePermission(AdminPermissions.Promotions)]
    public class PromoCodesController : Controller
    {
        private readonly IPromoCodeStore _codes;
        private readonly IPromotionStore _promotions;
        private readonly ILogger<PromoCodesController> _logger;
        private readonly TimeProvider _clock;

        public PromoCodesController(IPromoCodeStore codes, IPromotionStore promotions, ILogger<PromoCodesController> logger, TimeProvider? clock = null)
        { _codes = codes; _promotions = promotions; _logger = logger; _clock = clock ?? TimeProvider.System; }

        private DateTime Now => _clock.GetUtcNow().UtcDateTime;
        private string Who => User.Identity?.Name ?? User.FindFirst("email")?.Value ?? "admin";
        private CancellationToken Ct => HttpContext?.RequestAborted ?? CancellationToken.None;

        private static object Error(string code, string? message = null) => new { code, message = message ?? PromoCodeErrors.Message(code) };

        [HttpGet("api/admin/promo-codes")]
        public async Task<IActionResult> List()
        {
            var codes = await _codes.ListAsync(Ct);
            var now = Now;
            var usage = codes.Count == 0 ? new Dictionary<int, PromoCodeUsage>() : await _codes.UsageAsync(codes.Select(c => c.Id).ToList(), now, Ct);
            return Ok(new { codes = codes.Select(c => View(c, usage.GetValueOrDefault(c.Id) ?? PromoCodeUsage.None, now)).ToList() });
        }

        [HttpPost("api/admin/promo-codes")]
        public async Task<IActionResult> Create([FromBody] PromoCodeBody body)
        {
            var code = ToCode(0, body);
            if (PromoCodeRules.Validate(code) is { } invalid) return BadRequest(Error(PromoCodeErrors.Invalid, invalid));
            var saved = await _codes.SaveAsync(code, Ct);
            if (saved == null) return Conflict(Error(PromoCodeErrors.Taken));
            await Log(saved.Id, "creation", Describe(saved));
            ForgetBanner();
            return StatusCode(201, View(saved, PromoCodeUsage.None, Now));
        }

        [HttpPut("api/admin/promo-codes/{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] PromoCodeBody body)
        {
            var previous = await _codes.GetAsync(id, Ct);
            if (previous == null) return NotFound(Error(PromoCodeErrors.NotFound));
            var code = ToCode(id, body) with { CreatedAtUtc = previous.CreatedAtUtc };
            if (PromoCodeRules.Validate(code) is { } invalid) return BadRequest(Error(PromoCodeErrors.Invalid, invalid));
            var saved = await _codes.SaveAsync(code, Ct);
            if (saved == null) return Conflict(Error(PromoCodeErrors.Taken));
            await Log(saved.Id, "modification", Describe(saved));
            ForgetBanner();
            var now = Now;
            var usage = (await _codes.UsageAsync(new[] { id }, now, Ct)).GetValueOrDefault(id) ?? PromoCodeUsage.None;
            return Ok(View(saved, usage, now));
        }

        [HttpDelete("api/admin/promo-codes/{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var code = await _codes.GetAsync(id, Ct);
            if (code == null) return NotFound(Error(PromoCodeErrors.NotFound));
            if (await _codes.HasBeenUsedAsync(id, Now, Ct)) return Conflict(Error(PromoCodeErrors.Used));
            await _codes.DeleteAsync(id, Ct);
            await Log(id, "suppression", Describe(code));
            ForgetBanner();
            return Ok(new { id });
        }

        [HttpGet("api/admin/promo-codes/{id:int}/redemptions")]
        public async Task<IActionResult> Redemptions(int id)
        {
            if (await _codes.GetAsync(id, Ct) == null) return NotFound(Error(PromoCodeErrors.NotFound));
            var items = await _codes.ListRedemptionsAsync(id, Ct);
            return Ok(new
            {
                items = items.Select(r => new
                {
                    orderNumber = r.OrderNumber, email = r.Email, customerName = r.CustomerName,
                    discount = r.DiscountCents / 100m, status = r.Status, at = r.At, flagged = r.Flagged,
                }),
            });
        }

        // ================================================================== outils

        /// <summary>Code depuis la saisie : texte en MAJUSCULES, cibles nettoyées (aucune pour « tout le site »).</summary>
        public static PromoCode ToCode(int id, PromoCodeBody b)
        {
            var scope = (b.Scope ?? PromoCodeScopes.Site).Trim().ToLowerInvariant();
            var keys = scope == PromoCodeScopes.Site ? new List<string>()
                : (b.TargetKeys ?? new()).Select(k => k?.Trim() ?? "").Where(k => k.Length is > 0 and <= 20).Distinct()
                    .Take(PromoCodeRules.MaxTargets).ToList();
            return new PromoCode(id, PromoCodeRules.NormalizeCode(b.Code), string.IsNullOrWhiteSpace(b.Description) ? null : b.Description.Trim(),
                (b.Kind ?? "").Trim().ToLowerInvariant(), b.Value, scope, keys, b.Stackable, b.FirstOrderOnly, b.MaxUses,
                Utc(b.StartsAt ?? b.StartsAtUtc), Utc(b.EndsAt ?? b.EndsAtUtc), b.Enabled,
                ShowInBanner: b.ShowInBanner && scope != PromoCodeScopes.Customers,   // jamais un code réservé à des clients
                BannerLangs: BannerLanguages(b.BannerLangs), UnlimitedPerPerson: b.UnlimitedPerPerson);
        }

        private static readonly string[] SiteLangs = { "fr", "en", "de", "es", "it", "ar", "zh" };

        /// <summary>Langues cochées (connues, sans doublon) ; toutes cochées ou aucune = toutes (liste vide).</summary>
        public static IReadOnlyList<string> BannerLanguages(IEnumerable<string>? langs)
        {
            var list = SiteLangs.Where(l => (langs ?? Array.Empty<string>()).Any(x => string.Equals(x?.Trim(), l, StringComparison.OrdinalIgnoreCase))).ToList();
            return list.Count == SiteLangs.Length ? Array.Empty<string>() : list;
        }

        /// <summary>Ligne de la liste admin (contrat : id, code, …, uses, reserved, status).</summary>
        public static object View(PromoCode c, PromoCodeUsage usage, DateTime nowUtc) => new
        {
            id = c.Id,
            code = c.Code,
            description = c.Description,
            kind = c.Kind,
            value = c.Value,
            scope = c.Scope,
            targetKeys = c.TargetKeys,
            stackable = c.Stackable,
            firstOrderOnly = c.FirstOrderOnly,
            showInBanner = c.ShowInBanner,
            bannerLangs = c.BannerLangs ?? Array.Empty<string>(),
            unlimitedPerPerson = c.UnlimitedPerPerson,
            maxUses = c.MaxUses,
            startsAt = c.StartsAtUtc,
            endsAt = c.EndsAtUtc,
            enabled = c.Enabled,
            uses = usage.Used,
            reserved = usage.Reserved,
            status = PromoCodeRules.Status(c, usage, nowUtc),
        };

        /// <summary>Le bandeau public (gardé 60 s) reprend tout de suite les codes affichés.</summary>
        private void ForgetBanner()
        {
            if (HttpContext?.RequestServices?.GetService(typeof(Microsoft.Extensions.Caching.Memory.IMemoryCache)) is Microsoft.Extensions.Caching.Memory.IMemoryCache cache)
                PromotionsController.ForgetBannerCache(cache);
        }

        private static DateTime? Utc(DateTime? d) => d is null ? null : d.Value.Kind == DateTimeKind.Utc ? d : d.Value.ToUniversalTime();

        private static string Describe(PromoCode c)
            => $"{c.Code} · {(c.Kind == DiscountKinds.Percent ? $"-{c.Value.ToString(CultureInfo.InvariantCulture)} %" : $"-{c.Value.ToString(CultureInfo.InvariantCulture)} €")} · {c.Scope}" +
               (c.TargetKeys.Count > 0 ? $" ({string.Join(", ", c.TargetKeys.Take(10))})" : "") +
               $" · {(c.Stackable ? "cumulable" : "non cumulable")}{(c.FirstOrderOnly ? " · 1re commande" : "")}{(c.UnlimitedPerPerson ? " · plusieurs fois par personne" : "")}" +
               $" · max {(c.MaxUses?.ToString(CultureInfo.InvariantCulture) ?? "illimité")} · {(c.Enabled ? "actif" : "désactivé")}";

        /// <summary>Historique de l'onglet Promotions (qui, quand, quoi) ; une erreur n'annule jamais l'action.</summary>
        private async Task Log(int id, string action, string details)
        {
            try { await _promotions.AddEventAsync(new PromoEvent(DateTime.UtcNow, Who, "code", id, action, details), Ct); }
            catch (Exception ex) { _logger.LogWarning(ex, "Historique des codes promo non enregistré ({Action} {Id}).", action, id); }
        }
    }
}
