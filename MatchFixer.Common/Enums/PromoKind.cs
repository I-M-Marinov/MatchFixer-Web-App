namespace MatchFixer.Common.Enums
{
	/// <summary>
	/// What an auto-promo rule activates when its thresholds are met.
	/// </summary>
	public enum PromoKind
	{
		MatchOddsBoost = 0, // auto-create an OddsBoost on the qualifying event
		UserReward = 1      // Phase 2: grant a per-user reward (needs a bonus-balance concept)
	}
}
