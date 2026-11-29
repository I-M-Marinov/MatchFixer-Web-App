using System.Globalization;
using MatchFixer.Common.Enums;
using MatchFixer.Common.FootballCompetitions;
using MatchFixer.Common.FootballLeagues;
using MatchFixer.Common.VirtualLeagues;
using MatchFixer.Core.Contracts;
using MatchFixer.Core.DTOs.Bets;
using MatchFixer.Core.Helpers;
using MatchFixer.Core.ViewModels.LiveEvents;
using MatchFixer.Infrastructure;
using MatchFixer.Infrastructure.Contracts;
using MatchFixer.Infrastructure.Entities;
using MatchFixer.Infrastructure.Models.FootballAPI;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using static MatchFixer.Common.DerbyLookup.DerbyLookup;
using static MatchFixer.Common.GeneralConstants.CacheKeys;
using static MatchFixer.Common.GeneralConstants.MatchEventConstants;



#nullable disable

namespace MatchFixer.Core.Services
{
	public class MatchEventService : IMatchEventService
	{
		private readonly MatchFixerDbContext _dbContext;
		private readonly IUserContextService _userContextService;
		private readonly IBettingService _bettingService;
		private readonly IMatchEventNotifier _notifier;
		private readonly IOddsBoostService _oddsBoostService;
		private readonly IFootballApiService _footballApiService;
		private readonly ITimezoneService _timezoneService;
		private readonly INotificationService _notificationService;
		private readonly IMemoryCache _cache;
		private readonly IBettingLimitsService _limits;




		public MatchEventService(
			MatchFixerDbContext dbContext,
			IUserContextService userContextService,
			IBettingService bettingService,
			IMatchEventNotifier notifier,
			IOddsBoostService oddsBoostService,
			IFootballApiService footballApiService,
			ITimezoneService timezoneService,
			INotificationService notificationService,
			IMemoryCache cache,
			IBettingLimitsService limits)
		{
			_dbContext = dbContext;
			_userContextService = userContextService;
			_bettingService = bettingService;
			_notifier = notifier;
			_oddsBoostService = oddsBoostService;
			_footballApiService = footballApiService;
			_timezoneService = timezoneService;
			_notificationService = notificationService;
			_cache = cache;
			_limits = limits;
		}

		public async Task<List<LiveEventViewModel>> GetLiveEventsAsync()
		{
			var now = DateTime.UtcNow;
			var user = await _userContextService.GetCurrentUserAsync();

			var events = await _dbContext.MatchEvents
				.Where(e =>
					e.LiveResult == null &&
					e.IsCancelled != true &&
					(
						e.IsPostponed ||
						e.MatchDate > now
					)
				)
				.Include(e => e.HomeTeam)
				.Include(e => e.AwayTeam)
				.Include(e => e.MarketOdds)
				.OrderBy(e => e.IsPostponed)
				.ThenBy(e => e.MatchDate)
				.ToListAsync();

			var result = new List<LiveEventViewModel>();
			var marketSwitches = await _limits.GetMarketSwitchesAsync();

			// Active Match-Result accumulator (multi-only) boosts for these events. These light up
			// the normal boost look on the card (with a "Multi" badge), while single-bet pricing
			// stays at base because GetEffectiveOddsAsync excludes accumulator boosts.
			var boardEventIds = events.Select(e => e.Id).ToList();
			var multiBoosts = (await _dbContext.OddsBoosts
					.AsNoTracking()
					.Where(b => boardEventIds.Contains(b.MatchEventId)
							 && b.IsActive && b.StartUtc <= now && b.EndUtc > now
							 && b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
							 && b.Application == MatchFixer.Common.Enums.BoostApplication.Accumulator)
					.ToListAsync())
				.GroupBy(b => b.MatchEventId)
				.ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.BoostValue).First());

			// Active single-leg boosts on the EXTRA markets (Over/Under, BTTS, Double Chance).
			// These never touch the 1X2 odds — they bump a specific extra-market selection, which
			// we surface on the card back and flag on the card.
			var marketBoostsByEvent = (await _dbContext.OddsBoosts
					.AsNoTracking()
					.Where(b => boardEventIds.Contains(b.MatchEventId)
							 && b.IsActive && b.StartUtc <= now && b.EndUtc > now
							 && b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg
							 && b.Market != MatchFixer.Common.Enums.BettingMarket.MatchResult)
					.Select(b => new { b.MatchEventId, b.Market, b.Selection, b.BoostValue })
					.ToListAsync())
				.GroupBy(b => b.MatchEventId)
				.ToDictionary(g => g.Key, g => g.ToList());

			var favoriteTeamIds = (await _dbContext.UserFavoriteTeams
					.Where(x => x.UserId == user.Id)
					.Select(x => x.TeamId)
					.ToListAsync())
				.ToHashSet();

			var favoriteLeagueNames = (await _dbContext.UserFavoriteLeagues
					.Where(x => x.UserId == user.Id)
					.Select(x => x.LeagueName)
					.ToListAsync())
				.ToHashSet();




