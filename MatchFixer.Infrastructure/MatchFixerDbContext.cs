using MatchFixer.Infrastructure.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using System.Reflection.Emit;


namespace MatchFixer.Infrastructure
{
	public class MatchFixerDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
	{
		public MatchFixerDbContext(DbContextOptions<MatchFixerDbContext> options)
			: base(options)
		{
		}

		public virtual DbSet<ApplicationUser> ApplicationUsers { get; set; }
 		public virtual DbSet<ProfilePicture> ProfilePictures { get; set; }
		public virtual DbSet<MatchEvent> MatchEvents { get; set; }
		public virtual DbSet<Bet> Bets { get; set; }
		public virtual DbSet<BetSlip> BetSlips { get; set; }
		public virtual DbSet<Team> Teams { get; set; }
		public virtual DbSet<TeamAlias> TeamAliases { get; set; }
		public virtual DbSet<MatchResult> MatchResults { get; set; }
		public virtual DbSet<Wallet> Wallets { get; set; }
		public virtual DbSet<WalletTransaction> WalletTransactions { get; set; }
		public virtual DbSet<LiveMatchResult> LiveMatchResults { get; set; }
		public virtual DbSet<Trophy> Trophies { get; set; }
		public virtual DbSet<UserTrophy> UserTrophies { get; set; }
		public virtual DbSet<MatchEventLog> MatchEventLogs { get; set; }
		public virtual DbSet<OddsBoost> OddsBoosts { get; set; }
		public virtual DbSet<UpcomingMatchEvent> UpcomingMatchEvents { get; set; }
		public virtual DbSet<UserFavoriteTeam> UserFavoriteTeams { get; set; }
		public virtual DbSet<UserFavoriteLeague> UserFavoriteLeagues { get; set; }
		public virtual DbSet<TeamWikiInfo> TeamWikiInfos { get; set; }
		public virtual DbSet<WorldCupMatch> WorldCupMatches { get; set; }
		public virtual DbSet<WorldCupGroupStanding> WorldCupGroupStandings { get; set; }
		public virtual DbSet<QueuedEmail> QueuedEmails { get; set; }
		public virtual DbSet<Tournament> Tournaments { get; set; }
		public virtual DbSet<TournamentEntry> TournamentEntries { get; set; }
		public virtual DbSet<TournamentMessage> TournamentMessages { get; set; }
		public virtual DbSet<ChangeRequest> ChangeRequests { get; set; }
		public virtual DbSet<MatchOdds> MatchOdds { get; set; }
		public virtual DbSet<BettingLimitSettings> BettingLimitSettings { get; set; }
		public virtual DbSet<LeagueBetLimit> LeagueBetLimits { get; set; }
		public virtual DbSet<AutoPromoRule> AutoPromoRules { get; set; }
		public virtual DbSet<AutoPromoActivation> AutoPromoActivations { get; set; }
		public virtual DbSet<AutoPromoSettings> AutoPromoSettings { get; set; }


