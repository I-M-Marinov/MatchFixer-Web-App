using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace MatchFixer.Infrastructure.Entities
{
	/// <summary>
	/// One record per (rule, event) that has fired — both an audit log and the
	/// idempotency guard that stops a rule re-firing on the same event.
	/// </summary>
	public class AutoPromoActivation
	{
		[Key]
		public Guid Id { get; set; }

		[Required]
		public Guid RuleId { get; set; }
		[ForeignKey(nameof(RuleId))]
		public AutoPromoRule Rule { get; set; } = null!;

		[Required]
		public Guid MatchEventId { get; set; }
		[ForeignKey(nameof(MatchEventId))]
		public MatchEvent MatchEvent { get; set; } = null!;

		public DateTime ActivatedAtUtc { get; set; } = DateTime.UtcNow;

		public Guid? CreatedOddsBoostId { get; set; }

		// Set when the auto-stop threshold pulled this boost back.
		public DateTime? StoppedAtUtc { get; set; }

		[StringLength(300)]
		public string? Note { get; set; }
	}
}
