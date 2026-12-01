using MatchFixer.Common.Enums;
using MatchFixer.Core.Contracts;
using MatchFixer.Infrastructure;
using MatchFixer.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MatchFixer.Core.Services
{
	/// <summary>
	/// Evaluates enabled <see cref="AutoPromoRule"/>s against a single event and activates
	/// any whose thresholds are met (Phase 1: match odds boosts). Fully guarded so promo
	/// evaluation can never break bet placement.
	/// </summary>
	public class AutoPromoService : IAutoPromoService
	{
		private readonly MatchFixerDbContext _db;
		private readonly IOddsBoostService _boosts;
		private readonly ILogger<AutoPromoService> _logger;

		public AutoPromoService(MatchFixerDbContext db, IOddsBoostService boosts, ILogger<AutoPromoService> logger)
		{
			_db = db;
			_boosts = boosts;
			_logger = logger;
		}

		public async Task EvaluateEventAsync(Guid matchEventId, CancellationToken ct = default)
		{
			try
			{
				var ev = await _db.MatchEvents
					.AsNoTracking()
					.Include(e => e.HomeTeam)
					.Include(e => e.AwayTeam)
					.FirstOrDefaultAsync(e => e.Id == matchEventId, ct);

				if (ev == null || ev.IsCancelled || ev.IsPostponed || ev.Status == MatchStatus.FullTime)
					return;

				var rules = await _db.AutoPromoRules
					.AsNoTracking()
					.Where(r => r.IsEnabled)
					.ToListAsync(ct);

				var inScope = rules.Where(r => RuleMatchesScope(r, ev)).ToList();
				if (inScope.Count == 0)
					return;

				// Activations already recorded for these rules on this event (tracked — the
				// auto-stop pass updates them).
				var ruleIds = inScope.Select(r => r.Id).ToList();
				var activations = await _db.AutoPromoActivations
					.Where(a => a.MatchEventId == matchEventId && ruleIds.Contains(a.RuleId))
					.ToListAsync(ct);

				var firedRuleIds = activations.Select(a => a.RuleId).ToHashSet();
				var candidates = inScope.Where(r => !firedRuleIds.Contains(r.Id)).ToList();

				// Live boosts that could be auto-stopped once the event takes enough action.
				var stoppable = activations
					.Where(a => a.StoppedAtUtc == null && a.CreatedOddsBoostId.HasValue
							 && inScope.Any(r => r.Id == a.RuleId && (r.StopAtTotalStake.HasValue || r.StopAtBetCount.HasValue)))
					.ToList();

				if (candidates.Count == 0 && stoppable.Count == 0)
					return;

				var now = DateTime.UtcNow;

				// Live Match-Result volume on this event (non-tournament), same basis as the insights board.
				var legs = await _db.Bets
					.AsNoTracking()
					.Where(b => b.MatchEventId == matchEventId
							 && b.BetSlip.TournamentEntryId == null
							 && b.Market == BettingMarket.MatchResult)
					.Select(b => b.BetSlip.Amount / b.BetSlip.Bets.Count)
					.ToListAsync(ct);

				var betCount = legs.Count;
				var totalStake = legs.Sum();

				// ── Auto-stop pass: pull boosts whose event has crossed the stop threshold ──
				if (stoppable.Count > 0)
				{
					// "Amounts" = total stake across ALL markets on the event (exposure).
					var allLegs = await _db.Bets
						.AsNoTracking()
						.Where(b => b.MatchEventId == matchEventId && b.BetSlip.TournamentEntryId == null)
						.Select(b => b.BetSlip.Amount / b.BetSlip.Bets.Count)
						.ToListAsync(ct);
					var eventStake = allLegs.Sum();
					var eventBets = allLegs.Count;

					foreach (var a in stoppable)
					{
						var rule = inScope.FirstOrDefault(r => r.Id == a.RuleId);
						if (rule == null) continue;

						var hit = (rule.StopAtTotalStake.HasValue && eventStake >= rule.StopAtTotalStake.Value)
							   || (rule.StopAtBetCount.HasValue && eventBets >= rule.StopAtBetCount.Value);
						if (!hit) continue;

						try
						{
							await _boosts.StopOddsBoostAsync(a.CreatedOddsBoostId!.Value, rule.CreatedByUserId, ct);
							a.StoppedAtUtc = now;
							a.Note = $"{a.Note} · stopped (€{eventStake:0.##} / {eventBets} bets)";
							await _db.SaveChangesAsync(ct);
							_logger.LogInformation("Auto-promo '{Rule}' stopped its boost on event {Event} (amounts threshold).",
								rule.Name, matchEventId);
						}
						catch (Exception ex)
						{
							_logger.LogWarning(ex, "Auto-promo '{Rule}' could not stop its boost on event {Event}.",
								rule.Name, matchEventId);
						}
					}
				}

				foreach (var rule in candidates)
				{
					if (!ConditionsMet(rule, betCount, totalStake, ev.MatchDate, now))
						continue;

					// Phase 1 only activates odds boosts; user rewards are Phase 2.
					if (rule.Kind != PromoKind.MatchOddsBoost || !rule.BoostValue.HasValue || rule.BoostValue <= 0)
						continue;

					var duration = rule.BoostDurationMinutes.HasValue
						? TimeSpan.FromMinutes(rule.BoostDurationMinutes.Value)
						: (ev.MatchDate.HasValue && ev.MatchDate.Value > now
							? ev.MatchDate.Value - now
							: TimeSpan.FromMinutes(30));

					try
					{
						var boost = await _boosts.CreateOddsBoostAsync(
							matchEventId,
							rule.BoostValue.Value,
							duration,
							rule.CreatedByUserId,
							startUtc: null,
							maxStakePerBet: rule.MaxStakePerBet,
							maxUsesPerUser: rule.MaxUsesPerUser,
							note: $"Auto-promo: {rule.Name}",
							market: rule.Market,
							selection: rule.Selection,
							pick: rule.Pick,
							application: rule.Application,
							autoPromoRuleId: rule.Id,
							ct: ct);

						_db.AutoPromoActivations.Add(new AutoPromoActivation
						{
							Id = Guid.NewGuid(),
							RuleId = rule.Id,
							MatchEventId = matchEventId,
							ActivatedAtUtc = now,
							CreatedOddsBoostId = boost?.Id,
							Note = DescribeAction(rule)
						});
						await _db.SaveChangesAsync(ct);

						_logger.LogInformation("Auto-promo '{Rule}' activated on event {Event} (boost {Boost}).",
							rule.Name, matchEventId, boost?.Id);
					}
					catch (Exception ex)
					{
						// e.g. an overlapping boost already exists — skip, allow a later retry.
						_logger.LogWarning(ex, "Auto-promo '{Rule}' could not activate on event {Event}.",
							rule.Name, matchEventId);
					}
				}
			}
			catch (Exception ex)
			{
				// Promo evaluation must never break the caller (bet placement / event change).
				_logger.LogError(ex, "Auto-promo evaluation failed for event {Event}.", matchEventId);
			}
		}

		private static bool RuleMatchesScope(AutoPromoRule r, MatchEvent ev)
		{
			// The League dropdown is populated with both domestic leagues AND competition
			// names (e.g. "UEFA Champions League"), so a League filter must match either a
			// team's league OR the event's competition — otherwise a competition picked in
			// the League box could never match any event.
			if (!string.IsNullOrWhiteSpace(r.LeagueName) &&
				!string.Equals(ev.HomeTeam?.LeagueName, r.LeagueName, StringComparison.OrdinalIgnoreCase) &&
				!string.Equals(ev.AwayTeam?.LeagueName, r.LeagueName, StringComparison.OrdinalIgnoreCase) &&
				!string.Equals(ev.CompetitionName, r.LeagueName, StringComparison.OrdinalIgnoreCase))
				return false;

			if (!string.IsNullOrWhiteSpace(r.CompetitionName) &&
				!string.Equals(ev.CompetitionName, r.CompetitionName, StringComparison.OrdinalIgnoreCase))
				return false;

			if (r.TeamId.HasValue && ev.HomeTeamId != r.TeamId.Value && ev.AwayTeamId != r.TeamId.Value)
				return false;

			return true;
		}

		private static bool ConditionsMet(AutoPromoRule r, int betCount, decimal totalStake, DateTime? kickoffUtc, DateTime now)
		{
			var hasAny = false;
			double? minsToKickoff = kickoffUtc.HasValue ? (kickoffUtc.Value - now).TotalMinutes : (double?)null;

			// Volume
			if (r.MinTotalStake.HasValue) { hasAny = true; if (totalStake < r.MinTotalStake.Value) return false; }
			if (r.MinBetCount.HasValue)   { hasAny = true; if (betCount   < r.MinBetCount.Value)   return false; }

			// Low action (needs a kickoff to reason about the window)
			if (r.LowActionMaxBets.HasValue || r.LowActionMaxStake.HasValue)
			{
				hasAny = true;
				if (minsToKickoff is null || minsToKickoff < 0) return false;
				if (r.LowActionWindowMinutes.HasValue && minsToKickoff > r.LowActionWindowMinutes.Value) return false;
				if (r.LowActionMaxBets.HasValue  && betCount   > r.LowActionMaxBets.Value)  return false;
				if (r.LowActionMaxStake.HasValue && totalStake > r.LowActionMaxStake.Value) return false;
			}

			// Time to kickoff
			if (r.KickoffWithinMinutes.HasValue)
			{
				hasAny = true;
				if (minsToKickoff is null || minsToKickoff > r.KickoffWithinMinutes.Value) return false;
			}
			if (r.KickoffNotBeforeMinutes.HasValue)
			{
				hasAny = true;
				if (minsToKickoff is null || minsToKickoff < r.KickoffNotBeforeMinutes.Value) return false;
			}

			// A rule with no conditions set must not fire on every event.
			return hasAny;
		}

		private static string DescribeAction(AutoPromoRule r)
		{
			var target = r.Market == BettingMarket.MatchResult
				? (r.Pick.HasValue ? r.Pick.Value.ToString() : "1X2")
				: $"{r.Market}/{r.Selection}";
			var scope = r.Application == BoostApplication.Accumulator ? " (multi)" : "";
			return $"+{r.BoostValue} on {target}{scope}";
		}

		// ──────────────────────────── Admin CRUD ────────────────────────────

		public async Task<List<AutoPromoRule>> GetRulesAsync(CancellationToken ct = default)
			=> await _db.AutoPromoRules
				.AsNoTracking()
				.OrderByDescending(r => r.CreatedAtUtc)
				.ToListAsync(ct);

		public async Task UpsertRuleAsync(AutoPromoRule rule, Guid adminUserId, CancellationToken ct = default)
		{
			if (rule.Id == Guid.Empty)
			{
				rule.Id = Guid.NewGuid();
				rule.CreatedByUserId = adminUserId;
				rule.CreatedAtUtc = DateTime.UtcNow;
				await _db.AutoPromoRules.AddAsync(rule, ct);
			}
			else
			{
				var e = await _db.AutoPromoRules.FirstOrDefaultAsync(r => r.Id == rule.Id, ct);
				if (e == null) return;

				e.Name = rule.Name;
				e.IsEnabled = rule.IsEnabled;
				e.LeagueName = rule.LeagueName;
				e.CompetitionName = rule.CompetitionName;
				e.TeamId = rule.TeamId;
				e.MinTotalStake = rule.MinTotalStake;
				e.MinBetCount = rule.MinBetCount;
				e.LowActionMaxBets = rule.LowActionMaxBets;
				e.LowActionMaxStake = rule.LowActionMaxStake;
				e.LowActionWindowMinutes = rule.LowActionWindowMinutes;
				e.KickoffWithinMinutes = rule.KickoffWithinMinutes;
				e.KickoffNotBeforeMinutes = rule.KickoffNotBeforeMinutes;
				e.Kind = rule.Kind;
				e.BoostValue = rule.BoostValue;
				e.Market = rule.Market;
				e.Selection = rule.Selection;
				e.Pick = rule.Pick;
				e.Application = rule.Application;
				e.BoostDurationMinutes = rule.BoostDurationMinutes;
				e.MaxStakePerBet = rule.MaxStakePerBet;
				e.MaxUsesPerUser = rule.MaxUsesPerUser;
				e.StopAtTotalStake = rule.StopAtTotalStake;
				e.StopAtBetCount = rule.StopAtBetCount;
				e.RewardType = rule.RewardType;
				e.RewardAmount = rule.RewardAmount;
				e.RewardPerUserCap = rule.RewardPerUserCap;
				e.UpdatedByUserId = adminUserId;
				e.UpdatedAtUtc = DateTime.UtcNow;
			}

			await _db.SaveChangesAsync(ct);
		}

		public async Task SetEnabledAsync(Guid ruleId, bool enabled, Guid adminUserId, CancellationToken ct = default)
		{
			var e = await _db.AutoPromoRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
			if (e == null) return;

			e.IsEnabled = enabled;
			e.UpdatedByUserId = adminUserId;
			e.UpdatedAtUtc = DateTime.UtcNow;
			await _db.SaveChangesAsync(ct);
		}

		public async Task DeleteRuleAsync(Guid ruleId, CancellationToken ct = default)
		{
			var e = await _db.AutoPromoRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
			if (e == null) return;

			_db.AutoPromoRules.Remove(e); // activations cascade-delete with the rule
			await _db.SaveChangesAsync(ct);
		}

		public async Task<List<AutoPromoActivation>> GetRecentActivationsAsync(int take = 25, CancellationToken ct = default)
			=> await _db.AutoPromoActivations
				.AsNoTracking()
				.Include(a => a.Rule)
				.Include(a => a.MatchEvent).ThenInclude(m => m.HomeTeam)
				.Include(a => a.MatchEvent).ThenInclude(m => m.AwayTeam)
				.OrderByDescending(a => a.ActivatedAtUtc)
				.Take(take)
				.ToListAsync(ct);

		public async Task<AutoPromoSettings> GetSettingsAsync(CancellationToken ct = default)
		{
			var s = await _db.AutoPromoSettings.FirstOrDefaultAsync(ct);
			if (s == null)
			{
				s = new AutoPromoSettings { Id = Guid.NewGuid() };
				_db.AutoPromoSettings.Add(s);
				await _db.SaveChangesAsync(ct);
			}
			return s;
		}

		public async Task SaveSettingsAsync(bool enabled, int intervalMinutes, int horizonHours, Guid adminUserId, CancellationToken ct = default)
		{
			var s = await _db.AutoPromoSettings.FirstOrDefaultAsync(ct);
			if (s == null)
			{
				s = new AutoPromoSettings { Id = Guid.NewGuid() };
				_db.AutoPromoSettings.Add(s);
			}

			s.SweepEnabled = enabled;
			s.SweepIntervalMinutes = Math.Clamp(intervalMinutes, 1, 1440);     // 1 min … 24 h
			s.SweepHorizonHours = Math.Clamp(horizonHours, 1, 24 * 14);        // 1 h … 14 days
			s.UpdatedByUserId = adminUserId;
			s.UpdatedAtUtc = DateTime.UtcNow;
			await _db.SaveChangesAsync(ct);
		}
	}
}
