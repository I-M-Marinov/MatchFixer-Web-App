using MatchFixer.Core.Contracts;
using MatchFixer.Infrastructure;
using MatchFixer.Infrastructure.Entities;
using MatchFixer.Infrastructure.Security;
using MatchFixer_Web_App.Areas.Admin.ViewModels.Promos;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace MatchFixer_Web_App.Areas.Admin.Controllers
{
	/// <summary>Admin "Auto Promos" page: threshold rules that auto-activate odds boosts.</summary>
	[Area("Admin")]
	[AdminOnly]
	public class AutoPromoController : Controller
	{
		private readonly IAutoPromoService _promos;
		private readonly IBettingLimitsService _limits;
		private readonly IUserContextService _userContext;
		private readonly MatchFixerDbContext _db;

		public AutoPromoController(
			IAutoPromoService promos,
			IBettingLimitsService limits,
			IUserContextService userContext,
			MatchFixerDbContext db)
		{
			_promos = promos;
			_limits = limits;
			_userContext = userContext;
			_db = db;
		}

		[HttpGet("/admin/promos", Name = "AdminPromos")]
		public async Task<IActionResult> Index(Guid? edit, CancellationToken ct)
			=> View(await BuildVmAsync(edit, ct));

		[HttpPost("/admin/promos/save")]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> Save([Bind(Prefix = "NewRule")] AutoPromoRule rule, CancellationToken ct)
		{
			if (string.IsNullOrWhiteSpace(rule.Name))
			{
				TempData["PromoError"] = "A rule needs a name.";
				return RedirectToRoute("AdminPromos");
			}

			await _promos.UpsertRuleAsync(rule, _userContext.GetUserId(), ct);
			TempData["PromoOk"] = "Rule saved.";
			return RedirectToRoute("AdminPromos");
		}

		[HttpPost("/admin/promos/{id:guid}/toggle")]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> Toggle(Guid id, bool enabled, CancellationToken ct)
		{
			await _promos.SetEnabledAsync(id, enabled, _userContext.GetUserId(), ct);
			return RedirectToRoute("AdminPromos");
		}

		[HttpPost("/admin/promos/{id:guid}/delete")]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
		{
			await _promos.DeleteRuleAsync(id, ct);
			TempData["PromoOk"] = "Rule deleted.";
			return RedirectToRoute("AdminPromos");
		}

		[HttpPost("/admin/promos/settings")]
		[ValidateAntiForgeryToken]
		public async Task<IActionResult> SaveSettings(bool sweepEnabled, int sweepIntervalMinutes, int sweepHorizonHours, CancellationToken ct)
		{
			await _promos.SaveSettingsAsync(sweepEnabled, sweepIntervalMinutes, sweepHorizonHours, _userContext.GetUserId(), ct);
			TempData["PromoOk"] = "Sweep settings saved.";
			return RedirectToRoute("AdminPromos", new { tab = "sweep" });
		}

		private async Task<AutoPromoPageViewModel> BuildVmAsync(Guid? editId, CancellationToken ct)
		{
			var rules = await _promos.GetRulesAsync(ct);
			var activations = await _promos.GetRecentActivationsAsync(25, ct);

			var teams = await _db.Teams
				.AsNoTracking()
				.OrderBy(t => t.Name)
				.Select(t => new TeamOption { Id = t.Id, Name = t.Name })
				.ToListAsync(ct);

			var competitions = await _db.MatchEvents
				.AsNoTracking()
				.Where(e => e.CompetitionName != null && e.CompetitionName != "")
				.Select(e => e.CompetitionName!)
				.Distinct()
				.OrderBy(x => x)
				.ToListAsync(ct);

			var adminIds = rules.Select(r => r.CreatedByUserId)
				.Concat(rules.Where(r => r.UpdatedByUserId.HasValue).Select(r => r.UpdatedByUserId!.Value))
				.Distinct()
				.ToList();

			var names = await _db.Users
				.AsNoTracking()
				.Where(u => adminIds.Contains(u.Id))
				.Select(u => new { u.Id, u.FirstName, u.LastName, u.UserName })
				.ToListAsync(ct);

			return new AutoPromoPageViewModel
			{
				Rules = rules,
				Activations = activations,
				AvailableLeagues = await _limits.GetAvailableLeaguesAsync(ct),
				AvailableCompetitions = competitions,
				Teams = teams,
				Settings = await _promos.GetSettingsAsync(ct),
				AdminNames = names.ToDictionary(
					u => u.Id,
					u => string.IsNullOrWhiteSpace($"{u.FirstName} {u.LastName}".Trim())
						? (u.UserName ?? "an admin")
						: $"{u.FirstName} {u.LastName}".Trim()),
				NewRule = editId.HasValue
					? (rules.FirstOrDefault(r => r.Id == editId.Value) ?? new AutoPromoRule())
					: new AutoPromoRule()
			};
		}
	}
}
