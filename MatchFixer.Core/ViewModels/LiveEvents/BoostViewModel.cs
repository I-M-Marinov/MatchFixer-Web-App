namespace MatchFixer.Core.ViewModels.LiveEvents
{
	public class BoostViewModel
	{
		public Guid Id { get; set; }
		public decimal BoostValue { get; set; }
		public DateTime StartUtc { get; set; }
		public DateTime EndUtc { get; set; }
		public decimal? MaxStakePerBet { get; set; }
		public int? MaxUsesPerUser { get; set; }
		public string? Note { get; set; }
		// Short label describing the promo kind, e.g. "Multi +0.25", "Double Chance +0.15", "1X2 +0.20".
		public string? Label { get; set; }
	}

}
