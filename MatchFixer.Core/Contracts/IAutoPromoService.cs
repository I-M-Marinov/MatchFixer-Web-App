using MatchFixer.Infrastructure.Entities;

namespace MatchFixer.Core.Contracts
{
	/// <summary>
	/// Evaluates auto-promo rules against a single event and activates any whose
	/// thresholds are met. Called reactively after a bet is placed or an event changes.
	/// Also backs the admin Promos page (rule CRUD + activation history).
	/// </summary>
	public interface IAutoPromoService
	{
		Task EvaluateEventAsync(Guid matchEventId, CancellationToken ct = default);

		Task<List<AutoPromoRule>> GetRulesAsync(CancellationToken ct = default);
		Task UpsertRuleAsync(AutoPromoRule rule, Guid adminUserId, CancellationToken ct = default);
		Task SetEnabledAsync(Guid ruleId, bool enabled, Guid adminUserId, CancellationToken ct = default);
		Task DeleteRuleAsync(Guid ruleId, CancellationToken ct = default);
		Task<List<AutoPromoActivation>> GetRecentActivationsAsync(int take = 25, CancellationToken ct = default);

		Task<AutoPromoSettings> GetSettingsAsync(CancellationToken ct = default);
		Task SaveSettingsAsync(bool enabled, int intervalMinutes, int horizonHours, Guid adminUserId, CancellationToken ct = default);
	}
}
