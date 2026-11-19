using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

using static MatchFixer.Common.ValidationConstants.BetValidations;


namespace MatchFixer.Infrastructure.Entities
{
	public class BetSlip
	{
		[Key]
		[Comment("Unique identifier for a BetSlip")]
		public Guid Id { get; set; }

		[Required(ErrorMessage = AmountIsRequired)]
		[Range(1.00, 50000, ErrorMessage = AmountMustBeBetweenOneAndFiftyThousand)]
		[Comment("Amount of the Bet")]
		public decimal Amount { get; set; }

		[Required]
		[Comment("Id of the user who placed the bet slip")]
		public Guid UserId { get; set; }

		[ForeignKey(nameof(UserId))]
		public ApplicationUser User { get; set; }

		[Required]
		[Comment("Time the bet slip was placed")]
		public DateTime BetTime { get; set; } = DateTime.UtcNow;

		[Comment("Indicates whether the bet slip has been settled")]
		public bool IsSettled { get; set; }

		[Comment("UTC timestamp when the bet slip was settled (Won, Lost, or Voided)")]
		public DateTime? SettledAt { get; set; }

		[Comment("The total win amount for the bet slip if successful")]
		public decimal? WinAmount { get; set; }

		[Comment("If an accumulator odds-boost applied to this multi, its id (for audit)")]
		public Guid? AccumulatorOddsBoostId { get; set; }

		[Precision(5, 2)]
		[Comment("Boost added to the slip's combined odds at settlement when an accumulator boost applied")]
		public decimal? AccumulatorBoostValue { get; set; }

		[Comment("If set, this slip is a tournament bet funded by the tournament entry's play bankroll, not the real wallet")]
		public Guid? TournamentEntryId { get; set; }

		[ForeignKey(nameof(TournamentEntryId))]
		public TournamentEntry? TournamentEntry { get; set; }

		// Navigation property for all bets
		public ICollection<Bet> Bets { get; set; } = new List<Bet>();
	}

}
