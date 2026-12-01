using MatchFixer.Common.Enums;
using MatchFixer.Core.Contracts;
using MatchFixer.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace MatchFixer.Core.Services
{
	/// <summary>
	/// Periodically sweeps upcoming events and evaluates auto-promo rules, so time-based
	/// and low-action rules fire even when there is little or no betting (the reactive
	/// bet-placement hook can only fire volume rules on events that are being bet on).
	/// </summary>
	public sealed class AutoPromoSweepService : BackgroundService
	{
		private const int DefaultIntervalMinutes = 5;
		private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(30);

		private readonly IServiceScopeFactory _scopeFactory;
		private readonly ILogger<AutoPromoSweepService> _logger;

		public AutoPromoSweepService(IServiceScopeFactory scopeFactory, ILogger<AutoPromoSweepService> logger)
		{
			_scopeFactory = scopeFactory;
			_logger = logger;
		}

		protected override async Task ExecuteAsync(CancellationToken stoppingToken)
		{
			// Let the app finish booting / migrating before the first sweep.
			try { await Task.Delay(StartupDelay, stoppingToken); }
			catch (TaskCanceledException) { return; }

			while (!stoppingToken.IsCancellationRequested)
			{
				var intervalMinutes = DefaultIntervalMinutes;

				try
				{
					// Read live settings each cycle (admin can tune / disable without a restart).
					int horizonHours;
					bool enabled;
					using (var scope = _scopeFactory.CreateScope())
					{
						var promos = scope.ServiceProvider.GetRequiredService<IAutoPromoService>();
						var settings = await promos.GetSettingsAsync(stoppingToken);
						intervalMinutes = Math.Max(1, settings.SweepIntervalMinutes);
						horizonHours = Math.Max(1, settings.SweepHorizonHours);
						enabled = settings.SweepEnabled;
					}

					if (enabled)
						await SweepAsync(horizonHours, stoppingToken);
				}
				catch (Exception ex)
				{
					_logger.LogError(ex, "Auto-promo sweep failed.");
				}

				try { await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), stoppingToken); }
				catch (TaskCanceledException) { break; }
			}
		}

		private async Task SweepAsync(int horizonHours, CancellationToken ct)
		{
			List<Guid> eventIds;

			using (var scope = _scopeFactory.CreateScope())
			{
				var db = scope.ServiceProvider.GetRequiredService<MatchFixerDbContext>();

				var enabledRules = await db.AutoPromoRules.AsNoTracking()
					.Where(r => r.IsEnabled)
					.Select(r => new { r.KickoffWithinMinutes })
					.ToListAsync(ct);

				// Skip the sweep entirely if there are no enabled rules.
				if (enabledRules.Count == 0)
					return;

				// A rule can target events far out (e.g. "fire ≤ 11 days to kickoff"). The sweep
				// must look at least that far ahead, or those events are never evaluated. Extend
				// the configured horizon to cover the longest kickoff window in play, capped at 14 days.
				var maxKickoffHours = enabledRules
					.Where(r => r.KickoffWithinMinutes.HasValue)
					.Select(r => (int)Math.Ceiling(r.KickoffWithinMinutes!.Value / 60.0))
					.DefaultIfEmpty(0)
					.Max();
				var effectiveHorizonHours = Math.Min(24 * 14, Math.Max(horizonHours, maxKickoffHours));

				var now = DateTime.UtcNow;
				var until = now + TimeSpan.FromHours(effectiveHorizonHours);

				eventIds = await db.MatchEvents
					.AsNoTracking()
					.Where(e => !e.IsCancelled && !e.IsPostponed && e.Status != MatchStatus.FullTime
							 && e.MatchDate != null && e.MatchDate > now && e.MatchDate <= until)
					.Select(e => e.Id)
					.ToListAsync(ct);
			}

			foreach (var id in eventIds)
			{
				if (ct.IsCancellationRequested) break;

				// Fresh scope per event → fresh DbContext, no cross-event tracking buildup.
				using var scope = _scopeFactory.CreateScope();
				var promos = scope.ServiceProvider.GetRequiredService<IAutoPromoService>();
				await promos.EvaluateEventAsync(id, ct); // guarded + idempotent
			}

			if (eventIds.Count > 0)
				_logger.LogDebug("Auto-promo sweep evaluated {Count} upcoming events.", eventIds.Count);
		}
	}
}