			foreach (var e in events)
			{
				var (effHome, effDraw, effAway, boost) = await _oddsBoostService
					.GetEffectiveOddsAsync(e.Id, e.HomeOdds, e.DrawOdds, e.AwayOdds);

				// Active accumulator boost (multi-only): the single-match odds stay at BASE — a single
				// bet is NOT boosted, it only applies inside a 2+ leg accumulator. We only flag the card.
				var multiBoost = multiBoosts.TryGetValue(e.Id, out var mboost) ? mboost : null;

				bool isInternational = false;
				bool isEuropean = false;

				if (e.CompetitionName != null &&
				    CompetitionMappings.NameToId.TryGetValue(e.CompetitionName, out int compId))
				{
					isInternational = compId < 0;
					isEuropean = compId >= 1000;
				}

				var favoriteTeams = new List<string>();

				if (favoriteTeamIds.Contains(e.HomeTeamId))
				{
					favoriteTeams.Add(e.HomeTeam.Name);
				}

				if (favoriteTeamIds.Contains(e.AwayTeamId))
				{
					favoriteTeams.Add(e.AwayTeam.Name);
				}

				// Build the extra-market boost map for this event (selection code → boost value).
				var marketBoostMap = new Dictionary<string, decimal>();
				string? marketBoostLabel = null;
				if (marketBoostsByEvent.TryGetValue(e.Id, out var eventMarketBoosts))
				{
					var boostedMarkets = new HashSet<MatchFixer.Common.Enums.BettingMarket>();
					foreach (var mb2 in eventMarketBoosts)
					{
						boostedMarkets.Add(mb2.Market);
						// A boost with no Selection covers the whole market; otherwise one selection.
						var codes = mb2.Selection != null
							? new[] { mb2.Selection }
							: e.MarketOdds.Where(o => o.Market == mb2.Market).Select(o => o.Selection);
						foreach (var code in codes)
						{
							if (code == null) continue;
							if (!marketBoostMap.TryGetValue(code, out var cur) || mb2.BoostValue > cur)
								marketBoostMap[code] = mb2.BoostValue;
						}
					}
					marketBoostLabel = string.Join(", ", boostedMarkets.Select(FriendlyMarketName));
				}

				result.Add(new LiveEventViewModel
				{
					Id = e.Id,
					HomeTeam = e.HomeTeam.Name,
					AwayTeam = e.AwayTeam.Name,
					KickoffTime = e.MatchDate.HasValue
						? DateTime.SpecifyKind(e.MatchDate.Value, DateTimeKind.Utc)
						: null,
					HomeWinOdds = e.HomeOdds ?? 0,
					DrawOdds = e.DrawOdds ?? 0,
					AwayWinOdds = e.AwayOdds ?? 0,
					EffectiveHomeWinOdds = effHome,
					EffectiveDrawOdds = effDraw,
					EffectiveAwayWinOdds = effAway,
					ActiveBoost = boost,
					BoostEndUtc = boost?.EndUtc,
					MultiBoostValue = multiBoost?.BoostValue,
					MultiBoostEndUtc = multiBoost?.EndUtc,
					MultiBoostMarket = multiBoost?.Market.ToString(),
					MultiBoostPick = multiBoost?.Pick?.ToString(),
					MarketBoosts = marketBoostMap,
					MarketBoostLabel = marketBoostLabel,
					HomeTeamLogoUrl = e.HomeTeam.LogoUrl,
					AwayTeamLogoUrl = e.AwayTeam.LogoUrl,
					HomeTeamLocalLogoUrl = e.HomeTeam.LocalLogoUrl,
					AwayTeamLocalLogoUrl = e.AwayTeam.LocalLogoUrl,
					IsInternational = isInternational,
					IsEuropeanCompetition = isEuropean,
					IsDerby = e.IsDerby,
					IsPostponed = e.IsPostponed,
					NoDraw = e.NoDraw,
					FavoriteTeams = favoriteTeams,
					IsFavoriteMatch = favoriteTeams.Any(),
					HasResult = e.LiveResult != null,
					UserTimeZone = user.TimeZone,
					ApiFixtureId = e.ApiFixtureId,
					CompetitionName = e.CompetitionName,
					LeagueName = e.HomeTeam.LeagueName,
					IsFavoriteLeague = !string.IsNullOrWhiteSpace(e.HomeTeam.LeagueName) && favoriteLeagueNames.Contains(e.HomeTeam.LeagueName),
					// only markets switched on site-wide and for this match
					MarketOdds = e.MarketOdds
						.Where(o => e.IsMarketEnabled(o.Market) && marketSwitches.IsEnabled(o.Market))
						.ToDictionary(o => o.Selection, o => o.Odds),
					OverUnderLine = e.MarketOdds.FirstOrDefault(o => o.Market == BettingMarket.OverUnderGoals)?.Line
						?? MatchFixer.Common.GeneralConstants.MarketSelections.DefaultGoalsLine,
					ExtraMarketsEnabled = e.ExtraMarketsEnabled
				});
			}

