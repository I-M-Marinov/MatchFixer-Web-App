using System.ComponentModel.DataAnnotations;

namespace MatchFixer.Infrastructure.Entities
{
	/// <summary>
	/// Single-row settings for the auto-promo background sweep. Read live each cycle.
	/// </summary>
	public class AutoPromoSettings
	{
		[Key]
		public Guid Id { get; set; }

		public bool SweepEnabled { get; set; } = true;
		public int SweepIntervalMinutes { get; set; } = 5;
		public int SweepHorizonHours { get; set; } = 48;

		public Guid? UpdatedByUserId { get; set; }
		public DateTime? UpdatedAtUtc { get; set; }
	}
}
