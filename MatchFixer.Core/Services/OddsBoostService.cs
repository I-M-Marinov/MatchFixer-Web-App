using MatchFixer.Common.Enums;
using MatchFixer.Common.GeneralConstants;
using MatchFixer.Core.Contracts;
using MatchFixer.Infrastructure;
using MatchFixer.Infrastructure.Contracts;
using MatchFixer.Infrastructure.Entities;
using Microsoft.EntityFrameworkCore;
using static MatchFixer.Core.Contracts.IMatchEventNotifier;
using static MatchFixer.Common.GeneralConstants.OddsBoostConstants;

namespace MatchFixer.Core.Services
{
	public class OddsBoostService: IOddsBoostService
	{
		private readonly MatchFixerDbContext _dbContext;
		private readonly IMatchEventNotifier _notifier;
		private readonly IUserContextService _userContextService;
		private readonly ITimezoneService _timezoneService;


		public OddsBoostService(MatchFixerDbContext dbContext, IMatchEventNotifier notifier, IUserContextService userContextService, ITimezoneService timezoneService)
		{
			_dbContext = dbContext;
			_notifier = notifier;
			_userContextService = userContextService;
			_timezoneService = timezoneService;
		}

		public async Task<(decimal? home, decimal? draw, decimal? away, OddsBoost? boost)>
			GetEffectiveOddsAsync(Guid matchEventId, decimal? baseHome, decimal? baseDraw, decimal? baseAway, CancellationToken ct = default)
		{
			var now = DateTime.UtcNow;

			// Only Match-Result single-leg boosts affect the 1X2 price. Market-targeted
			// (Over/Under, BTTS, Double Chance) and accumulator boosts are applied elsewhere.
			var boost = await _dbContext.OddsBoosts
				.AsNoTracking()
				.Where(b => b.MatchEventId == matchEventId && b.StartUtc <= now && b.EndUtc > now
						 && b.Market == BettingMarket.MatchResult
						 && b.Application == BoostApplication.SingleLeg)
				.OrderByDescending(b => b.BoostValue)
				.ThenBy(b => b.StartUtc)
				.FirstOrDefaultAsync(ct);

			if (boost is null)
				return (baseHome, baseDraw, baseAway, null);

			// A null Pick boosts the whole 1X2; a set Pick boosts only that one team's price.
			decimal? home = (boost.Pick is null || boost.Pick == MatchPick.Home)
				? Math.Round((decimal)baseHome + boost.BoostValue, 2, MidpointRounding.AwayFromZero) : baseHome;
			decimal? draw = (boost.Pick is null || boost.Pick == MatchPick.Draw)
				? Math.Round((decimal)baseDraw + boost.BoostValue, 2, MidpointRounding.AwayFromZero) : baseDraw;
			decimal? away = (boost.Pick is null || boost.Pick == MatchPick.Away)
				? Math.Round((decimal)baseAway + boost.BoostValue, 2, MidpointRounding.AwayFromZero) : baseAway;

			return (home, draw, away, boost);
		}