		protected override void OnModelCreating(ModelBuilder builder)
		{
			base.OnModelCreating(builder);

			// A rule fires at most once per event (idempotency guard for the auto-promo engine).
			builder.Entity<AutoPromoActivation>()
				.HasIndex(a => new { a.RuleId, a.MatchEventId })
				.IsUnique();

			builder.Entity<AutoPromoActivation>()
				.HasOne(a => a.Rule)
				.WithMany(r => r.Activations)
				.HasForeignKey(a => a.RuleId)
				.OnDelete(DeleteBehavior.Cascade);

			// Don't cascade from MatchEvent (avoids multiple cascade paths on SQL Server).
			builder.Entity<AutoPromoActivation>()
				.HasOne(a => a.MatchEvent)
				.WithMany()
				.HasForeignKey(a => a.MatchEventId)
				.OnDelete(DeleteBehavior.Restrict);

			builder.Entity<BetSlip>()
				.HasOne(bs => bs.User)
				.WithMany(u => u.BetSlips)
				.HasForeignKey(bs => bs.UserId);

			builder.Entity<Bet>()
				.HasOne(b => b.BetSlip)
				.WithMany(bs => bs.Bets)
				.HasForeignKey(b => b.BetSlipId)
				.OnDelete(DeleteBehavior.Cascade); // when a slip is deleted, delete its bets

			builder.Entity<Bet>()
				.HasOne(b => b.MatchEvent)
				.WithMany(me => me.Bets)  
				.HasForeignKey(b => b.MatchEventId);

			builder.Entity<MatchEvent>(entity =>
			{
				entity.Property(e => e.HomeOdds).HasPrecision(7, 2);
				entity.Property(e => e.DrawOdds).HasPrecision(7, 2);
				entity.Property(e => e.AwayOdds).HasPrecision(7, 2);
			});

			builder.Entity<Bet>(entity =>
			{
				entity.Property(e => e.Odds).HasPrecision(7, 2);  // new property for odds per bet
				entity.Property(e => e.Line).HasPrecision(4, 1);
			});

			builder.Entity<MatchOdds>(entity =>
			{
				entity.Property(e => e.Odds).HasPrecision(7, 2);
				entity.Property(e => e.Line).HasPrecision(4, 1);

				entity.HasOne(e => e.MatchEvent)
					.WithMany(me => me.MarketOdds)
					.HasForeignKey(e => e.MatchEventId)
					.OnDelete(DeleteBehavior.Cascade);

				entity.HasIndex(e => new { e.MatchEventId, e.Market, e.Selection })
					.IsUnique();
			});

			builder.Entity<BettingLimitSettings>(entity =>
			{
				entity.Property(e => e.Id).ValueGeneratedNever();
			});

			builder.Entity<LeagueBetLimit>(entity =>
			{
				entity.HasIndex(e => e.LeagueName).IsUnique();

				entity.Property(e => e.MaxStake1).HasPrecision(10, 2);
				entity.Property(e => e.MaxStake2).HasPrecision(10, 2);
				entity.Property(e => e.MaxStake3).HasPrecision(10, 2);
				entity.Property(e => e.MaxStake4).HasPrecision(10, 2);
				entity.Property(e => e.MaxStake5Plus).HasPrecision(10, 2);
				entity.Property(e => e.ExtraMaxStake1).HasPrecision(10, 2);
				entity.Property(e => e.ExtraMaxStake2).HasPrecision(10, 2);
				entity.Property(e => e.ExtraMaxStake3).HasPrecision(10, 2);
				entity.Property(e => e.ExtraMaxStake4).HasPrecision(10, 2);
				entity.Property(e => e.ExtraMaxStake5Plus).HasPrecision(10, 2);
				entity.Property(e => e.MaxWin).HasPrecision(12, 2);
			});

			builder.Entity<BetSlip>(entity =>
			{
				entity.Property(e => e.Amount).HasPrecision(10, 2);
				entity.Property(e => e.WinAmount).HasPrecision(10, 2);
			});

			builder.Entity<Team>()
				.HasIndex(t => t.Name)
				.IsUnique();

			builder.Entity<MatchResult>()
				.HasOne(m => m.HomeTeam)
				.WithMany(t => t.HomeMatches)
				.HasForeignKey(m => m.HomeTeamId)
				.OnDelete(DeleteBehavior.Restrict);

			builder.Entity<MatchResult>()
				.HasOne(m => m.AwayTeam)
				.WithMany(t => t.AwayMatches)
				.HasForeignKey(m => m.AwayTeamId)
				.OnDelete(DeleteBehavior.Restrict);

			builder.Entity<UserTrophy>()
				.HasIndex(ut => new { ut.UserId, ut.TrophyId })
				.IsUnique(); // a user can get only one unique trophy 

			builder.Entity<OddsBoost>()
				.HasIndex(x => new { x.MatchEventId, x.StartUtc, x.EndUtc, x.IsActive });

			builder.Entity<OddsBoost>()
				.HasOne(x => x.MatchEvent) // One oddsboost belongs to one MatchEvent
				.WithMany(e => e.OddsBoosts) // One MatchEvent can have many OddsBoosts
				.HasForeignKey(x => x.MatchEventId);

			builder.Entity<OddsBoost>(entity =>
			{
				entity.Property(e => e.BoostValue)
					.HasPrecision(5, 2); 

				entity.Property(e => e.MaxStakePerBet)
					.HasPrecision(18, 2);
			});


			builder.Entity<OddsBoost>()
				.HasIndex(b => new { b.MatchEventId, b.IsActive, b.StartUtc, b.EndUtc }); // Index for speed ! 

			builder.Entity<UpcomingMatchEvent>(entity =>
			{
				entity.HasOne(e => e.HomeTeam)
					.WithMany()
					.HasForeignKey(e => e.HomeTeamId)
					.OnDelete(DeleteBehavior.Restrict);

				entity.HasOne(e => e.AwayTeam)
					.WithMany()
					.HasForeignKey(e => e.AwayTeamId)
					.OnDelete(DeleteBehavior.Restrict);

				entity.HasIndex(e => e.ApiFixtureId)
					.IsUnique();
			});

			builder.Entity<TeamAlias>()
				.HasIndex(a => a.Alias)
				.IsUnique();

			builder.Entity<TeamAlias>()
				.HasOne(a => a.Team)
				.WithMany(t => t.Aliases)
				.HasForeignKey(a => a.TeamId)
				.OnDelete(DeleteBehavior.Cascade);

			builder.Entity<UserFavoriteTeam>(entity =>
			{
				entity.HasKey(x => new { x.UserId, x.TeamId });

				entity.HasOne(x => x.User)
					.WithMany(u => u.FavoriteTeams)
					.HasForeignKey(x => x.UserId)
					.OnDelete(DeleteBehavior.Cascade);

				entity.HasOne(x => x.Team)
					.WithMany(t => t.FavoritedByUsers)
					.HasForeignKey(x => x.TeamId)
					.OnDelete(DeleteBehavior.Cascade);

				entity.HasIndex(x => x.TeamId);
			});

			builder.Entity<UserFavoriteLeague>(entity =>
			{
				entity.HasKey(x => new { x.UserId, x.LeagueName });

				entity.HasOne(x => x.User)
					.WithMany(u => u.FavoriteLeagues)
					.HasForeignKey(x => x.UserId)
					.OnDelete(DeleteBehavior.Cascade);
			});

			builder.Entity<TeamWikiInfo>()
				.HasIndex(x => x.TeamId)
				.IsUnique();

			builder.Entity<Team>()
				.HasOne(t => t.WikiInfo)
				.WithOne(w => w.Team)
				.HasForeignKey<TeamWikiInfo>(w => w.TeamId);

			builder.Entity<QueuedEmail>(entity =>
			{
				entity.HasIndex(x => new { x.Status, x.Category });
				entity.HasIndex(x => new { x.Status, x.SendAfterUtc });

				entity.HasOne(x => x.RecipientUser)
					.WithMany()
					.HasForeignKey(x => x.RecipientUserId)
					.OnDelete(DeleteBehavior.SetNull);
			});

			// ---------------- Tournaments ----------------

			builder.Entity<Tournament>(entity =>
			{
				entity.Property(e => e.EntryFee).HasPrecision(18, 2);
				entity.Property(e => e.StartingBankroll).HasPrecision(18, 2);
				entity.Property(e => e.RakePercent).HasPrecision(5, 2);
				entity.Property(e => e.PotPrizePool).HasPrecision(18, 2);
				entity.Property(e => e.PotFirstPct).HasPrecision(5, 2);
				entity.Property(e => e.PotSecondPct).HasPrecision(5, 2);
				entity.Property(e => e.PotThirdPct).HasPrecision(5, 2);

				entity.HasOne(t => t.CreatedBy)
					.WithMany()
					.HasForeignKey(t => t.CreatedByUserId)
					.OnDelete(DeleteBehavior.Restrict);

				entity.HasIndex(t => t.Status);
				entity.HasIndex(t => new { t.StartDate, t.EndDate });
			});

			builder.Entity<TournamentEntry>(entity =>
			{
				entity.Property(e => e.Bankroll).HasPrecision(18, 2);
				entity.Property(e => e.EntryFeePaid).HasPrecision(18, 2);
				entity.Property(e => e.PrizeAwarded).HasPrecision(18, 2);

				entity.HasOne(e => e.Tournament)
					.WithMany(t => t.Entries)
					.HasForeignKey(e => e.TournamentId)
					.OnDelete(DeleteBehavior.Cascade); // deleting a tournament removes its entries

				entity.HasOne(e => e.User)
					.WithMany()
					.HasForeignKey(e => e.UserId)
					.OnDelete(DeleteBehavior.Restrict);

				// One entry per user per tournament.
				entity.HasIndex(e => new { e.TournamentId, e.UserId }).IsUnique();
			});

			builder.Entity<TournamentMessage>(entity =>
			{
				entity.HasOne(m => m.Tournament)
					.WithMany(t => t.Messages)
					.HasForeignKey(m => m.TournamentId)
					.OnDelete(DeleteBehavior.Cascade);

				entity.HasOne(m => m.User)
					.WithMany()
					.HasForeignKey(m => m.UserId)
					.OnDelete(DeleteBehavior.Restrict);

				entity.HasIndex(m => new { m.TournamentId, m.PostedAtUtc });
			});

			// A bet slip may optionally belong to a tournament entry (restrict: keep slips if an entry row is ever removed manually).
			builder.Entity<BetSlip>()
				.HasOne(bs => bs.TournamentEntry)
				.WithMany(te => te.BetSlips)
				.HasForeignKey(bs => bs.TournamentEntryId)
				.OnDelete(DeleteBehavior.Restrict);

			builder.Entity<BetSlip>()
				.HasIndex(bs => bs.TournamentEntryId);

			builder.Entity<ChangeRequest>(entity =>
			{
				entity.HasIndex(x => new { x.Status, x.Type });
				entity.HasIndex(x => x.RequestedAtUtc);

				entity.HasOne(x => x.User)
					.WithMany()
					.HasForeignKey(x => x.UserId)
					.OnDelete(DeleteBehavior.Cascade);

				entity.HasOne(x => x.ReviewedBy)
					.WithMany()
					.HasForeignKey(x => x.ReviewedByUserId)
					.OnDelete(DeleteBehavior.NoAction);
			});
		}
	}
}