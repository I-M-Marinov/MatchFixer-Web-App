using MatchFixer.Infrastructure.Entities;

namespace MatchFixer_Web_App.Areas.Admin.ViewModels.Promos
{
	public class AutoPromoPageViewModel
	{
		public List<AutoPromoRule> Rules { get; set; } = new();
		public List<AutoPromoActivation> Activations { get; set; } = new();

		public List<string> AvailableLeagues { get; set; } = new();
		public List<string> AvailableCompetitions { get; set; } = new();
		public List<TeamOption> Teams { get; set; } = new();

		public Dictionary<Guid, string> AdminNames { get; set; } = new();

		// Empty rule that backs the "create" form.
		public AutoPromoRule NewRule { get; set; } = new();

		// Background-sweep settings (own tab).
		public AutoPromoSettings Settings { get; set; } = new();

		public string NameOf(Guid? id) =>
			id.HasValue && AdminNames.TryGetValue(id.Value, out var n) ? n : "an admin";
	}

	public class TeamOption
	{
		public Guid Id { get; set; }
		public string Name { get; set; } = "";
	}
}