			return result;
		}

		public async Task<List<LiveEventViewModel>> GetAllEventsAsync()
		{
			var now = DateTime.UtcNow;
			var userId = _userContextService.GetUserId();

			var timeZone = await _dbContext.Users
				.Where(u => u.Id == userId)
				.Select(u => u.TimeZone)
				.FirstOrDefaultAsync();

			var events = await _dbContext.MatchEvents
				.Include(e => e.HomeTeam)
				.Include(e => e.AwayTeam)
				.Include(e => e.LiveResult)
				.Include(e => e.OddsBoosts)
				.Where(e =>
					e.LiveResult == null &&
					e.Status != MatchStatus.Cancelled
				)
				.OrderBy(e => e.IsPostponed)
				.ThenBy(e => e.MatchDate)
				.AsNoTracking()
				.ToListAsync();

			var favoriteTeamIds = (await _dbContext.UserFavoriteTeams
					.Where(x => x.UserId == userId)
					.Select(x => x.TeamId)
					.ToListAsync())
				.ToHashSet();

			// Extra-market prices for the admin Manage Matches table
			var eventIds = events.Select(e => e.Id).ToList();
			var marketOddsByEvent = (await _dbContext.MatchOdds
					.AsNoTracking()
					.Where(o => eventIds.Contains(o.MatchEventId))
					.Select(o => new { o.MatchEventId, o.Market, o.Selection, o.Odds, o.Line })
					.ToListAsync())
				.ToLookup(o => o.MatchEventId);


			var viewModels = events.Select(e =>
			{
				var now = DateTime.UtcNow;

				// Every boost currently live on this event (any market / application).
				var activeAllBoosts = e.OddsBoosts
					.Where(b => b.IsActive && b.StartUtc <= now && b.EndUtc >= now)
					.ToList();

				// Only the single-leg Match-Result boost changes the displayed 1X2 odds.
				// (accumulator / market-targeted boosts never touch 1X2)
				var activeBoostEntity = activeAllBoosts
					.FirstOrDefault(b => b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
						&& b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg);

				// The admin Boost column reflects ANY running promo (multi / extra-market too) so it
				// shows as live and can't be stacked on. Prefer the 1X2 boost for the stop/odds link.
				var primaryBoost = activeBoostEntity
					?? activeAllBoosts.OrderByDescending(b => b.EndUtc).FirstOrDefault();

				var favoriteTeams = new List<string>();

				if (favoriteTeamIds.Contains(e.HomeTeamId))
					favoriteTeams.Add(e.HomeTeam.Name);

				if (favoriteTeamIds.Contains(e.AwayTeamId))
					favoriteTeams.Add(e.AwayTeam.Name);


				return new LiveEventViewModel
				{
					Id = e.Id,
					HomeTeam = e.HomeTeam.Name,
					AwayTeam = e.AwayTeam.Name,
					KickoffTime = e.MatchDate.HasValue
						? DateTime.SpecifyKind(e.MatchDate.Value, DateTimeKind.Utc)
						: null,
					HomeWinOdds = e.HomeOdds ?? 0,
					DrawOdds = e.DrawOdds ?? 0,
					AwayWinOdds = e.AwayOdds ?? 0,

					EffectiveHomeWinOdds = activeBoostEntity != null ? (e.HomeOdds + activeBoostEntity.BoostValue) : e.HomeOdds,
					EffectiveDrawOdds = activeBoostEntity != null ? (e.DrawOdds + activeBoostEntity.BoostValue) : e.DrawOdds,
					EffectiveAwayWinOdds = activeBoostEntity != null ? (e.AwayOdds + activeBoostEntity.BoostValue) : e.AwayOdds,
					ApiFixtureId = e.ApiFixtureId,
					CompetitionName = e.CompetitionName,

					ActiveBoost = activeBoostEntity,
					BoostEndUtc = activeBoostEntity?.EndUtc,

					BoostActive = primaryBoost != null ? new BoostViewModel
					{
						Id = primaryBoost.Id,
						BoostValue = primaryBoost.BoostValue,
						StartUtc = primaryBoost.StartUtc,
						EndUtc = primaryBoost.EndUtc,
						MaxStakePerBet = primaryBoost.MaxStakePerBet,
						MaxUsesPerUser = primaryBoost.MaxUsesPerUser,
						Note = primaryBoost.Note,
						Label = BuildBoostLabel(primaryBoost)
					} : null,

					HomeTeamLogoUrl = e.HomeTeam.LogoUrl,
					AwayTeamLogoUrl = e.AwayTeam.LogoUrl,
					HomeTeamLocalLogoUrl = e.HomeTeam.LocalLogoUrl,
					AwayTeamLocalLogoUrl = e.AwayTeam.LocalLogoUrl,
					IsDerby = e.IsDerby,
					NoDraw = e.NoDraw,
					UserTimeZone = timeZone,
					IsCancelled = e.IsCancelled,
					FavoriteTeams = favoriteTeams,
					IsFavoriteMatch = favoriteTeams.Any(),
					HasResult = e.LiveResult != null,
					LeagueName = e.HomeTeam.LeagueName,
					MarketOdds = marketOddsByEvent[e.Id].ToDictionary(o => o.Selection, o => o.Odds),
					OverUnderLine = marketOddsByEvent[e.Id].FirstOrDefault(o => o.Market == BettingMarket.OverUnderGoals)?.Line
						?? MatchFixer.Common.GeneralConstants.MarketSelections.DefaultGoalsLine,
					MarketOddsManual = e.MarketOddsManual,
					ExtraMarketsEnabled = e.ExtraMarketsEnabled,
					OverUnderEnabled = e.OverUnderEnabled,
					BothTeamsToScoreEnabled = e.BothTeamsToScoreEnabled,
					DoubleChanceEnabled = e.DoubleChanceEnabled,
					MatchStatus = e.Status == MatchStatus.Scheduled &&
					              e.MatchDate.HasValue &&
					              e.MatchDate <= now
						? MatchStatus.Live
						: e.Status
				};
			}).ToList();


			return viewModels;
		}

		public async Task AddEventAsync(MatchEventFormModel model)
		{
			var homeTeam = await _dbContext.Teams.FindAsync(model.HomeTeamId);
			var awayTeam = await _dbContext.Teams.FindAsync(model.AwayTeamId);
			var user = await _userContextService.GetCurrentUserAsync();

			var utcMatchDate = _timezoneService.ConvertFromUserTimeToUtc(
				model.MatchDate,
				user.TimeZone
			);

			if (homeTeam == null || awayTeam == null)
			{
				throw new Exception(TeamDoesNotExist);
			}

			
			var isDerby = homeTeam.TeamId.HasValue && awayTeam.TeamId.HasValue
				&& IsDerby(homeTeam.TeamId.Value, awayTeam.TeamId.Value);

			string? competitionName = null;

			if (!string.IsNullOrWhiteSpace(model.CompetitionName))
			{
				if (CompetitionMappings.NameToId.TryGetValue(model.CompetitionName, out int compId))
				{
					competitionName = model.CompetitionName;

					// compId reserved for future (analytics / filtering)
					// matchEvent.LeagueId = compId; ????????????? 
				}
				else
				{
					throw new Exception("Invalid competition selected.");
				}
			}

			var matchEvent = new MatchEvent
			{
				Id = Guid.NewGuid(),
				HomeTeamId = model.HomeTeamId,
				AwayTeamId = model.AwayTeamId,
				MatchDate = utcMatchDate,
				HomeOdds = model.HomeOdds,
				DrawOdds = model.DrawOdds,
				AwayOdds = model.AwayOdds,
				IsDerby = isDerby,
				NoDraw = model.NoDraw,
				Status = MatchStatus.Scheduled,
				CompetitionName = competitionName
			};

			// Prices reviewed in the "Markets preview" panel (only kept when the admin changed them)
			var marketOverrides = ValidMarketOverrides(model.MarketOdds, model.NoDraw);
			if (model.MarketOddsEdited && marketOverrides.Count > 0)
				matchEvent.MarketOddsManual = true;

			bool isInternational = homeTeam.IsNationalTeam && awayTeam.IsNationalTeam;

			if (isInternational && string.IsNullOrWhiteSpace(matchEvent.CompetitionName))
			{
				matchEvent.CompetitionName = VirtualLeagues.InternationalName;
			}

			await _dbContext.MatchEvents.AddAsync(matchEvent);
			AddGeneratedMarketOdds(matchEvent, matchEvent.MarketOddsManual ? marketOverrides : null);
			await _dbContext.SaveChangesAsync();

			//  Notify users that have either teams in their favorites 
			await _notificationService.NotifyUsersForMatchAsync(matchEvent.Id);
		}
		public async Task AddEventAsync(MatchEventFormModel model, int apiFixtureId)
		{
			var homeTeam = await _dbContext.Teams.FindAsync(model.HomeTeamId);
			var awayTeam = await _dbContext.Teams.FindAsync(model.AwayTeamId);

			if (homeTeam == null || awayTeam == null)
				throw new Exception(TeamDoesNotExist);

			var isDerby = homeTeam.TeamId.HasValue && awayTeam.TeamId.HasValue
				&& IsDerby(homeTeam.TeamId.Value, awayTeam.TeamId.Value);

			var matchEvent = new MatchEvent
			{
				Id = Guid.NewGuid(),
				HomeTeamId = model.HomeTeamId,
				AwayTeamId = model.AwayTeamId,
				MatchDate = model.MatchDate,
				HomeOdds = model.HomeOdds,
				DrawOdds = model.DrawOdds,
				AwayOdds = model.AwayOdds,
				IsDerby = isDerby,
				NoDraw = model.NoDraw, 
				ApiFixtureId = apiFixtureId,
				Status = MatchStatus.Scheduled, // on creation mark events as scheduled
				CompetitionName = model.CompetitionName // European cups get tagged; domestic stays null
			};

			await _dbContext.MatchEvents.AddAsync(matchEvent);
			AddGeneratedMarketOdds(matchEvent);
			await _dbContext.SaveChangesAsync();

			//  Notify users that have either teams in their favorites 
			await _notificationService.NotifyUsersForMatchAsync(matchEvent.Id);
		}

		public async Task<string> GetTeamLogo(string name)
		{
			var logo = await _dbContext.Teams
				.Where(t => t.Name == name)
				.Select(t => t.LogoUrl.ToString())
				.AsNoTracking()
				.FirstOrDefaultAsync();

			return logo;
		}

		public async Task<Dictionary<string, List<SelectListItem>>> GetTeamsGroupedByLeagueAsync()
		{
			if (_cache.TryGetValue(TeamsByLeague,
				out Dictionary<string, List<SelectListItem>> cached))
			{
				return cached;
			}

			var teams = await _dbContext.Teams
				.OrderBy(t => t.LeagueName)
				.ThenBy(t => t.Name)
				.AsNoTracking()
				.ToListAsync();

			var teamsByLeague = teams
				.GroupBy(t => t.LeagueName)
				.ToDictionary(
					group => group.Key,
					group => group.Select(t =>
					{
						var effectiveLogo =
							!string.IsNullOrWhiteSpace(t.LocalLogoUrl)
								? t.LocalLogoUrl
								: t.LogoUrl;

						return new SelectListItem
						{
							Value = t.Id.ToString(),
							Text = $"{t.Name}|{effectiveLogo}"
						};
					}).ToList()
				);

			_cache.Set(TeamsByLeague, teamsByLeague,
				new MemoryCacheEntryOptions
				{
					AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(2)
				});

			return teamsByLeague;
		}

		public async Task<bool> EditMatchEventAsync(Guid matchEventId, decimal homeOdds, decimal drawOdds, decimal awayOdds, DateTime? kickoffTime, bool noDraw = false)
		{
			var user = await _userContextService.GetCurrentUserAsync();
			var userId = user.Id;
			var match = await _dbContext.MatchEvents.FindAsync(matchEventId);

			if (match == null || match.IsCancelled || match.Status == MatchStatus.Cancelled || match.Status == MatchStatus.FullTime)
				throw new Exception(MatchUpdateFailed);

			bool anyChange = false;

			// ---- ODDS ----
			if (match.HomeOdds != homeOdds)
			{
				LogChange(match.Id, nameof(match.HomeOdds), match.HomeOdds, homeOdds, userId);
				match.HomeOdds = homeOdds;
				anyChange = true;
			}

			if (match.DrawOdds != drawOdds)
			{
				LogChange(match.Id, nameof(match.DrawOdds), match.DrawOdds, drawOdds, userId);
				match.DrawOdds = drawOdds;
				anyChange = true;
			}

			if (match.AwayOdds != awayOdds)
			{
				LogChange(match.Id, nameof(match.AwayOdds), match.AwayOdds, awayOdds, userId);
				match.AwayOdds = awayOdds;
				anyChange = true;
			}

			var utcKickoff = kickoffTime.HasValue
				? _timezoneService.ConvertFromUserTimeToUtc(kickoffTime.Value, user.TimeZone)
				: (DateTime?)null;

			// ---- MATCH DATE / POSTPONED LOGIC ----
			if (match.MatchDate != kickoffTime)
			{
				LogChange(match.Id, nameof(match.MatchDate), match.MatchDate, utcKickoff, userId);
				match.MatchDate = utcKickoff;
				anyChange = true;

				// ---- UNPOSTPONE THE MATCH IF A NEW DATE IS PRESENT ----
				if (kickoffTime.HasValue && match.IsPostponed && match.Status == MatchStatus.Postponed)
				{
					// Restore to whatever state the match was in before it was postponed.
					var restoredStatus = match.PrePostponeStatus ?? MatchStatus.Scheduled;

					LogChange(match.Id, nameof(match.Status),
						MatchStatus.Postponed,
						restoredStatus,
						userId);

					match.IsPostponed = false;
					match.Status = restoredStatus;
					match.PrePostponeStatus = null;
				}
			}

			if (match.NoDraw != noDraw)
			{
				LogChange(match.Id, nameof(match.NoDraw), match.NoDraw, noDraw, userId);
				match.NoDraw = noDraw;
				anyChange = true;
			}

			if (!anyChange)
				return false;

			// Extra markets follow the 1X2 prices / No Draw flag
			var marketOdds = await SyncMarketOddsAsync(match);

			await _dbContext.SaveChangesAsync();

			// Look up any active SINGLE-LEG Match-Result boost so the client knows the boost is still
			// live. Accumulator (multi-only) boosts never change the single-match 1X2 odds.
			var now = DateTime.UtcNow;
			var activeBoost = await _dbContext.OddsBoosts
				.AsNoTracking()
				.Where(b => b.MatchEventId == matchEventId && b.IsActive && b.StartUtc <= now && b.EndUtc >= now
						 && b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
						 && b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg)
				.OrderByDescending(b => b.StartUtc)
				.FirstOrDefaultAsync();

			await _notifier.NotifyMatchEventUpdatedAsync(
				matchEventId,
				homeOdds,
				drawOdds,
				awayOdds,
				effectiveHomeOdds: activeBoost != null ? homeOdds + activeBoost.BoostValue : null,
				effectiveDrawOdds: activeBoost != null ? drawOdds + activeBoost.BoostValue : null,
				effectiveAwayOdds: activeBoost != null ? awayOdds + activeBoost.BoostValue : null,
				activeBoostId: activeBoost?.Id,
				noDraw: noDraw,
				marketOdds: await OfferedMarketOddsAsync(match, marketOdds)
			);

			return true;
		}

		/// <summary>The market prices players may see: markets switched on for this match and site-wide.</summary>
		private async Task<Dictionary<string, decimal>> OfferedMarketOddsAsync(MatchEvent match, Dictionary<string, decimal> stored)
		{
			var switches = await _limits.GetMarketSwitchesAsync();

			return stored
				.Where(kv => TryGetMarketOfSelection(kv.Key, out var market, out _)
						  && match.IsMarketEnabled(market)
						  && switches.IsEnabled(market))
				.ToDictionary(kv => kv.Key, kv => kv.Value);
		}

		public async Task<MarketOddsResultDto> SetExtraMarketsEnabledAsync(Guid matchEventId, bool enabled, BettingMarket? market = null)
		{
			var (match, error) = await LoadEditableMatchAsync(matchEventId);
			if (match == null)
				return new MarketOddsResultDto { Success = false, Message = error };

			var stored = await _dbContext.MatchOdds
				.AsNoTracking()
				.Where(o => o.MatchEventId == match.Id)
				.ToDictionaryAsync(o => o.Selection, o => o.Odds);

			// null = the match-wide switch; otherwise one market's switch
			var (property, current) = market switch
			{
				null => (nameof(match.ExtraMarketsEnabled), match.ExtraMarketsEnabled),
				BettingMarket.OverUnderGoals => (nameof(match.OverUnderEnabled), match.OverUnderEnabled),
				BettingMarket.BothTeamsToScore => (nameof(match.BothTeamsToScoreEnabled), match.BothTeamsToScoreEnabled),
				BettingMarket.DoubleChance => (nameof(match.DoubleChanceEnabled), match.DoubleChanceEnabled),
				_ => (string.Empty, enabled)
			};

			if (property.Length == 0)
				return new MarketOddsResultDto { Success = false, Message = "Unknown market." };

			if (current != enabled)
			{
				var user = await _userContextService.GetCurrentUserAsync();
				LogChange(match.Id, property, current, enabled, user.Id);

				switch (market)
				{
					case null: match.ExtraMarketsEnabled = enabled; break;
					case BettingMarket.OverUnderGoals: match.OverUnderEnabled = enabled; break;
					case BettingMarket.BothTeamsToScore: match.BothTeamsToScoreEnabled = enabled; break;
					case BettingMarket.DoubleChance: match.DoubleChanceEnabled = enabled; break;
				}

				await _dbContext.SaveChangesAsync();
				await NotifyOddsChangedAsync(match, stored);
			}

			var what = market switch
			{
				BettingMarket.OverUnderGoals => "Total Goals O/U",
				BettingMarket.BothTeamsToScore => "Both Teams To Score",
				BettingMarket.DoubleChance => "Double Chance",
				_ => "Extra markets"
			};

			return new MarketOddsResultDto
			{
				Success = true,
				Message = $"{what} {(enabled ? "offered" : "hidden")} for this match.",
				Odds = stored,
				Manual = match.MarketOddsManual
			};
		}

		/// <summary>
		/// Adds generated extra-market odds for a new (not yet saved) match.
		/// <paramref name="overrides"/> (selection code → price) replaces individual generated prices.
		/// </summary>
		private Dictionary<string, decimal> AddGeneratedMarketOdds(MatchEvent match, IReadOnlyDictionary<string, decimal>? overrides = null)
		{
			var generated = MarketOddsGenerator.Generate(match.HomeOdds, match.DrawOdds, match.AwayOdds, match.NoDraw);
			var result = new Dictionary<string, decimal>();

			foreach (var g in generated)
			{
				var price = overrides != null && overrides.TryGetValue(g.Selection, out var o) ? o : g.Odds;

				_dbContext.MatchOdds.Add(new MatchOdds
				{
					Id = Guid.NewGuid(),
					MatchEventId = match.Id,
					Market = g.Market,
					Selection = g.Selection,
					Line = g.Line,
					Odds = price
				});

				result[g.Selection] = price;
			}

			return result;
		}

		/// <summary>Keeps only known, offered selection codes with prices inside the allowed odds range.</summary>
		private static Dictionary<string, decimal> ValidMarketOverrides(IEnumerable<KeyValuePair<string, decimal?>>? posted, bool noDraw)
		{
			var result = new Dictionary<string, decimal>();
			if (posted == null) return result;

			foreach (var (key, value) in posted)
			{
				if (value is not decimal price) continue;
				if (!TryGetMarketOfSelection(key, out var market, out var code)) continue;
				if (market == BettingMarket.DoubleChance && noDraw) continue;
				if (price < MinMarketOdds || price > MaxMarketOdds)
					throw new Exception($"Odds for {code} must be between {MinMarketOdds} and {MaxMarketOdds}.");

				result[code] = Math.Round(price, 2);
			}

			return result;
		}

		private static readonly decimal MinMarketOdds = (decimal)MatchFixer.Common.GeneralConstants.MatchEventValidation.OddsMinValue;
		private static readonly decimal MaxMarketOdds = (decimal)MatchFixer.Common.GeneralConstants.MatchEventValidation.OddsMaxValue;

		private static string FriendlyMarketName(BettingMarket market) => market switch
		{
			BettingMarket.OverUnderGoals => "Over / Under",
			BettingMarket.BothTeamsToScore => "Both Teams To Score",
			BettingMarket.DoubleChance => "Double Chance",
			_ => market.ToString()
		};

		private static string BuildBoostLabel(MatchFixer.Infrastructure.Entities.OddsBoost b)
		{
			var prefix = b.Application == MatchFixer.Common.Enums.BoostApplication.Accumulator
				? "Multi"
				: b.Market != BettingMarket.MatchResult
					? FriendlyMarketName(b.Market)
					: "1X2";
			return $"{prefix} +{b.BoostValue:0.##}";
		}

		/// <summary>Maps a selection code ("Over", "yes", "1X"...) to its market and canonical code.</summary>
		private static bool TryGetMarketOfSelection(string? selection, out BettingMarket market, out string code)
		{
			foreach (var m in new[] { BettingMarket.OverUnderGoals, BettingMarket.BothTeamsToScore, BettingMarket.DoubleChance })
			{
				var normalized = BetMarketHelper.NormalizeSelection(m, selection);
				if (normalized != null)
				{
					market = m;
					code = normalized;
					return true;
				}
			}

			market = BettingMarket.MatchResult;
			code = string.Empty;
			return false;
		}

		/// <summary>
		/// Re-generates the extra-market odds of an existing match from its current 1X2 prices:
		/// updates rows in place, adds missing ones and removes ones no longer offered (e.g. Double Chance after No Draw).
		/// </summary>
		private async Task<Dictionary<string, decimal>> SyncMarketOddsAsync(MatchEvent match)
		{
			var generated = MarketOddsGenerator.Generate(match.HomeOdds, match.DrawOdds, match.AwayOdds, match.NoDraw);

			var existing = await _dbContext.MatchOdds
				.Where(o => o.MatchEventId == match.Id)
				.ToListAsync();

			var result = new Dictionary<string, decimal>();

			foreach (var row in existing)
			{
				var g = generated.FirstOrDefault(x => x.Market == row.Market && x.Selection == row.Selection);
				if (g == null)
				{
					_dbContext.MatchOdds.Remove(row); // no longer offered (e.g. Double Chance after No Draw)
					continue;
				}

				// Hand-set prices stay as they are; only generated ones follow the 1X2 odds
				if (!match.MarketOddsManual)
				{
					row.Odds = g.Odds;
					row.Line = g.Line;
				}

				result[row.Selection] = row.Odds;
			}

			foreach (var g in generated.Where(g => !existing.Any(e => e.Market == g.Market && e.Selection == g.Selection)))
			{
				_dbContext.MatchOdds.Add(new MatchOdds
				{
					Id = Guid.NewGuid(),
					MatchEventId = match.Id,
					Market = g.Market,
					Selection = g.Selection,
					Line = g.Line,
					Odds = g.Odds
				});

				result[g.Selection] = g.Odds;
			}

			return result;
		}

		public Dictionary<string, decimal> PreviewMarketOdds(decimal? homeOdds, decimal? drawOdds, decimal? awayOdds, bool noDraw)
			=> MarketOddsGenerator.Generate(homeOdds, drawOdds, awayOdds, noDraw)
				.ToDictionary(g => g.Selection, g => g.Odds);

		public async Task<MarketOddsResultDto> UpdateMarketOddsAsync(Guid matchEventId, IDictionary<string, decimal> odds)
		{
			var (match, error) = await LoadEditableMatchAsync(matchEventId);
			if (match == null)
				return new MarketOddsResultDto { Success = false, Message = error };

			Dictionary<string, decimal> overrides;
			try
			{
				overrides = ValidMarketOverrides(odds.Select(kv => new KeyValuePair<string, decimal?>(kv.Key, kv.Value)), match.NoDraw);
			}
			catch (Exception ex)
			{
				return new MarketOddsResultDto { Success = false, Message = ex.Message };
			}

			if (overrides.Count == 0)
				return new MarketOddsResultDto { Success = false, Message = "No valid prices were sent." };

			var user = await _userContextService.GetCurrentUserAsync();

			// Make sure every offered selection has a row first, then apply the admin's prices
			await SyncMarketOddsAsync(match);

			// Local holds the rows SyncMarketOddsAsync loaded or added (deleted ones are excluded)
			var rows = _dbContext.MatchOdds.Local
				.Where(o => o.MatchEventId == match.Id)
				.ToList();

			foreach (var row in rows)
			{
				if (!overrides.TryGetValue(row.Selection, out var price) || row.Odds == price)
					continue;

				LogChange(match.Id, $"MarketOdds.{row.Selection}", row.Odds, price, user.Id);
				row.Odds = price;
			}

			if (!match.MarketOddsManual)
			{
				LogChange(match.Id, nameof(match.MarketOddsManual), false, true, user.Id);
				match.MarketOddsManual = true;
			}

			await _dbContext.SaveChangesAsync();

			var stored = rows.ToDictionary(r => r.Selection, r => r.Odds);
			await NotifyOddsChangedAsync(match, stored);

			return new MarketOddsResultDto { Success = true, Message = "Market prices saved.", Odds = stored, Manual = true };
		}

		public async Task<MarketOddsResultDto> RegenerateMarketOddsAsync(Guid matchEventId)
		{
			var (match, error) = await LoadEditableMatchAsync(matchEventId);
			if (match == null)
				return new MarketOddsResultDto { Success = false, Message = error };

			var user = await _userContextService.GetCurrentUserAsync();

			if (match.MarketOddsManual)
			{
				LogChange(match.Id, nameof(match.MarketOddsManual), true, false, user.Id);
				match.MarketOddsManual = false;
			}

			var before = await _dbContext.MatchOdds
				.AsNoTracking()
				.Where(o => o.MatchEventId == match.Id)
				.ToDictionaryAsync(o => o.Selection, o => o.Odds);

			var stored = await SyncMarketOddsAsync(match);

			foreach (var (code, price) in stored)
			{
				object? old = before.TryGetValue(code, out var oldPrice) ? oldPrice : null;
				LogChange(match.Id, $"MarketOdds.{code}", old, price, user.Id); // LogChange skips unchanged values
			}

			await _dbContext.SaveChangesAsync();
			await NotifyOddsChangedAsync(match, stored);

			return new MarketOddsResultDto { Success = true, Message = "Market prices regenerated from the 1X2 odds.", Odds = stored, Manual = false };
		}

		/// <summary>Same rules as editing a match's 1X2 odds: not cancelled, finished, started or settled.</summary>
		private async Task<(MatchEvent? Match, string Error)> LoadEditableMatchAsync(Guid matchEventId)
		{
			var match = await _dbContext.MatchEvents
				.Include(m => m.LiveResult)
				.FirstOrDefaultAsync(m => m.Id == matchEventId);

			if (match == null)
				return (null, "Match not found.");

			if (match.IsCancelled || match.Status == MatchStatus.Cancelled || match.Status == MatchStatus.FullTime || match.LiveResult != null)
				return (null, MatchUpdateFailed);

			if (!match.IsPostponed && match.MatchDate.HasValue && match.MatchDate.Value <= DateTime.UtcNow)
				return (null, "The match has already started.");

			return (match, string.Empty);
		}

		/// <summary>Pushes the match's current odds (1X2 + extra markets) to open event cards.</summary>
		private async Task NotifyOddsChangedAsync(MatchEvent match, Dictionary<string, decimal> marketOdds)
		{
			var now = DateTime.UtcNow;
			var activeBoost = await _dbContext.OddsBoosts
				.AsNoTracking()
				.Where(b => b.MatchEventId == match.Id && b.IsActive && b.StartUtc <= now && b.EndUtc >= now
						 && b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
						 && b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg)
				.OrderByDescending(b => b.StartUtc)
				.FirstOrDefaultAsync();

			decimal home = match.HomeOdds ?? 0, draw = match.DrawOdds ?? 0, away = match.AwayOdds ?? 0;

			await _notifier.NotifyMatchEventUpdatedAsync(
				match.Id,
				home,
				draw,
				away,
				effectiveHomeOdds: activeBoost != null ? home + activeBoost.BoostValue : null,
				effectiveDrawOdds: activeBoost != null ? draw + activeBoost.BoostValue : null,
				effectiveAwayOdds: activeBoost != null ? away + activeBoost.BoostValue : null,
				activeBoostId: activeBoost?.Id,
				noDraw: match.NoDraw,
				marketOdds: await OfferedMarketOddsAsync(match, marketOdds)
			);
		}

		/// <summary>
		/// One-off fill for matches created before the extra markets existed: every open match
		/// with 1X2 odds but no MatchOdds rows gets generated prices. Safe to run repeatedly.
		/// </summary>
		public async Task<int> BackfillMarketOddsAsync(CancellationToken ct = default)
		{
			var missing = await _dbContext.MatchEvents
				.Where(m => !m.IsCancelled
						 && m.LiveResult == null
						 && m.HomeOdds != null && m.AwayOdds != null
						 && !m.MarketOdds.Any())
				.ToListAsync(ct);

			foreach (var match in missing)
				AddGeneratedMarketOdds(match);

			if (missing.Count > 0)
				await _dbContext.SaveChangesAsync(ct);

			return missing.Count;
		}

		public async Task<bool> UpdateCompetitionAsync(Guid eventId, string? competition)
		{
			var match = await _dbContext.MatchEvents
				.FirstOrDefaultAsync(m => m.Id == eventId);

			if (match == null)
				return false;

			var normalized = string.IsNullOrWhiteSpace(competition)
				? null
				: competition.Trim();

			if (match.CompetitionName == normalized)
				return true;

			match.CompetitionName = normalized;

			await _dbContext.SaveChangesAsync();

			return true;
		}
		public async Task<bool> CancelMatchEventAsync(Guid matchEventId)
		{
			var match = await _dbContext.MatchEvents.FindAsync(matchEventId);
			if (match == null || match.IsCancelled || match.Status == MatchStatus.Cancelled)
				return false;

			match.IsCancelled = true;
			match.Status = MatchStatus.Cancelled;

			var betsCancelled = await _bettingService.CancelBetsForMatchAsync(matchEventId);

			if (!betsCancelled)
				return false;

			await _dbContext.SaveChangesAsync();
			return true;
		}

		private void LogChange(Guid matchEventId, string property, object? oldValue, object? newValue, Guid changedByUserId)
		{
			if (Equals(oldValue, newValue))
				return;

			_dbContext.MatchEventLogs.AddAsync(new MatchEventLog()
			{
				MatchEventId = matchEventId,
				PropertyName = property,
				OldValue = oldValue?.ToString(),
				NewValue = newValue?.ToString(),
				ChangedByUserId = changedByUserId,
				ChangedAt = DateTime.UtcNow
			});
		}

		public async Task<Dictionary<Guid, OddsDTO>> GetOddsForMatchesAsync(Guid[] matchIds)
		{
			var now = DateTime.UtcNow;

			var result = await _dbContext.MatchEvents
				.Where(me => matchIds.Contains(me.Id))
				.Select(me => new OddsDTO
				{
					Id = me.Id,
					HomeOdds = me.HomeOdds,
					DrawOdds = me.DrawOdds,
					AwayOdds = me.AwayOdds,

					// Only single-leg Match-Result boosts change the displayed 1X2 odds.
					// Accumulator (multi-only) and market-targeted boosts must NOT be added here.
					HasActiveBoost = me.OddsBoosts.Any(b => b.IsActive && b.StartUtc <= now && b.EndUtc >= now
						&& b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
						&& b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg),
					EffectiveHomeOdds = me.HomeOdds + me.OddsBoosts
						.Where(b => b.IsActive && b.StartUtc <= now && b.EndUtc >= now
							&& b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
							&& b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg)
						.OrderByDescending(b => b.BoostValue)
						.Select(b => b.BoostValue)
						.FirstOrDefault(),
					EffectiveDrawOdds = me.DrawOdds + me.OddsBoosts
						.Where(b => b.IsActive && b.StartUtc <= now && b.EndUtc >= now
							&& b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
							&& b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg)
						.OrderByDescending(b => b.BoostValue)
						.Select(b => b.BoostValue)
						.FirstOrDefault(),
					EffectiveAwayOdds = me.AwayOdds + me.OddsBoosts
						.Where(b => b.IsActive && b.StartUtc <= now && b.EndUtc >= now
							&& b.Market == MatchFixer.Common.Enums.BettingMarket.MatchResult
							&& b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg)
						.OrderByDescending(b => b.BoostValue)
						.Select(b => b.BoostValue)
						.FirstOrDefault(),
					NoDraw = me.NoDraw
				})
				.ToDictionaryAsync(x => x.Id, x => x);

			// Extra markets (Over/Under, BTTS, Double Chance) — base prices
			var marketOdds = await _dbContext.MatchOdds
				.AsNoTracking()
				.Where(o => matchIds.Contains(o.MatchEventId))
				.Select(o => new { o.MatchEventId, o.Selection, o.Market, o.Odds })
				.ToListAsync();

			foreach (var o in marketOdds)
			{
				if (result.TryGetValue(o.MatchEventId, out var dto))
					dto.MarketOdds[o.Selection] = o.Odds;
			}

			// Active single-leg boosts on the extra markets → so the poller keeps the boosted
			// price instead of reverting it to base.
			var activeMarketBoosts = await _dbContext.OddsBoosts
				.AsNoTracking()
				.Where(b => matchIds.Contains(b.MatchEventId)
						 && b.IsActive && b.StartUtc <= now && b.EndUtc >= now
						 && b.Application == MatchFixer.Common.Enums.BoostApplication.SingleLeg
						 && b.Market != MatchFixer.Common.Enums.BettingMarket.MatchResult)
				.Select(b => new { b.MatchEventId, b.Market, b.Selection, b.BoostValue })
				.ToListAsync();

			foreach (var b in activeMarketBoosts)
			{
				if (!result.TryGetValue(b.MatchEventId, out var dto)) continue;

				// A boost with no Selection covers every selection of its market.
				var codes = b.Selection != null
					? new[] { b.Selection }
					: marketOdds.Where(o => o.MatchEventId == b.MatchEventId && o.Market == b.Market)
								.Select(o => o.Selection);

				foreach (var code in codes)
				{
					if (code == null) continue;
					if (!dto.MarketBoosts.TryGetValue(code, out var cur) || b.BoostValue > cur)
						dto.MarketBoosts[code] = b.BoostValue;
				}
			}

			return result;
		}

		public Task<List<ApiLeagueSelectViewModel>> GetApiLeaguesAsync()
		{
			var leagues = SupportedApiLeagues.Football
				.Select(l => new ApiLeagueSelectViewModel
				{
					ApiLeagueId = l.Key,
					Name = l.Value,
					LeagueLogoUrl = SupportedApiLeagues.LogoOverrides.TryGetValue(l.Key, out var overrideUrl)
						? overrideUrl
						: $"https://media.api-sports.io/football/leagues/{l.Key}.png"
				})
				.ToList();

			return Task.FromResult(leagues);
		}

		public async Task<bool> MatchExistsByApiFixtureAsync(int apiFixtureId)
		{
			return await _dbContext.MatchEvents
				.AnyAsync(e => e.ApiFixtureId == apiFixtureId && !e.IsCancelled);
		}

		public async Task<string?> AddEventFromUpcomingAsync(UpcomingMatchRowViewModel m)
		{
			if (await MatchExistsByApiFixtureAsync(m.ApiFixtureId))
				return null; // already imported — silent skip

			Guid homeId, awayId;

			try { homeId = await ResolveTeamIdAsync(m.HomeName); }
			catch (InvalidOperationException)
			{
				return $"{m.HomeName} not found in the database — add the team first.";
			}

			try { awayId = await ResolveTeamIdAsync(m.AwayName); }
			catch (InvalidOperationException)
			{
				return $"{m.AwayName} not found in the database — add the team first.";
			}

			var user = await _userContextService.GetCurrentUserAsync();

			if (!DateTime.TryParseExact(
				    m.KickoffInput,
				    "yyyy-MM-ddTHH:mm",
				    CultureInfo.InvariantCulture,
				    DateTimeStyles.None,
				    out var parsed))
			{
				return $"{m.HomeName} vs {m.AwayName}: invalid kickoff time '{m.KickoffInput}'.";
			}

			var utc = _timezoneService.ConvertFromUserTimeToUtc(parsed, user.TimeZone);

			var model = new MatchEventFormModel
			{
				HomeTeamId = homeId,
				AwayTeamId = awayId,
				MatchDate  = utc,
				HomeOdds   = m.HomeOdds,
				DrawOdds   = m.DrawOdds,
				AwayOdds   = m.AwayOdds,
				NoDraw     = m.NoDraw,
				CompetitionName = m.Competition
			};

			await AddEventAsync(model, m.ApiFixtureId);
			return null;
		}

		private async Task<Guid> ResolveTeamIdAsync(string teamName, string? logoUrl = null)
		{
			if (!string.IsNullOrEmpty(logoUrl))
			{
				var apiTeamId = _footballApiService.ExtractTeamIdFromLogoUrl(logoUrl);

				if (apiTeamId.HasValue)
				{
					var byApiId = await _dbContext.Teams
						.Where(t => t.TeamId == apiTeamId.Value)
						.Select(t => t.Id)
						.FirstOrDefaultAsync();

					if (byApiId != Guid.Empty)
						return byApiId;
				}
			}

			var byName = await _dbContext.Teams
				.Where(t => t.Name == teamName)
				.Select(t => t.Id)
				.FirstOrDefaultAsync();

			if (byName != Guid.Empty)
				return byName;

			throw new InvalidOperationException(
				string.Format(
					TeamNotFoundInDatabase,
					teamName
				)
			);
		}

		public async Task<bool> PostponeMatchAsync(Guid matchEventId, Guid userId)
		{
			var match = await _dbContext.MatchEvents
				.FirstOrDefaultAsync(m => m.Id == matchEventId);

			if (match == null)
				throw new InvalidOperationException(MatchNotFound);

			// Already postponed ----> idempotent

			if (match.IsPostponed)
				return true;

			match.PrePostponeStatus = match.Status; // remember current state for restore
			match.IsPostponed = true;
			match.Status = MatchStatus.Postponed;
			match.MatchDate = null;

			// Hard stop any boosts (clean state)
			var activeBoosts = await _dbContext.OddsBoosts
				.Where(b => b.MatchEventId == matchEventId && b.IsActive)
				.ToListAsync();

			foreach (var boost in activeBoosts)
			{
				boost.IsActive = false;
				boost.EndUtc = DateTime.UtcNow;
			}

			await _dbContext.SaveChangesAsync();

			// Notify AFTER persistence
			await _notifier.NotifyMatchPostponedAsync(matchEventId);

			return true;
		}

		public async Task<(bool Success, string Message)> RevertToUpcomingAsync(Guid matchEventId, DateTime? newKickoffLocal)
		{
			var user = await _userContextService.GetCurrentUserAsync();

			var match = await _dbContext.MatchEvents
				.Include(m => m.LiveResult)
				.FirstOrDefaultAsync(m => m.Id == matchEventId);

			if (match == null)
				return (false, MatchNotFound);

			// Only a live or finished (full-time) event can be moved back to upcoming.
			if (match.IsCancelled ||
			    (match.Status != MatchStatus.FullTime && match.Status != MatchStatus.Live))
				return (false, OnlyLiveOrFinishedCanBeReverted);

			// A submitted result means bets were already settled/paid out - reverting would corrupt that.
			if (match.LiveResult != null)
				return (false, CannotRevertEventWithResult);

			// A reverted live/finished match must be rescheduled to a real future kick-off.
			if (!newKickoffLocal.HasValue)
				return (false, RevertRequiresNewDate);

			var utcKickoff = _timezoneService.ConvertFromUserTimeToUtc(newKickoffLocal.Value, user.TimeZone);

			if (utcKickoff <= DateTime.UtcNow)
				return (false, RevertDateMustBeInFuture);

			var previousStatus = match.Status;

			match.Status = MatchStatus.Scheduled;
			match.FinishedAtUtc = null;
			match.IsPostponed = false;
			match.PrePostponeStatus = null;

			LogChange(match.Id, nameof(match.MatchDate), match.MatchDate, utcKickoff, user.Id);
			match.MatchDate = utcKickoff;

			LogChange(match.Id, nameof(match.Status), previousStatus, match.Status, user.Id);

			await _dbContext.SaveChangesAsync();

			return (true, EventRevertedToUpcoming);
		}



	}
}
