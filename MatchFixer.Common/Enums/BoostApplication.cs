namespace MatchFixer.Common.Enums
{
	/// <summary>
	/// How an odds boost is applied once its target matches.
	/// </summary>
	public enum BoostApplication
	{
		SingleLeg = 0,   // bump the odds of the individual matching bet leg
		Accumulator = 1  // bump a multi slip's combined odds when any leg matches the target
	}
}
