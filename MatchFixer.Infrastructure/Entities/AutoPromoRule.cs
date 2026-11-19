using MatchFixer.Common.Enums;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace MatchFixer.Infrastructure.Entities
{
	/// <summary>
	/// An admin-defined rule that auto-activates a promo on an event once its
	/// threshold conditions are met. Evaluated reactively on bet placement / event change.
	/// </summary>
	public class AutoPromoRule
	{
		[Key]
		public Guid Id { get; set; }

		[Required, StringLength(100)]
		public string Name { get; set; } = string.Empty;

		public bool IsEnabled { get; set; } = true;

		// ── Scope filters (null/blank = applies to all) ──
		[StringLength(100)]
		public string? LeagueName { get; set; }

		[StringLength(100)]
		public string? CompetitionName { get; set; }

		public Guid? TeamId { get; set; }   // restrict to events featuring this team

		// ── Conditions (all nullable; every enabled condition must hold) ──
		[Precision(18, 2)]
		public decimal? MinTotalStake { get; set; }   // volume: stake >= X
		public int? MinBetCount { get; set; }          // volume: bets  >= N

		public int? LowActionMaxBets { get; set; }     // low action: bets  <= N …
		[Precision(18, 2)]
		public decimal? LowActionMaxStake { get; set; }// … and/or stake <= X …
		public int? LowActionWindowMinutes { get; set; }// … within this window before kickoff

		public int? KickoffWithinMinutes { get; set; }    // time: now <= kickoff - this
		public int? KickoffNotBeforeMinutes { get; set; } // time: now >= kickoff - this

		// ── Action ──
		public PromoKind Kind { get; set; } = PromoKind.MatchOddsBoost;

		// Boost action (Kind == MatchOddsBoost)
		[Precision(5, 2)]
		public decimal? BoostValue { get; set; }
		public BettingMarket Market { get; set; } = BettingMarket.MatchResult;
		[StringLength(10)]
		public string? Selection { get; set; }
		public MatchPick? Pick { get; set; }
		public BoostApplication Application { get; set; } = BoostApplication.SingleLeg;
		public int? BoostDurationMinutes { get; set; }   // boost length; null = until kickoff
		[Precision(18, 2)]
		public decimal? MaxStakePerBet { get; set; }
		public int? MaxUsesPerUser { get; set; }

		// ── Auto-stop: pull the boost back once the event takes too much action ──
		[Precision(18, 2)]
		public decimal? StopAtTotalStake { get; set; }   // stop when total stake on the event ≥ this
		public int? StopAtBetCount { get; set; }          // stop when bet count on the event ≥ this

		// Reward action (Kind == UserReward) — Phase 2
		[StringLength(40)]
		public string? RewardType { get; set; }
		[Precision(18, 2)]
		public decimal? RewardAmount { get; set; }
		public int? RewardPerUserCap { get; set; }

		// ── Audit ──
		[Required]
		public Guid CreatedByUserId { get; set; }
		public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
		public Guid? UpdatedByUserId { get; set; }
		public DateTime? UpdatedAtUtc { get; set; }

		public ICollection<AutoPromoActivation> Activations { get; set; } = new List<AutoPromoActivation>();
	}
}