		public async Task<OddsBoost?> CreateOddsBoostAsync(
			Guid matchEventId,
			decimal boostValue,
			TimeSpan duration,
			Guid createdByUserId,
			DateTime? startLocal = null,
			decimal? maxStakePerBet = null,
			int? maxUsesPerUser = null,
			string? note = null,
			BettingMarket market = BettingMarket.MatchResult,
			string? selection = null,
			MatchPick? pick = null,
			BoostApplication application = BoostApplication.SingleLeg,
			Guid? autoPromoRuleId = null,
			CancellationToken ct = default)
		{

			// Only resolve the current user when a local start time needs converting.
			// This keeps the method usable from background work (auto-promo sweep), which has no HTTP user.
			DateTime start;
			if (startLocal.HasValue)
			{
				var user = await _userContextService.GetCurrentUserAsync();
				start = _timezoneService.ConvertFromUserTimeToUtc(startLocal.Value, user.TimeZone);
			}
			else
			{
				start = DateTime.UtcNow;
			}

			var end = start.Add(duration);

			// Validate input

			if (boostValue <= 0)
				throw new ArgumentException(BoostValueMustBePositive, nameof(boostValue));
			if (duration <= TimeSpan.Zero)
				throw new ArgumentException(DurationMustBePositive, nameof(duration));

			var match = await _dbContext.MatchEvents
				.AsNoTracking()
				.Include(m => m.HomeTeam)
				.Include(m => m.AwayTeam)
				.FirstOrDefaultAsync(m => m.Id == matchEventId, ct);

			if (match == null)
				throw new InvalidOperationException(MatchEventNotFound);

			// Disallow overlapping active boosts
			var overlapExists = await _dbContext.OddsBoosts
				.AnyAsync(b => b.MatchEventId == matchEventId &&
							   b.IsActive &&
							   b.EndUtc > start &&
							   b.StartUtc < end, ct);

			if (overlapExists)
				throw new InvalidOperationException(OverlappingBoostExists);

			var boost = new OddsBoost
			{
				Id = Guid.NewGuid(),
				MatchEventId = matchEventId,
				StartUtc = start,
				EndUtc = end,
				BoostValue = boostValue,
				MaxStakePerBet = maxStakePerBet,
				MaxUsesPerUser = maxUsesPerUser,
				IsActive = true,
				Market = market,
				Selection = selection,
				Pick = pick,
				Application = application,
				AutoPromoRuleId = autoPromoRuleId,
				CreatedByUserId = createdByUserId,
				Note = note
			};

			await _dbContext.OddsBoosts.AddAsync(boost, ct);
			await _dbContext.SaveChangesAsync(ct);

			var effHome = Math.Round((match.HomeOdds ?? 0m) + boostValue, 2, MidpointRounding.AwayFromZero);
			var effDraw = Math.Round((match.DrawOdds ?? 0m) + boostValue, 2, MidpointRounding.AwayFromZero);
			var effAway = Math.Round((match.AwayOdds ?? 0m) + boostValue, 2, MidpointRounding.AwayFromZero);

			var now = DateTime.UtcNow;

			// Only single-leg Match-Result boosts change the displayed 1X2 odds; market-selection
			// and accumulator boosts must not push a boosted-odds update to the cards.
			var pushes1x2 = market == BettingMarket.MatchResult && application == BoostApplication.SingleLeg;

			if (pushes1x2 && boost.IsActive && start <= now && end > now)
			{
				await _notifier.BroadcastBoostStartedAsync(new BoostRealtimeMessage
				{
					MatchEventId = matchEventId,
					EffectiveHomeOdds = effHome,
					EffectiveDrawOdds = effDraw,
					EffectiveAwayOdds = effAway,
					BoostValue = boostValue,
					StartUtc = DateTime.SpecifyKind(start, DateTimeKind.Utc),
					EndUtc = DateTime.SpecifyKind(end, DateTimeKind.Utc),
					MaxStake = maxStakePerBet,
					MaxUses = maxUsesPerUser,
					Label = string.IsNullOrWhiteSpace(note) ? DefaultBoostLabel : note,
					HomeName = match.HomeTeam.Name,
					AwayName = match.AwayTeam.Name,
					HomeTeamLogo = match.HomeTeam.LogoUrl,
					AwayTeamLogo = match.AwayTeam.LogoUrl,
					NoDraw = match.NoDraw
				}, ct);
			}


			if (pushes1x2 && start <= now && end > now)
			{
				await _notifier.NotifyBoostStartedAsync(
					matchEventId,
					effHome,
					effDraw,
					effAway,
					boostValue,
					startUtc: start,
					boostEndUtc: end,
					maxStake: maxStakePerBet ?? 0m,
					maxUses: maxUsesPerUser ?? 0
				);
			}

			await LogBoostLifecycleAsync(
				matchEventId,
				BoostLifecycleAction.Started,
				createdByUserId,
				boostValue,
				start,
				end
			);

			await _dbContext.SaveChangesAsync(ct);

			return boost;
		}

		public async Task<OddsBoost?> StopOddsBoostAsync(Guid oddsBoostId, Guid stoppedByUserId, CancellationToken ct = default)
		{
			var now = DateTime.UtcNow;

			var boost = await _dbContext.OddsBoosts
				.Include(b => b.MatchEvent)
				.ThenInclude(m => m.HomeTeam)
				.Include(b => b.MatchEvent)
				.ThenInclude(m => m.AwayTeam)
				.FirstOrDefaultAsync(b => b.Id == oddsBoostId, ct);

			if (boost is null)
				throw new InvalidOperationException(BoostNotFound);

			// If already ended, ensure flag is consistent and return
			if (!boost.IsActive || boost.EndUtc <= now)
			{
				if (boost.IsActive)
				{
					boost.IsActive = false;
					boost.EndUtc = now;
					await _dbContext.SaveChangesAsync(ct);
				}

				return boost;
			}

			// Mark ended now
			boost.EndUtc = now;
			boost.IsActive = false;

			await _dbContext.SaveChangesAsync(ct);

			// Notify subscribers
			var match = boost.MatchEvent;
			var baseHome = match?.HomeOdds ?? 0m;
			var baseDraw = match?.DrawOdds ?? 0m;
			var baseAway = match?.AwayOdds ?? 0m;

			var effHome = Math.Round(baseHome, 2, MidpointRounding.AwayFromZero);
			var effDraw = Math.Round(baseDraw, 2, MidpointRounding.AwayFromZero);
			var effAway = Math.Round(baseAway, 2, MidpointRounding.AwayFromZero);

			await _notifier.NotifyMatchEventUpdatedAsync(
				boost.MatchEventId,
				baseHome,
				baseDraw,
				baseAway,
				effectiveHomeOdds: effHome,
				effectiveDrawOdds: effDraw,
				effectiveAwayOdds: effAway,
				activeBoostId: null
			);

			await LogBoostLifecycleAsync(
				boost.MatchEventId,
				BoostLifecycleAction.Stopped,
				stoppedByUserId,
				boost.BoostValue,
				boost.StartUtc,
				now
			);

			await _dbContext.SaveChangesAsync(ct);

			return boost;
		}

		private async Task LogBoostLifecycleAsync(
			Guid matchEventId,
			BoostLifecycleAction action,
			Guid userId,
			decimal boostValue,
			DateTime start,
			DateTime end)
		{
			await _dbContext.MatchEventLogs.AddAsync(new MatchEventLog
			{
				MatchEventId = matchEventId,
				PropertyName = MatchEventLogConstants.OddsBoostProperty,
				OldValue = null,
				NewValue = $"{action.ToString().ToUpperInvariant()} | +{boostValue} | {start:u} → {end:u}",
				ChangedByUserId = userId,
				ChangedAt = DateTime.UtcNow
			});
		}
	}
}
